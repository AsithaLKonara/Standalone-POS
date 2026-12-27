using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dapper;
using RetailPOS.Core.Entities;
using RetailPOS.Infrastructure.Database;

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

    private readonly ISqliteConnectionFactory _connectionFactory;
    private readonly HttpClient _http;
    private readonly bool _ownsClient;

    public UpdateClientService(ISqliteConnectionFactory connectionFactory, HttpClient? httpClient = null)
    {
        _connectionFactory = connectionFactory;
        if (httpClient is not null)
        {
            _http = httpClient;
            _ownsClient = false;
        }
        else
        {
            _http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("XONIT-RetailPOS/5.1");
            _ownsClient = true;
        }
    }

    public static bool IsNewerVersion(string latestVersion, string currentVersion)
    {
        if (!TryParseSemanticVersion(latestVersion, out var latest))
            return false;
        if (!TryParseSemanticVersion(currentVersion, out var current))
            return true;
        return latest > current;
    }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(
        string currentVersion,
        string channel = "stable",
        string baseUrl = DefaultBaseUrl,
        CancellationToken cancellationToken = default)
    {
        var safeChannel = string.Equals(channel, "beta", StringComparison.OrdinalIgnoreCase) ? "beta" : "stable";
        var manifestUrl = $"{baseUrl.TrimEnd('/')}/{safeChannel}/manifest.json";

        try
        {
            using var response = await _http.GetAsync(manifestUrl, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return new UpdateCheckResult(false, true, currentVersion, null,
                    $"Update server returned HTTP {(int)response.StatusCode}. Continuing offline.");
            }

            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var manifest = JsonSerializer.Deserialize<UpdateManifestDto>(json, JsonOptions);
            if (manifest is null || !string.Equals(manifest.Product, ExpectedProduct, StringComparison.OrdinalIgnoreCase))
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
        Directory.CreateDirectory(updatesDirectory);
        var versionFolder = Path.Combine(updatesDirectory, SanitizeFileName(manifest.LatestVersion));
        Directory.CreateDirectory(versionFolder);

        var packagePath = Path.Combine(versionFolder, "package.zip");
        var manifestPath = Path.Combine(versionFolder, "manifest.json");

        try
        {
            progress?.Report((0, null, "Connecting to update server..."));
            using var response = await _http.GetAsync(manifest.PackageUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            var totalBytes = response.Content.Headers.ContentLength;
            long bytesRead = 0;
            var buffer = new byte[81920];
            var lastReportTick = Environment.TickCount64;

            await using (var remoteStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            await using (var localStream = File.Create(packagePath))
            {
                int read;
                while ((read = await remoteStream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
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

            progress?.Report((bytesRead, totalBytes, "Verifying SHA-256 integrity..."));
            // Verify SHA-256 hash immediately after download
            var actualSha = await ComputeFileSha256HexAsync(packagePath, cancellationToken).ConfigureAwait(false);
            if (!CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(actualSha),
                Encoding.ASCII.GetBytes(manifest.Sha256.Trim().ToLowerInvariant())))
            {
                if (File.Exists(packagePath)) File.Delete(packagePath);
                throw new InvalidOperationException("Downloaded package failed SHA-256 integrity verification.");
            }

            progress?.Report((bytesRead, totalBytes, "Preparing installer..."));
            var manifestJson = JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(manifestPath, manifestJson, cancellationToken).ConfigureAwait(false);
            return (manifestPath, packagePath);
        }
        catch
        {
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

    private static bool TryParseSemanticVersion(string raw, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var clean = raw.Trim().TrimStart('v', 'V').Split('-')[0];
        return Version.TryParse(clean, out var parsed) && parsed is not null && (version = parsed) is not null;
    }

    private static string SanitizeFileName(string value) =>
        new(value.Where(c => char.IsLetterOrDigit(c) || c == '.' || c == '-' || c == '_').ToArray());

    private static async Task<string> ComputeFileSha256HexAsync(string path, CancellationToken ct)
    {
        await using var stream = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public void Dispose()
    {
        if (_ownsClient) _http.Dispose();
    }
}
