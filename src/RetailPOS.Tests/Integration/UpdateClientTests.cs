using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RetailPOS.Core.Entities;
using RetailPOS.Infrastructure.Database;
using RetailPOS.Infrastructure.Updates;

namespace RetailPOS.Tests.Integration;

public sealed class UpdateClientTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;

    public UpdateClientTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"xonit_upd_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "retailpos.db"));
    }

    private sealed class StubHttpHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;
        public StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) => _responder = responder;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(_responder(request));
    }

    [Theory]
    [InlineData("5.2.0", "5.1.0", true)]
    [InlineData("5.1.0", "5.1.0", false)]
    [InlineData("5.0.9", "5.1.0", false)]
    public void IsNewerVersion_ComparesSemVerCorrectly(string latest, string current, bool expected)
    {
        Assert.Equal(expected, UpdateClientService.IsNewerVersion(latest, current));
    }

    [Fact]
    public async Task CheckDownloadVerifyAndHistory_WorkEndToEnd()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();

        using var rsa = RSA.Create(2048);
        var pubPem = rsa.ExportSubjectPublicKeyInfoPem();
        var fakeZip = Encoding.UTF8.GetBytes("fake-update-zip-content");
        var sha = Convert.ToHexString(SHA256.HashData(fakeZip)).ToLowerInvariant();
        var sig = Convert.ToBase64String(rsa.SignData(fakeZip, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        var manifest = new UpdateManifestDto(
            UpdateClientService.ExpectedProduct, "stable", "5.2.0", "5.0.0",
            "Bug fixes", "https://updates.xonitspace.com/stable/releases/5.2.0/package.zip",
            sha, sig);

        using var http = new HttpClient(new StubHttpHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath.EndsWith("manifest.json"))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(manifest)) };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(fakeZip) };
        }));

        var svc = new UpdateClientService(_factory, http, updatePublicKeyPem: pubPem);
        var check = await svc.CheckForUpdatesAsync("5.1.0", "stable");
        Assert.True(check.UpdateAvailable);
        Assert.Equal("5.2.0", check.Manifest!.LatestVersion);

        var (manifestPath, pkgPath) = await svc.DownloadAndVerifyPackageAsync(manifest, Path.Combine(_tempDir, "updates"));
        Assert.True(File.Exists(manifestPath));
        Assert.True(File.Exists(pkgPath));

        await svc.RecordUpdateHistoryAsync(new UpdateHistoryRecord
        {
            FromVersion = "5.1.0",
            ToVersion = "5.2.0",
            Status = "downloaded",
            Message = "Ready",
            ExecutedAtUtc = DateTime.UtcNow
        });
        var history = await svc.GetUpdateHistoryAsync();
        Assert.Single(history);
        Assert.Equal("5.2.0", history[0].ToVersion);
    }

    [Fact]
    public async Task OfflineCheck_ReturnsGracefullyWithoutThrowing()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        using var http = new HttpClient(new StubHttpHandler(_ => throw new HttpRequestException("No internet")));
        var svc = new UpdateClientService(_factory, http);

        var res = await svc.CheckForUpdatesAsync("5.1.0");
        Assert.False(res.UpdateAvailable);
        Assert.True(res.IsOfflineOrError);
    }

    [Fact]
    public async Task DownloadPackage_RejectsCorruptSha256AndDeletesTempFile()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        using var http = new HttpClient(new StubHttpHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Encoding.UTF8.GetBytes("tampered")) }));
        var svc = new UpdateClientService(_factory, http);

        var manifest = new UpdateManifestDto(
            UpdateClientService.ExpectedProduct, "stable", "5.3.0", "5.0.0",
            "Bad", "https://updates.xonitspace.com/bad.zip",
            new string('0', 64), "SIG");

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.DownloadAndVerifyPackageAsync(manifest, Path.Combine(_tempDir, "updates")));
        Assert.Contains("SHA-256", ex.Message);
        Assert.Contains("downloaded", ex.Message);
        Assert.Contains("expected", ex.Message);
        Assert.False(File.Exists(Path.Combine(_tempDir, "updates", "5.3.0", "package.zip")));
    }

    [Fact]
    public async Task DownloadPackage_RejectsProductMismatch()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        using var http = new HttpClient(new StubHttpHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Encoding.UTF8.GetBytes("zip")) }));
        var svc = new UpdateClientService(_factory, http);

        var manifest = new UpdateManifestDto(
            "OTHER-PRODUCT", "stable", "5.4.2", "5.0.0",
            "Bad", "https://updates.xonitspace.com/bad.zip",
            new string('a', 64), "SIG");

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.DownloadAndVerifyPackageAsync(manifest, Path.Combine(_tempDir, "updates")));
        Assert.Contains("product mismatch", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true); } catch { }
    }
}
