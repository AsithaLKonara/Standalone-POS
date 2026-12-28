using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dapper;
using Microsoft.Data.Sqlite;
using RetailPOS.Infrastructure.Backup;
using RetailPOS.Infrastructure.Database;
using RetailPOS.Infrastructure.Repositories;
using RetailPOS.Infrastructure.Updates;
using RetailPOS.Updater;

namespace RetailPOS.Tests.Integration;

public sealed class Batch3UpdaterAndBackupRegressionTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;

    public Batch3UpdaterAndBackupRegressionTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"xonit_b3_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "retailpos.db"));
    }

    private static int GetFreeLoopbackPort()
    {
        using var tcp = new TcpListener(IPAddress.Loopback, 0);
        tcp.Start();
        return ((IPEndPoint)tcp.LocalEndpoint).Port;
    }

    private static byte[] CreateZipBytes(params (string EntryName, string Content)[] entries)
    {
        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in entries)
            {
                var entry = archive.CreateEntry(name);
                using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
                writer.Write(content);
            }
        }
        return ms.ToArray();
    }

    private static string SignBytesBase64(byte[] data, string privateKeyPem)
    {
        using var rsa = RSA.Create();
        rsa.ImportFromPem(privateKeyPem);
        var sig = rsa.SignData(data, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return Convert.ToBase64String(sig);
    }

    // -------------------------------------------------------------------------
    // UPD-001: UpdateClientService Loopback HTTP, Manifest Validation, RSA Verification
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Upd001_DefaultClient_RejectsHttpBaseUrl()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        using var client = new UpdateClientService(_factory); // allowLoopbackHttpForTesting = false

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            client.CheckForUpdatesAsync("5.1.0", "stable", "http://127.0.0.1:55555"));
    }

    [Theory]
    [InlineData("../5.2.0", "abc", "sig", "https://updates.xonitspace.com/pkg.zip")]
    [InlineData("5.2.0/evil", "abc", "sig", "https://updates.xonitspace.com/pkg.zip")]
    [InlineData("not-semver", "abc", "sig", "https://updates.xonitspace.com/pkg.zip")]
    [InlineData("5.2.0", "", "sig", "https://updates.xonitspace.com/pkg.zip")]
    [InlineData("5.2.0", "abc", "", "https://updates.xonitspace.com/pkg.zip")]
    [InlineData("5.2.0", "abc", "sig", "http://updates.xonitspace.com/pkg.zip")]
    public async Task Upd001_CheckForUpdates_RejectsInvalidManifestFieldsOverLoopbackHttp(
        string latestVersion,
        string? sha256,
        string? signature,
        string packageUrl)
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        using var rsa = RSA.Create(2048);
        var pubPem = rsa.ExportSubjectPublicKeyInfoPem();

        var port = GetFreeLoopbackPort();
        var baseUrl = $"http://127.0.0.1:{port}";
        using var listener = new HttpListener();
        listener.Prefixes.Add($"{baseUrl}/");
        listener.Start();

        var serverTask = Task.Run(async () =>
        {
            var ctx = await listener.GetContextAsync();
            var manifest = new
            {
                product = UpdateClientService.ExpectedProduct,
                channel = "stable",
                latestVersion,
                minimumVersion = "5.0.0",
                releaseNotes = "Invalid test",
                packageUrl,
                sha256,
                signature
            };
            var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(manifest));
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentType = "application/json";
            ctx.Response.ContentLength64 = bytes.Length;
            await ctx.Response.OutputStream.WriteAsync(bytes);
            ctx.Response.Close();
        });

        using var svc = new UpdateClientService(_factory, updatePublicKeyPem: pubPem, allowLoopbackHttpForTesting: true);
        var res = await svc.CheckForUpdatesAsync("5.1.0", "stable", baseUrl);
        await serverTask;

        Assert.False(res.UpdateAvailable);
        Assert.True(res.IsOfflineOrError);
        Assert.Null(res.Manifest);
    }

    [Fact]
    public async Task Upd001_DownloadAndVerifyPackage_SucceedsForValidSignedZip_AndDeletesTempOnTamper()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        using var rsa = RSA.Create(2048);
        using var wrongRsa = RSA.Create(2048);
        var pubPem = rsa.ExportSubjectPublicKeyInfoPem();
        var privPem = rsa.ExportPkcs8PrivateKeyPem();
        var wrongPrivPem = wrongRsa.ExportPkcs8PrivateKeyPem();

        var zipBytes = CreateZipBytes(("app.txt", "release-5.4.0"));
        var sha256 = Convert.ToHexString(SHA256.HashData(zipBytes)).ToLowerInvariant();
        var validSig = SignBytesBase64(zipBytes, privPem);
        var wrongSig = SignBytesBase64(zipBytes, wrongPrivPem);

        var port = GetFreeLoopbackPort();
        var baseUrl = $"http://127.0.0.1:{port}";
        var packageUrl = $"{baseUrl}/stable/releases/5.4.0/package.zip";
        var validManifest = new UpdateManifestDto(
            UpdateClientService.ExpectedProduct, "stable", "5.4.0", "5.0.0",
            "Signed release", packageUrl, sha256, validSig);

        using var listener = new HttpListener();
        listener.Prefixes.Add($"{baseUrl}/");
        listener.Start();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var serverTask = Task.Run(async () =>
        {
            // Serve 4 requests: manifest, valid zip, bad-sha zip, bad-sig zip
            for (var i = 0; i < 4; i++)
            {
                var ctx = await listener.GetContextAsync();
                byte[] body;
                if (ctx.Request.RawUrl == "/stable/manifest.json")
                {
                    body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(validManifest));
                    ctx.Response.ContentType = "application/json";
                }
                else
                {
                    body = zipBytes;
                    ctx.Response.ContentType = "application/zip";
                }
                ctx.Response.StatusCode = 200;
                ctx.Response.ContentLength64 = body.Length;
                await ctx.Response.OutputStream.WriteAsync(body, cts.Token);
                ctx.Response.Close();
            }
        }, cts.Token);

        using var svc = new UpdateClientService(_factory, updatePublicKeyPem: pubPem, allowLoopbackHttpForTesting: true);

        // 1. Check + download valid signed zip
        var check = await svc.CheckForUpdatesAsync("5.1.0", "stable", baseUrl, cts.Token);
        Assert.True(check.UpdateAvailable);

        var updatesDir = Path.Combine(_tempDir, "updates");
        var (manifestPath, pkgPath) = await svc.DownloadAndVerifyPackageAsync(check.Manifest!, updatesDir, cts.Token);
        Assert.True(File.Exists(manifestPath));
        Assert.True(File.Exists(pkgPath));

        // 2. Reject SHA-256 mismatch and ensure temp/package deleted
        var badShaManifest = validManifest with { LatestVersion = "5.4.1", Sha256 = new string('f', 64) };
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.DownloadAndVerifyPackageAsync(badShaManifest, updatesDir, cts.Token));
        var dir541 = Path.Combine(updatesDir, "5.4.1");
        Assert.False(File.Exists(Path.Combine(dir541, "package.zip")));
        Assert.Empty(Directory.GetFiles(dir541, "*.tmp"));

        // 3. Reject invalid/wrong-key RSA signature and ensure temp/package deleted
        var badSigManifest = validManifest with { LatestVersion = "5.4.2", Signature = wrongSig };
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.DownloadAndVerifyPackageAsync(badSigManifest, updatesDir, cts.Token));
        var dir542 = Path.Combine(updatesDir, "5.4.2");
        Assert.False(File.Exists(Path.Combine(dir542, "package.zip")));
        Assert.Empty(Directory.GetFiles(dir542, "*.tmp"));

        await serverTask;
    }

    // -------------------------------------------------------------------------
    // UPD-002 & UPD-003: Live Parent PID Abort + Rollback with WAL Sidecar Cleanup
    // -------------------------------------------------------------------------

    [Fact]
    public void Upd002_ApplyUpdate_AbortsWithExitCode4_WhenParentPidIsAlive()
    {
        var manifestPath = Path.Combine(_tempDir, "manifest.json");
        var pkgPath = Path.Combine(_tempDir, "pkg.zip");
        var pubPath = Path.Combine(_tempDir, "pub.pem");
        File.WriteAllText(manifestPath, "{}");
        File.WriteAllBytes(pkgPath, Array.Empty<byte>());
        File.WriteAllText(pubPath, "unused");

        // Current test runner PID is guaranteed alive
        var res = UpdateApplier.ApplyUpdate(
            manifestPath,
            pkgPath,
            pubPath,
            Path.Combine(_tempDir, "install"),
            Path.Combine(_tempDir, "retailpos.db"),
            skipProcessCheck: false,
            parentPid: Environment.ProcessId);

        Assert.Equal(4, res.ExitCode);
        Assert.Contains("ABORTED", res.Message, StringComparison.OrdinalIgnoreCase);

        // Also verify WaitForTargetProcessExit returns false promptly when child process stays alive
        using var child = Process.Start(new ProcessStartInfo
        {
            FileName = OperatingSystem.IsWindows() ? "cmd.exe" : "/bin/sleep",
            Arguments = OperatingSystem.IsWindows() ? "/c ping -n 10 127.0.0.1 >nul" : "10",
            UseShellExecute = false,
            CreateNoWindow = true
        });
        Assert.NotNull(child);
        try
        {
            var exited = UpdateApplier.WaitForTargetProcessExit(timeoutMs: 150, parentPid: child!.Id);
            Assert.False(exited);
        }
        finally
        {
            try { if (child is not null && !child.HasExited) child.Kill(entireProcessTree: true); } catch { }
        }
    }

    [Fact]
    public async Task Upd003_ApplyUpdate_RollsBackAddedFiles_RemovesWalSidecars_AndRestoresDatabase()
    {
        using var rsa = RSA.Create(2048);
        var pubPem = rsa.ExportSubjectPublicKeyInfoPem();
        var privPem = rsa.ExportPkcs8PrivateKeyPem();

        var installDir = Path.Combine(_tempDir, "install");
        var subDir = Path.Combine(installDir, "cfg");
        Directory.CreateDirectory(subDir);
        File.WriteAllText(Path.Combine(installDir, "app.dll"), "v1-original-dll");
        File.WriteAllText(Path.Combine(subDir, "settings.txt"), "v1-settings");

        // Create a real WAL-mode SQLite database inside installDir with known pre-update data
        var dbPath = Path.Combine(installDir, "retailpos.db");
        var factory = new SqliteConnectionFactory(dbPath);
        await new DatabaseMigrationRunner(factory).MigrateAsync();
        await new SettingsRepository(factory).SetValueAsync("update.test.marker", "before-update");

        // Build signed zip that adds a new file, overwrites app.dll, writes stale WAL/SHM sidecars,
        // and then fails mid-extraction via zip-slip
        var zipBytes = CreateZipBytes(
            ("added_new.dll", "should-be-deleted-on-rollback"),
            ("app.dll", "corrupted-v2-dll"),
            ("retailpos.db-wal", "stale-wal-bytes"),
            ("retailpos.db-shm", "stale-shm-bytes"),
            ("../../escaped_evil.txt", "zip-slip"));
        var sha = Convert.ToHexString(SHA256.HashData(zipBytes)).ToLowerInvariant();
        var sig = SignBytesBase64(zipBytes, privPem);

        var pkgPath = Path.Combine(_tempDir, "bad_update.zip");
        var manifestPath = Path.Combine(_tempDir, "manifest.json");
        var pubPath = Path.Combine(_tempDir, "pub.pem");
        await File.WriteAllBytesAsync(pkgPath, zipBytes);
        await File.WriteAllTextAsync(pubPath, pubPem);
        await File.WriteAllTextAsync(manifestPath, JsonSerializer.Serialize(new
        {
            Product = "XONIT-RETAIL-POS",
            Channel = "stable",
            LatestVersion = "5.9.0",
            MinimumVersion = "5.0.0",
            ReleaseNotes = "Failing zip-slip test",
            PackageUrl = "https://updates.xonitspace.com/bad.zip",
            Sha256 = sha,
            Signature = sig
        }));

        var res = UpdateApplier.ApplyUpdate(manifestPath, pkgPath, pubPath, installDir, dbPath, skipProcessCheck: true);

        Assert.Equal(5, res.ExitCode);
        Assert.Contains("ROLLED BACK", res.Message, StringComparison.OrdinalIgnoreCase);

        // Newly added file must be removed; pre-existing files restored; no traversal file written
        Assert.False(File.Exists(Path.Combine(installDir, "added_new.dll")));
        Assert.False(File.Exists(Path.Combine(_tempDir, "escaped_evil.txt")));
        Assert.Equal("v1-original-dll", await File.ReadAllTextAsync(Path.Combine(installDir, "app.dll")));
        Assert.Equal("v1-settings", await File.ReadAllTextAsync(Path.Combine(subDir, "settings.txt")));

        // Stale WAL/SHM sidecars removed and DB intact with pre-update data
        Assert.False(File.Exists(dbPath + "-wal"));
        Assert.False(File.Exists(dbPath + "-shm"));
        Assert.Equal("before-update", await new SettingsRepository(factory).GetValueAsync("update.test.marker"));

        var verifyConnStr = new SqliteConnectionStringBuilder { DataSource = dbPath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString();
        await using var verifyConn = new SqliteConnection(verifyConnStr);
        await verifyConn.OpenAsync();
        Assert.Equal("ok", await verifyConn.ExecuteScalarAsync<string>("PRAGMA integrity_check;"));
    }

    // -------------------------------------------------------------------------
    // BKP-001: WAL-Safe Backup Restore with Active Pooled Connections
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Bkp001_RestoreBackupAsync_ClearsPoolsAndWal_AndRestoresPriorSnapshotCleanly()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var settings = new SettingsRepository(_factory);
        var backupSvc = new SqliteBackupService(_factory);

        await settings.SetValueAsync("bkp.marker", "state-v1");
        var backupDir = Path.Combine(_tempDir, "backups");
        var safetyDir = Path.Combine(_tempDir, "safety");
        var backup = await backupSvc.CreateBackupAsync(backupDir, "manual");
        Assert.Equal("ok", backup.IntegrityStatus);

        // Perform additional pooled WAL writes AFTER the backup
        await settings.SetValueAsync("bkp.marker", "state-v2-post-backup");
        await settings.SetValueAsync("bkp.extra", "should-disappear-after-restore");

        // Ensure a pooled connection was opened/returned right before restore
        await using (var pooled = await _factory.OpenConnectionAsync())
        {
            var mode = await pooled.ExecuteScalarAsync<string>("PRAGMA journal_mode;");
            Assert.Equal("wal", mode?.ToLowerInvariant());
        }

        await backupSvc.RestoreBackupAsync(backup.FilePath, safetyDir);

        // Subsequent pooled read must see state-v1, NOT state-v2, and DB integrity must be ok
        Assert.Equal("state-v1", await settings.GetValueAsync("bkp.marker"));
        Assert.Null(await settings.GetValueAsync("bkp.extra"));
        Assert.Equal("ok", await backupSvc.VerifyIntegrityAsync(_factory.DatabasePath));
        Assert.True(Directory.EnumerateFiles(safetyDir, "retailpos_pre-restore_*.db").Any());
    }

    public void Dispose()
    {
        try
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, true);
        }
        catch { }
    }
}
