using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Dapper;
using RetailPOS.Core.Entities;
using RetailPOS.Infrastructure.Database;
using RetailPOS.Infrastructure.Security;

namespace RetailPOS.Infrastructure.Updates;

public sealed record UpdateManifestDto(
    string Product,
    string Channel,
    string LatestVersion,
    string MinimumVersion,
    string ReleaseNotes,
    string PackageUrl,
    string Sha256,
    string Signature);

public sealed record UpdateCheckResult(
    bool UpdateAvailable,
    bool IsOfflineOrError,
    string CurrentVersion,
    UpdateManifestDto? Manifest,
    string Message);

/// <summary>
/// Offline-first update checker, SHA-256-verified package downloader, and UpdateHistory repository.
/// Network failures never block or interrupt normal POS operation.
/// </summary>
public sealed class UpdateClientService : IDisposable
{
    public const string DefaultBaseUrl = "https://updates.xonitspace.com";
    public const string ExpectedProduct = "XONIT-RETAIL-POS";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly Regex StrictSemVerRegex = new(
        @"^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly ISqliteConnectionFactory _connectionFactory;
    private readonly HttpClient _http;
    private readonly bool _ownsClient;
    private readonly string? _updatePublicKeyPem;
    private readonly bool _allowLoopbackHttpForTesting;

    public UpdateClientService(
        ISqliteConnectionFactory connectionFactory,
        HttpClient? httpClient = null,
        string? updatePublicKeyPem = null,
        bool allowLoopbackHttpForTesting = false)
    {
        _connectionFactory = connectionFactory;
        _updatePublicKeyPem = updatePublicKeyPem is not null
            ? updatePublicKeyPem
            : (UpdatePublicKey.IsConfigured ? UpdatePublicKey.Pem : null);
        _allowLoopbackHttpForTesting = allowLoopbackHttpForTesting;

        if (httpClient is not null)
        {
            _http = httpClient;
            _ownsClient = false;
        }
        else
        {
            // Infinite client timeout so large (100 MB+) downloads never abort at 10s;
            // individual requests enforce their own CancellationTokenSource timeouts.
            _http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
            var ver = typeof(UpdateClientService).Assembly.GetName().Version?.ToString(3) ?? "5.4";
            _http.DefaultRequestHeaders.UserAgent.ParseAdd($"XONIT-RetailPOS/{ver}");
            _ownsClient = true;
        }
    }

    public static bool IsNewerVersion(string latestVersion, string currentVersion)
    {
        if (!TryParseSemanticVersion(latestVersion, out var latest))
            return false;
        if (!TryParseSemanticVersion(currentVersion, out var current))
            return true;
        return latest.CompareTo(current) > 0;
    }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(
        string currentVersion,
        string channel = "stable",
        string baseUrl = DefaultBaseUrl,
        CancellationToken cancellationToken = default)
    {
        var validatedBaseUri = ValidateUpdateUri(baseUrl, "update base");
        var safeChannel = string.Equals(channel, "beta", StringComparison.OrdinalIgnoreCase) ? "beta" : "stable";
        var manifestUrl = $"{validatedBaseUri.AbsoluteUri.TrimEnd('/')}/{safeChannel}/manifest.json";

        try
        {
            using var checkCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            checkCts.CancelAfter(TimeSpan.FromSeconds(15));
            using var response = await _http.GetAsync(manifestUrl, checkCts.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return new UpdateCheckResult(false, true, currentVersion, null,
                    $"Update server returned HTTP {(int)response.StatusCode}. Continuing offline.");
            }

            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var manifest = JsonSerializer.Deserialize<UpdateManifestDto>(json, JsonOptions);
            if (manifest is null
                || !string.Equals(manifest.Product, ExpectedProduct, StringComparison.OrdinalIgnoreCase)
                || !IsValidStrictSemVer(manifest.LatestVersion)
                || !TryValidateUpdateUri(manifest.PackageUrl, out _)
                || string.IsNullOrWhiteSpace(manifest.Sha256)
                || string.IsNullOrWhiteSpace(manifest.Signature))
            {
                return new UpdateCheckResult(false, true, currentVersion, null, "Invalid update manifest received.");
            }

            if (IsNewerVersion(manifest.LatestVersion, currentVersion))
            {
                return new UpdateCheckResult(true, false, currentVersion, manifest,
                    $"Version {manifest.LatestVersion} is available (current: {currentVersion}).");
            }

            return new UpdateCheckResult(false, false, currentVersion, manifest,
                $"You are up to date (v{currentVersion}).");
        }
        catch
        {
            // Offline-first: never crash or block POS
            return new UpdateCheckResult(false, true, currentVersion, null,
                "Unable to reach update server (offline). Continuing normally.");
        }
    }

    public async Task<(string ManifestPath, string PackagePath)> DownloadAndVerifyPackageAsync(
        UpdateManifestDto manifest,
        string updatesDirectory,
        CancellationToken cancellationToken = default)
        => await DownloadAndVerifyPackageAsync(manifest, updatesDirectory, progress: null, cancellationToken).ConfigureAwait(false);

    public async Task<(string ManifestPath, string PackagePath)> DownloadAndVerifyPackageAsync(
        UpdateManifestDto manifest,
        string updatesDirectory,
        IProgress<(long BytesRead, long? TotalBytes, string Stage)>? progress,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(manifest);

        var packageUri = ValidateUpdateUri(manifest.PackageUrl, "package");
        if (!string.Equals(manifest.Product, ExpectedProduct, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Manifest product mismatch: '{manifest.Product}'.");
        if (!IsValidStrictSemVer(manifest.LatestVersion))
            throw new InvalidOperationException("Manifest LatestVersion is not a valid strict SemVer string.");
        if (string.IsNullOrWhiteSpace(manifest.Sha256))
            throw new InvalidOperationException("Manifest SHA-256 hash is missing.");
        if (string.IsNullOrWhiteSpace(manifest.Signature))
            throw new InvalidOperationException("Manifest RSA digital signature is missing.");
        if (string.IsNullOrWhiteSpace(_updatePublicKeyPem) ||
            _updatePublicKeyPem.Contains("REPLACE_WITH_PUBLIC_KEY", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Update signing public key is missing or unconfigured.");
        }

        Directory.CreateDirectory(updatesDirectory);
        var fullUpdatesRoot = Path.GetFullPath(updatesDirectory);
        if (!fullUpdatesRoot.EndsWith(Path.DirectorySeparatorChar))
            fullUpdatesRoot += Path.DirectorySeparatorChar;

        var versionFolder = Path.GetFullPath(Path.Combine(fullUpdatesRoot, manifest.LatestVersion));
        if (!versionFolder.StartsWith(fullUpdatesRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Invalid update version directory path.");

        Directory.CreateDirectory(versionFolder);

        var packagePath = Path.Combine(versionFolder, "package.zip");
        var tempPackagePath = Path.Combine(versionFolder, $"package.{Guid.NewGuid():N}.tmp");
        var manifestPath = Path.Combine(versionFolder, "manifest.json");

        try
        {
            progress?.Report((0, null, "Connecting to update server..."));
            using var response = await _http.GetAsync(packageUri, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            var totalBytes = response.Content.Headers.ContentLength;
            long bytesRead = 0;
            var buffer = new byte[81920];
            var lastReportTick = Environment.TickCount64;

            byte[] hashBytes;
            using (var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                await using (var remoteStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
                await using (var localStream = File.Create(tempPackagePath))
                {
                    int read;
                    while ((read = await remoteStream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                    {
                        hasher.AppendData(buffer, 0, read);
                        await localStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                        bytesRead += read;
                        var now = Environment.TickCount64;
                        if (now - lastReportTick >= 80 || (totalBytes.HasValue && bytesRead >= totalBytes.Value))
                        {
                            lastReportTick = now;
                            progress?.Report((bytesRead, totalBytes, "Downloading update package..."));
                        }
                    }
                }

                hashBytes = hasher.GetHashAndReset();
            }

            progress?.Report((bytesRead, totalBytes, "Verifying SHA-256 integrity..."));
            var actualSha = Convert.ToHexString(hashBytes).ToLowerInvariant();
            var expectedSha = manifest.Sha256.Trim().ToLowerInvariant();
            if (actualSha.Length != expectedSha.Length ||
                !CryptographicOperations.FixedTimeEquals(
                    Encoding.ASCII.GetBytes(actualSha),
                    Encoding.ASCII.GetBytes(expectedSha)))
            {
                var expShort = expectedSha.Length >= 12 ? expectedSha[..12] : expectedSha;
                var sizeInfo = totalBytes.HasValue
                    ? $"downloaded {bytesRead:N0} of {totalBytes.Value:N0} bytes"
                    : $"downloaded {bytesRead:N0} bytes";
                throw new InvalidOperationException(
                    $"Downloaded package failed SHA-256 integrity verification ({sizeInfo}; got {actualSha[..12]}…, expected {expShort}…).");
            }

            progress?.Report((bytesRead, totalBytes, "Verifying RSA digital signature..."));
            byte[] sigBytes;
            try
            {
                sigBytes = Convert.FromBase64String(manifest.Signature.Trim());
            }
            catch (FormatException ex)
            {
                throw new InvalidOperationException("Downloaded package signature is not valid Base64.", ex);
            }

            bool signatureValid;
            try
            {
                using var rsa = RSA.Create();
                rsa.ImportFromPem(_updatePublicKeyPem);
                signatureValid = rsa.VerifyHash(hashBytes, sigBytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            }
            catch (Exception ex) when (ex is CryptographicException or ArgumentException)
            {
                throw new InvalidOperationException("Downloaded package digital signature verification failed.", ex);
            }

            if (!signatureValid)
            {
                throw new InvalidOperationException("Downloaded package failed RSA digital signature verification.");
            }

            File.Move(tempPackagePath, packagePath, overwrite: true);

            progress?.Report((bytesRead, totalBytes, "Preparing installer..."));
            var manifestJson = JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(manifestPath, manifestJson, cancellationToken).ConfigureAwait(false);
            return (manifestPath, packagePath);
        }
        catch
        {
            if (File.Exists(tempPackagePath))
            {
                try { File.Delete(tempPackagePath); } catch { }
            }
            if (File.Exists(packagePath))
            {
                try { File.Delete(packagePath); } catch { }
            }
            throw;
        }
    }

    public async Task<long> RecordUpdateHistoryAsync(UpdateHistoryRecord record, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await conn.ExecuteScalarAsync<long>(
            """
            INSERT INTO UpdateHistory (FromVersion, ToVersion, Status, Message, ExecutedAtUtc)
            VALUES (@FromVersion, @ToVersion, @Status, @Message, @ExecutedAtUtc);
            SELECT last_insert_rowid();
            """,
            new
            {
                record.FromVersion,
                record.ToVersion,
                record.Status,
                record.Message,
                ExecutedAtUtc = (record.ExecutedAtUtc == default ? DateTime.UtcNow : record.ExecutedAtUtc).ToUniversalTime().ToString("O")
            }).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<UpdateHistoryRecord>> GetUpdateHistoryAsync(int limit = 25, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<dynamic>(
            "SELECT * FROM UpdateHistory ORDER BY UpdateId DESC LIMIT @Limit;",
            new { Limit = limit }).ConfigureAwait(false);
        return rows.Select(r => new UpdateHistoryRecord
        {
            UpdateId = (long)r.UpdateId,
            FromVersion = (string)r.FromVersion,
            ToVersion = (string)r.ToVersion,
            Status = (string)r.Status,
            Message = (string?)r.Message,
            ExecutedAtUtc = DateTime.Parse((string)r.ExecutedAtUtc, null, System.Globalization.DateTimeStyles.RoundtripKind)
        }).ToList();
    }

    private Uri ValidateUpdateUri(string? url, string description)
    {
        if (!TryValidateUpdateUri(url, out var uri) || uri is null)
            throw new InvalidOperationException($"Insecure or invalid {description} URL. HTTPS is required.");
        return uri;
    }

    private bool TryValidateUpdateUri(string? url, out Uri? uri)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var parsed))
            return false;

        if (string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            uri = parsed;
            return true;
        }

        if (_allowLoopbackHttpForTesting &&
            string.Equals(parsed.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
            (string.Equals(parsed.Host, "localhost", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(parsed.Host, "127.0.0.1", StringComparison.Ordinal)))
        {
            uri = parsed;
            return true;
        }

        return false;
    }

    private static bool IsValidStrictSemVer(string? version)
    {
        if (string.IsNullOrWhiteSpace(version))
            return false;
        if (version.Contains("..", StringComparison.Ordinal) ||
            version.Contains('/') ||
            version.Contains('\\'))
            return false;
        return StrictSemVerRegex.IsMatch(version);
    }

    private static bool TryParseSemanticVersion(string? raw, out SemVer version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(raw))
            return false;

        var s = raw.Trim().TrimStart('v', 'V');
        var plusIndex = s.IndexOf('+');
        if (plusIndex >= 0)
            s = s[..plusIndex];

        var dashIndex = s.IndexOf('-');
        var corePart = dashIndex >= 0 ? s[..dashIndex] : s;
        var preReleasePart = dashIndex >= 0 ? s[(dashIndex + 1)..] : null;

        var coreSegments = corePart.Split('.');
        if (coreSegments.Length is < 2 or > 4)
            return false;

        if (!int.TryParse(coreSegments[0], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var major) ||
            !int.TryParse(coreSegments[1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var minor))
        {
            return false;
        }

        var patch = 0;
        if (coreSegments.Length >= 3 &&
            !int.TryParse(coreSegments[2], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out patch))
        {
            return false;
        }

        var revision = 0;
        if (coreSegments.Length == 4 &&
            !int.TryParse(coreSegments[3], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out revision))
        {
            return false;
        }

        string[] preRelease = Array.Empty<string>();
        if (preReleasePart is not null)
        {
            if (preReleasePart.Length == 0)
                return false;

            preRelease = preReleasePart.Split('.');
            foreach (var identifier in preRelease)
            {
                if (string.IsNullOrEmpty(identifier))
                    return false;
            }
        }

        version = new SemVer(major, minor, patch, revision, preRelease);
        return true;
    }

    private readonly record struct SemVer(
        int Major,
        int Minor,
        int Patch,
        int Revision,
        string[] PreRelease) : IComparable<SemVer>
    {
        public int CompareTo(SemVer other)
        {
            var cmp = Major.CompareTo(other.Major);
            if (cmp != 0) return cmp;
            cmp = Minor.CompareTo(other.Minor);
            if (cmp != 0) return cmp;
            cmp = Patch.CompareTo(other.Patch);
            if (cmp != 0) return cmp;
            cmp = Revision.CompareTo(other.Revision);
            if (cmp != 0) return cmp;

            var thisPre = PreRelease ?? Array.Empty<string>();
            var otherPre = other.PreRelease ?? Array.Empty<string>();

            if (thisPre.Length == 0 && otherPre.Length == 0)
                return 0;
            if (thisPre.Length == 0)
                return 1; // Stable > pre-release
            if (otherPre.Length == 0)
                return -1; // Pre-release < stable

            var minLen = Math.Min(thisPre.Length, otherPre.Length);
            for (var i = 0; i < minLen; i++)
            {
                var a = thisPre[i];
                var b = otherPre[i];
                var aIsNum = IsNumericIdentifier(a);
                var bIsNum = IsNumericIdentifier(b);

                if (aIsNum && bIsNum)
                {
                    cmp = CompareNumericIdentifiers(a, b);
                    if (cmp != 0) return cmp;
                }
                else if (aIsNum != bIsNum)
                {
                    // Numeric identifiers always have lower precedence than non-numeric identifiers
                    return aIsNum ? -1 : 1;
                }
                else
                {
                    cmp = string.CompareOrdinal(a, b);
                    if (cmp != 0) return cmp;
                }
            }

            return thisPre.Length.CompareTo(otherPre.Length);
        }

        private static bool IsNumericIdentifier(string identifier)
        {
            if (string.IsNullOrEmpty(identifier))
                return false;
            for (var i = 0; i < identifier.Length; i++)
            {
                if (identifier[i] is < '0' or > '9')
                    return false;
            }
            return true;
        }

        private static int CompareNumericIdentifiers(string a, string b)
        {
            var aTrimmed = a.TrimStart('0');
            var bTrimmed = b.TrimStart('0');
            var lenCmp = aTrimmed.Length.CompareTo(bTrimmed.Length);
            if (lenCmp != 0) return lenCmp;
            return string.CompareOrdinal(aTrimmed, bTrimmed);
        }
    }

    public void Dispose()
    {
        if (_ownsClient) _http.Dispose();
    }
}
