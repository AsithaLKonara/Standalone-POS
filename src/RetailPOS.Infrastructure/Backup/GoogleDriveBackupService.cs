using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RetailPOS.Infrastructure.Backup;

public sealed record GoogleDriveBackupItem(
    string FileId,
    string Name,
    long SizeBytes,
    DateTime CreatedTimeUtc);

public sealed record GoogleDriveTokenResult(
    string AccessToken,
    string? RefreshToken,
    DateTime ExpiresAtUtc);

/// <summary>
/// Lightweight, zero-dependency Google Drive REST API v3 backup client with OAuth 2.0 PKCE loopback auth.
/// Uploads verified SQLite backups to a dedicated "XONIT Retail POS Backups" folder and supports
/// listing, downloading, and restoring backups after computer/software loss.
/// </summary>
public sealed class GoogleDriveBackupService : IDisposable
{
    public const string DefaultFolderName = "XONIT Retail POS Backups";
    public const string DriveScope = "https://www.googleapis.com/auth/drive.file";

    private readonly HttpClient _http;
    private readonly bool _ownsClient;
    private readonly string _tokenEndpoint;
    private readonly string _driveApiBase;

    public GoogleDriveBackupService(
        HttpClient? httpClient = null,
        string tokenEndpoint = "https://oauth2.googleapis.com/token",
        string driveApiBase = "https://www.googleapis.com")
    {
        _tokenEndpoint = tokenEndpoint.TrimEnd('/');
        _driveApiBase = driveApiBase.TrimEnd('/');
        if (httpClient is not null)
        {
            _http = httpClient;
            _ownsClient = false;
        }
        else
        {
            _http = new HttpClient { Timeout = TimeSpan.FromSeconds(120) };
            _ownsClient = true;
        }
    }

    public static string BuildAuthorizationUrl(
        string clientId,
        string redirectUri,
        string codeChallenge,
        string state)
    {
        var qs = new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["redirect_uri"] = redirectUri,
            ["response_type"] = "code",
            ["scope"] = DriveScope,
            ["access_type"] = "offline",
            ["prompt"] = "consent",
            ["code_challenge"] = codeChallenge,
            ["code_challenge_method"] = "S256",
            ["state"] = state
        };
        var query = string.Join("&", qs.Select(kv => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value)}"));
        return $"https://accounts.google.com/o/oauth2/v2/auth?{query}";
    }

    public static (string Verifier, string Challenge) CreatePkcePair()
    {
        var verifierBytes = RandomNumberGenerator.GetBytes(32);
        var verifier = Base64UrlEncode(verifierBytes);
        var challengeBytes = SHA256.HashData(Encoding.ASCII.GetBytes(verifier));
        return (verifier, Base64UrlEncode(challengeBytes));
    }

    public async Task<GoogleDriveTokenResult> AuthorizeInteractiveAsync(
        string clientId,
        string clientSecret,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(clientId))
            throw new ArgumentException("Google OAuth Client ID is required.", nameof(clientId));

        var port = GetFreeLoopbackPort();
        var redirectUri = $"http://127.0.0.1:{port}/";
        var (verifier, challenge) = CreatePkcePair();
        var state = Base64UrlEncode(RandomNumberGenerator.GetBytes(16));
        var authUrl = BuildAuthorizationUrl(clientId.Trim(), redirectUri, challenge, state);

        using var listener = new HttpListener();
        listener.Prefixes.Add(redirectUri);
        listener.Start();

        Process.Start(new ProcessStartInfo { FileName = authUrl, UseShellExecute = true });

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromMinutes(3));
        using var reg = timeoutCts.Token.Register(() => { try { listener.Stop(); } catch { } });

        HttpListenerContext ctx;
        try
        {
            ctx = await listener.GetContextAsync().WaitAsync(timeoutCts.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException && timeoutCts.IsCancellationRequested)
        {
            throw new OperationCanceledException(
                cancellationToken.IsCancellationRequested
                    ? "Google OAuth authorization was cancelled."
                    : "Google OAuth authorization timed out after 3 minutes.",
                ex,
                cancellationToken.IsCancellationRequested ? cancellationToken : timeoutCts.Token);
        }
        var code = ctx.Request.QueryString["code"];
        var returnedState = ctx.Request.QueryString["state"];
        var error = ctx.Request.QueryString["error"];

        var html = string.IsNullOrWhiteSpace(error) && !string.IsNullOrWhiteSpace(code)
            ? "<html><body style='font-family:Segoe UI,sans-serif;text-align:center;padding:40px'><h2>Google Drive Connected</h2><p>You can close this window and return to XONIT Retail POS.</p></body></html>"
            : $"<html><body style='font-family:Segoe UI,sans-serif;text-align:center;padding:40px'><h2>Authorization Failed</h2><p>{WebUtility.HtmlEncode(error ?? "Missing code")}</p></body></html>";
        var bytes = Encoding.UTF8.GetBytes(html);
        ctx.Response.ContentType = "text/html; charset=utf-8";
        ctx.Response.ContentLength64 = bytes.Length;
        await ctx.Response.OutputStream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
        ctx.Response.Close();

        if (!string.IsNullOrWhiteSpace(error))
            throw new InvalidOperationException($"Google authorization denied: {error}");
        if (!string.Equals(state, returnedState, StringComparison.Ordinal))
            throw new InvalidOperationException("OAuth state mismatch. Please retry.");
        if (string.IsNullOrWhiteSpace(code))
            throw new InvalidOperationException("Google authorization returned no code.");

        return await ExchangeCodeForTokenAsync(clientId.Trim(), clientSecret.Trim(), code, redirectUri, verifier, cancellationToken).ConfigureAwait(false);
    }

    public async Task<GoogleDriveTokenResult> ExchangeCodeForTokenAsync(
        string clientId,
        string clientSecret,
        string code,
        string redirectUri,
        string codeVerifier,
        CancellationToken cancellationToken = default)
    {
        var form = new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["client_secret"] = clientSecret,
            ["code"] = code,
            ["code_verifier"] = codeVerifier,
            ["grant_type"] = "authorization_code",
            ["redirect_uri"] = redirectUri
        };
        return await PostTokenAsync(form, fallbackRefreshToken: null, cancellationToken).ConfigureAwait(false);
    }

    public async Task<GoogleDriveTokenResult> RefreshAccessTokenAsync(
        string clientId,
        string clientSecret,
        string refreshToken,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
            throw new InvalidOperationException("Google Drive is not connected. Please authorize first.");

        var form = new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["client_secret"] = clientSecret,
            ["refresh_token"] = refreshToken,
            ["grant_type"] = "refresh_token"
        };
        return await PostTokenAsync(form, fallbackRefreshToken: refreshToken, cancellationToken).ConfigureAwait(false);
    }

    public async Task<string> EnsureBackupFolderAsync(
        string accessToken,
        string folderName = DefaultFolderName,
        CancellationToken cancellationToken = default)
    {
        var q = $"name = '{EscapeDriveQueryLiteral(folderName)}' and mimeType = 'application/vnd.google-apps.folder' and trashed = false";
        var searchUrl = $"{_driveApiBase}/drive/v3/files?q={Uri.EscapeDataString(q)}&fields=files(id,name)&pageSize=1";

        using (var req = NewAuthedRequest(HttpMethod.Get, searchUrl, accessToken))
        using (var resp = await _http.SendAsync(req, cancellationToken).ConfigureAwait(false))
        {
            await EnsureSuccessWithDetailsAsync(resp, "folder search", cancellationToken).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
            if (doc.RootElement.TryGetProperty("files", out var files) && files.GetArrayLength() > 0)
                return files[0].GetProperty("id").GetString()!;
        }

        var meta = JsonSerializer.Serialize(new
        {
            name = folderName,
            mimeType = "application/vnd.google-apps.folder"
        });
        using var createReq = NewAuthedRequest(HttpMethod.Post, $"{_driveApiBase}/drive/v3/files?fields=id", accessToken);
        createReq.Content = new StringContent(meta, Encoding.UTF8, "application/json");
        using var createResp = await _http.SendAsync(createReq, cancellationToken).ConfigureAwait(false);
        await EnsureSuccessWithDetailsAsync(createResp, "folder creation", cancellationToken).ConfigureAwait(false);
        using var createDoc = JsonDocument.Parse(await createResp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
        return createDoc.RootElement.GetProperty("id").GetString()!;
    }

    public async Task<GoogleDriveBackupItem> UploadBackupAsync(
        string accessToken,
        string folderId,
        string localFilePath,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(localFilePath))
            throw new FileNotFoundException("Backup file not found.", localFilePath);

        var fileName = Path.GetFileName(localFilePath);
        await using var fileStream = File.OpenRead(localFilePath);

        var metadataJson = JsonSerializer.Serialize(new
        {
            name = fileName,
            parents = new[] { folderId },
            description = $"XONIT Retail POS backup uploaded {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC"
        });

        using var multipart = new MultipartContent("related");
        var metaContent = new StringContent(metadataJson, Encoding.UTF8, "application/json");
        var mediaContent = new StreamContent(fileStream);
        mediaContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        multipart.Add(metaContent);
        multipart.Add(mediaContent);

        var url = $"{_driveApiBase}/upload/drive/v3/files?uploadType=multipart&fields=id,name,size,createdTime";
        using var req = NewAuthedRequest(HttpMethod.Post, url, accessToken);
        req.Content = multipart;
        using var resp = await _http.SendAsync(req, cancellationToken).ConfigureAwait(false);
        await EnsureSuccessWithDetailsAsync(resp, "backup upload", cancellationToken).ConfigureAwait(false);

        var json = await resp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);
        return ParseItem(doc.RootElement);
    }

    public async Task<IReadOnlyList<GoogleDriveBackupItem>> ListBackupsAsync(
        string accessToken,
        string folderId,
        int maxResults = 30,
        CancellationToken cancellationToken = default)
    {
        var q = $"'{EscapeDriveQueryLiteral(folderId)}' in parents and trashed = false";
        var url = $"{_driveApiBase}/drive/v3/files?q={Uri.EscapeDataString(q)}&orderBy=createdTime%20desc&pageSize={Math.Clamp(maxResults, 1, 100)}&fields=files(id,name,size,createdTime)";

        using var req = NewAuthedRequest(HttpMethod.Get, url, accessToken);
        using var resp = await _http.SendAsync(req, cancellationToken).ConfigureAwait(false);
        await EnsureSuccessWithDetailsAsync(resp, "backup listing", cancellationToken).ConfigureAwait(false);

        var list = new List<GoogleDriveBackupItem>();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
        if (doc.RootElement.TryGetProperty("files", out var files))
        {
            foreach (var el in files.EnumerateArray())
                list.Add(ParseItem(el));
        }
        return list;
    }

    public async Task DownloadBackupAsync(
        string accessToken,
        string fileId,
        string destinationPath,
        CancellationToken cancellationToken = default)
    {
        var parent = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrWhiteSpace(parent))
            Directory.CreateDirectory(parent);

        var url = $"{_driveApiBase}/drive/v3/files/{Uri.EscapeDataString(fileId)}?alt=media";
        using var req = NewAuthedRequest(HttpMethod.Get, url, accessToken);
        using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        await EnsureSuccessWithDetailsAsync(resp, "backup download", cancellationToken).ConfigureAwait(false);

        await using var remote = await resp.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using var local = File.Create(destinationPath);
        await remote.CopyToAsync(local, cancellationToken).ConfigureAwait(false);
    }

    private async Task<GoogleDriveTokenResult> PostTokenAsync(
        Dictionary<string, string> form,
        string? fallbackRefreshToken,
        CancellationToken cancellationToken)
    {
        using var content = new FormUrlEncodedContent(form);
        using var resp = await _http.PostAsync(_tokenEndpoint, content, cancellationToken).ConfigureAwait(false);
        var body = await resp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Google OAuth error ({(int)resp.StatusCode}): {body}");

        using var doc = JsonDocument.Parse(body);
        var accessToken = doc.RootElement.GetProperty("access_token").GetString()
            ?? throw new InvalidOperationException("Token response missing access_token.");
        var refreshToken = doc.RootElement.TryGetProperty("refresh_token", out var rt) ? rt.GetString() : fallbackRefreshToken;
        var expiresIn = doc.RootElement.TryGetProperty("expires_in", out var exp) ? exp.GetInt32() : 3600;
        return new GoogleDriveTokenResult(accessToken, refreshToken, DateTime.UtcNow.AddSeconds(Math.Max(60, expiresIn - 60)));
    }

    private static string EscapeDriveQueryLiteral(string value) =>
        value.Replace("\\", "\\\\").Replace("'", "\\'");

    private static async Task EnsureSuccessWithDetailsAsync(
        HttpResponseMessage response,
        string operation,
        CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
            return;

        string body;
        try
        {
            body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            body = string.Empty;
        }

        const int maxBodyLength = 512;
        var trimmed = body.Trim();
        if (trimmed.Length > maxBodyLength)
            trimmed = trimmed[..maxBodyLength] + "...";

        var message = string.IsNullOrEmpty(trimmed)
            ? $"Google Drive {operation} failed with HTTP {(int)response.StatusCode} ({response.ReasonPhrase})."
            : $"Google Drive {operation} failed with HTTP {(int)response.StatusCode} ({response.ReasonPhrase}): {trimmed}";

        throw new HttpRequestException(message, null, response.StatusCode);
    }

    private static HttpRequestMessage NewAuthedRequest(HttpMethod method, string url, string accessToken)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return req;
    }

    private static GoogleDriveBackupItem ParseItem(JsonElement el)
    {
        var id = el.GetProperty("id").GetString() ?? "";
        var name = el.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
        long size = 0;
        if (el.TryGetProperty("size", out var s))
        {
            if (s.ValueKind == JsonValueKind.String) long.TryParse(s.GetString(), out size);
            else if (s.ValueKind == JsonValueKind.Number) size = s.GetInt64();
        }
        var created = DateTime.UtcNow;
        if (el.TryGetProperty("createdTime", out var ct) && DateTime.TryParse(ct.GetString(), null, System.Globalization.DateTimeStyles.RoundtripKind, out var parsed))
            created = parsed.ToUniversalTime();
        return new GoogleDriveBackupItem(id, name, size, created);
    }

    private static int GetFreeLoopbackPort()
    {
        using var socket = new TcpListener(IPAddress.Loopback, 0);
        socket.Start();
        var port = ((IPEndPoint)socket.LocalEndpoint).Port;
        socket.Stop();
        return port;
    }

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public void Dispose()
    {
        if (_ownsClient) _http.Dispose();
    }
}
