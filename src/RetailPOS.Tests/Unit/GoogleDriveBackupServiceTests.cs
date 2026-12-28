using System.Net;
using System.Text;
using RetailPOS.Infrastructure.Backup;

namespace RetailPOS.Tests.Unit;

public sealed class GoogleDriveBackupServiceTests
{
    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;
        public FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(_respond(request));
    }

    [Fact]
    public void BuildAuthorizationUrl_IncludesPkceAndOfflineScope()
    {
        var (verifier, challenge) = GoogleDriveBackupService.CreatePkcePair();
        Assert.NotEmpty(verifier);
        Assert.NotEmpty(challenge);

        var url = GoogleDriveBackupService.BuildAuthorizationUrl("cid-123", "http://127.0.0.1:5000/", challenge, "st-abc");
        Assert.Contains("client_id=cid-123", url);
        Assert.Contains("access_type=offline", url);
        Assert.Contains("code_challenge_method=S256", url);
        Assert.Contains("drive.file", url);
    }

    [Fact]
    public async Task RefreshUploadListDownload_WorkEndToEndWithDriveRestApi()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"xonit_gdrive_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var localBackup = Path.Combine(tempDir, "retailpos_manual_test.db");
            var payload = Encoding.UTF8.GetBytes("SQLite test backup bytes");
            await File.WriteAllBytesAsync(localBackup, payload);

            var handler = new FakeHandler(req =>
            {
                var path = req.RequestUri!.AbsolutePath;
                if (path == "/token")
                    return Json("""{"access_token":"tok_abc","expires_in":3600}""");
                if (req.Method == HttpMethod.Get && path == "/drive/v3/files" && req.RequestUri.Query.Contains("parents"))
                    return Json("""{"files":[{"id":"file_99","name":"retailpos_manual_test.db","size":"24","createdTime":"2026-12-28T10:00:00Z"}]}""");
                if (req.Method == HttpMethod.Get && path == "/drive/v3/files" && req.RequestUri.Query.Contains("folder"))
                    return Json("""{"files":[{"id":"folder_1","name":"XONIT Retail POS Backups"}]}""");
                if (req.Method == HttpMethod.Post && path == "/upload/drive/v3/files")
                    return Json("""{"id":"file_99","name":"retailpos_manual_test.db","size":"24","createdTime":"2026-12-28T10:00:00Z"}""");
                if (req.Method == HttpMethod.Get && path == "/drive/v3/files/file_99")
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) };
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            });

            using var http = new HttpClient(handler);
            using var svc = new GoogleDriveBackupService(http, "https://oauth2.test/token", "https://drive.test");

            var token = await svc.RefreshAccessTokenAsync("cid", "csec", "ref_tok");
            Assert.Equal("tok_abc", token.AccessToken);
            Assert.Equal("ref_tok", token.RefreshToken);

            var folderId = await svc.EnsureBackupFolderAsync(token.AccessToken);
            Assert.Equal("folder_1", folderId);

            var uploaded = await svc.UploadBackupAsync(token.AccessToken, folderId, localBackup);
            Assert.Equal("file_99", uploaded.FileId);
            Assert.Equal("retailpos_manual_test.db", uploaded.Name);

            var list = await svc.ListBackupsAsync(token.AccessToken, folderId);
            Assert.Single(list);
            Assert.Equal("file_99", list[0].FileId);

            var dest = Path.Combine(tempDir, "downloaded.db");
            await svc.DownloadBackupAsync(token.AccessToken, "file_99", dest);
            Assert.Equal(payload, await File.ReadAllBytesAsync(dest));
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
        }
    }

    private static HttpResponseMessage Json(string content) =>
        new(HttpStatusCode.OK) { Content = new StringContent(content, Encoding.UTF8, "application/json") };
}
