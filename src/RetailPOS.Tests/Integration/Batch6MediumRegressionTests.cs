using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dapper;
using Microsoft.Data.Sqlite;
using RetailPOS.Core.Entities;
using RetailPOS.Infrastructure.Backup;
using RetailPOS.Infrastructure.Compliance;
using RetailPOS.Infrastructure.Database;
using RetailPOS.Infrastructure.Updates;
using RetailPOS.Updater;
using RetailPOS.Updater.Verification;

namespace RetailPOS.Tests.Integration;

public sealed class Batch6MediumRegressionTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;

    public Batch6MediumRegressionTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"xonit_b6_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "retailpos.db"));
    }

    private static int GetFreeLoopbackPort()
    {
        using var tcp = new TcpListener(IPAddress.Loopback, 0);
        tcp.Start();
        return ((IPEndPoint)tcp.LocalEndpoint).Port;
    }

    private static (string PublicPem, string PrivatePem) GenerateKeyPair()
    {
        using var rsa = RSA.Create(2048);
        return (rsa.ExportSubjectPublicKeyInfoPem(), rsa.ExportPkcs8PrivateKeyPem());
    }

    private static string SignBytesBase64(byte[] data, string privateKeyPem)
    {
        using var rsa = RSA.Create();
        rsa.ImportFromPem(privateKeyPem);
        return Convert.ToBase64String(rsa.SignData(data, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
    }

    // -------------------------------------------------------------------------
    // UPD-004, UPD-005, UPD-006, UPD-007
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData("5.2.0", "5.2.0-beta.1", true)]
    [InlineData("5.2.0-beta.10", "5.2.0-beta.2", true)]
    [InlineData("5.2.0-alpha.1", "5.2.0-beta.1", false)]
    [InlineData("5.2.0-beta.1", "5.2.0-alpha.1", true)]
    [InlineData("5.2.0+build.123", "5.2.0+build.456", false)]
    [InlineData("5.2.1+exp.sha", "5.2.0+exp.sha", true)]
    public void Upd007_IsNewerVersion_FollowsSemVer200Precedence(string latest, string current, bool expected)
    {
        Assert.Equal(expected, UpdateClientService.IsNewerVersion(latest, current));
    }

    [Fact]
    public async Task Upd004_005_006_UpdaterHandlesWindowsBackslashes_StreamsVerification_CleansRollback_AndWritesFromVersion()
    {
        var (pubPem, privPem) = GenerateKeyPair();
        var installDir = Path.Combine(_tempDir, "install");
        var dbDir = Path.Combine(_tempDir, "db");
        Directory.CreateDirectory(installDir);
        Directory.CreateDirectory(dbDir);
        File.WriteAllText(Path.Combine(installDir, "app.dll"), "v1");

        var dbPath = Path.Combine(dbDir, "retailpos.db");
        var dbFactory = new SqliteConnectionFactory(dbPath);
        await new DatabaseMigrationRunner(dbFactory).MigrateAsync();

        // Build ZIP with Windows-style '\' separator entry
        var pkgPath = Path.Combine(_tempDir, "win_paths.zip");
        using (var ms = new MemoryStream())
        {
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            {
                zip.CreateEntry(@"sub\dir\");
                var fileEntry = zip.CreateEntry(@"sub\dir\hello.txt");
                using (var w = new StreamWriter(fileEntry.Open(), Encoding.UTF8))
                {
                    w.Write("windows-separator-ok");
                }

                var appEntry = zip.CreateEntry("app.dll");
                using (var w2 = new StreamWriter(appEntry.Open(), Encoding.UTF8))
                {
                    w2.Write("v2");
                }
            }
            await File.WriteAllBytesAsync(pkgPath, ms.ToArray());
        }

        // Verify streaming PackageVerifier API
        var streamedHash = PackageVerifier.ComputeSha256HashFromFile(pkgPath);
        var expectedSha = PackageVerifier.ComputeSha256HexFromFile(pkgPath);
        var sig = SignBytesBase64(await File.ReadAllBytesAsync(pkgPath), privPem);
        Assert.True(PackageVerifier.VerifyHash(streamedHash, expectedSha));
        Assert.True(PackageVerifier.VerifyPackageHashFromFile(pkgPath, expectedSha));
        Assert.True(PackageVerifier.VerifySignatureFromFile(pkgPath, sig, pubPem));

        var manifestPath = Path.Combine(_tempDir, "manifest.json");
        var pubPath = Path.Combine(_tempDir, "pub.pem");
        await File.WriteAllTextAsync(pubPath, pubPem);
        await File.WriteAllTextAsync(manifestPath, JsonSerializer.Serialize(new
        {
            Product = "XONIT-RETAIL-POS",
            Channel = "stable",
            LatestVersion = "5.4.0",
            MinimumVersion = "5.0.0",
            ReleaseNotes = "Batch 6 updater test",
            PackageUrl = "https://updates.xonitspace.com/5.4.0.zip",
            Sha256 = expectedSha,
            Signature = sig
        }));

        // 1. Direct UpdateApplier.ApplyUpdate deletes rollbackDir on success (RollbackDirectory == null)
        var applyRes = UpdateApplier.ApplyUpdate(manifestPath, pkgPath, pubPath, installDir, dbPath, skipProcessCheck: true);
        Assert.Equal(0, applyRes.ExitCode);
        Assert.Null(applyRes.RollbackDirectory);
        Assert.Equal("windows-separator-ok", await File.ReadAllTextAsync(Path.Combine(installDir, "sub", "dir", "hello.txt")));
        Assert.Equal("v2", await File.ReadAllTextAsync(Path.Combine(installDir, "app.dll")));

        // 2. CLI runner with --from-version 5.1.0 writes FromVersion into Updates/last_update_result.json
        var updaterDll = typeof(UpdateApplier).Assembly.Location;
        var userDotnet = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dotnet", OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");
        var dotnetExe = File.Exists(userDotnet) ? userDotnet : "dotnet";
        using var proc = Process.Start(new ProcessStartInfo
        {
            FileName = dotnetExe,
            ArgumentList =
            {
                "exec",
                updaterDll,
                manifestPath,
                pkgPath,
                pubPath,
                installDir,
                dbPath,
                "--skip-process-check",
                "--from-version",
                "5.1.0"
            },
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        });
        Assert.NotNull(proc);
        await proc!.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(0, proc.ExitCode);

        var lastResultPath = Path.Combine(_tempDir, "Updates", "last_update_result.json");
        Assert.True(File.Exists(lastResultPath));
        using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(lastResultPath));
        Assert.Equal("5.1.0", doc.RootElement.GetProperty("FromVersion").GetString());
        Assert.Equal("5.4.0", doc.RootElement.GetProperty("ToVersion").GetString());
        Assert.Equal("succeeded", doc.RootElement.GetProperty("Status").GetString());

        // 3. UpdateClientService history preserves FromVersion
        using var client = new UpdateClientService(dbFactory);
        await client.RecordUpdateHistoryAsync(new UpdateHistoryRecord
        {
            FromVersion = "5.1.0",
            ToVersion = "5.4.0",
            Status = "succeeded",
            Message = "Updated",
            ExecutedAtUtc = DateTime.UtcNow
        });
        var hist = await client.GetUpdateHistoryAsync(5);
        Assert.Equal("5.1.0", Assert.Single(hist).FromVersion);
    }

    // -------------------------------------------------------------------------
    // BKP-003: Distinct Millisecond-Stamped Backups in Same Second
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Bkp003_CreateBackupAsync_RapidConsecutiveCallsProduceDistinctFilesWithoutOverwrite()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var backupSvc = new SqliteBackupService(_factory);
        var backupDir = Path.Combine(_tempDir, "rapid_backups");

        var b1 = await backupSvc.CreateBackupAsync(backupDir, "manual");
        var b2 = await backupSvc.CreateBackupAsync(backupDir, "manual");
        var b3 = await backupSvc.CreateBackupAsync(backupDir, "manual");

        var paths = new[] { b1.FilePath, b2.FilePath, b3.FilePath };
        Assert.Equal(3, paths.Distinct(StringComparer.Ordinal).Count());
        Assert.All(paths, p => Assert.True(File.Exists(p)));
    }

    // -------------------------------------------------------------------------
    // BKP-004: GoogleDriveBackupService Escaping, Streaming Upload, Error Details
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Bkp004_GoogleDriveBackupService_EscapesQuery_StreamsUpload_AndSurfacesHttpErrorDetails()
    {
        var port = GetFreeLoopbackPort();
        var baseUrl = $"http://127.0.0.1:{port}";
        using var listener = new HttpListener();
        listener.Prefixes.Add($"{baseUrl}/");
        listener.Start();

        string? capturedSearchQuery = null;
        string? capturedUploadBody = null;
        var mode = "ok";

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var serverTask = Task.Run(async () =>
        {
            // 4 requests: search folder, upload file, 400 error, 500 error
            for (var i = 0; i < 4; i++)
            {
                var ctx = await listener.GetContextAsync();
                var currentMode = Volatile.Read(ref mode);

                if (currentMode == "400")
                {
                    var errBytes = Encoding.UTF8.GetBytes("""{"error":{"message":"invalid_query_syntax_here"}}""");
                    ctx.Response.StatusCode = 400;
                    ctx.Response.ContentType = "application/json";
                    ctx.Response.ContentLength64 = errBytes.Length;
                    await ctx.Response.OutputStream.WriteAsync(errBytes, cts.Token);
                    ctx.Response.Close();
                    continue;
                }

                if (currentMode == "500")
                {
                    var errBytes = Encoding.UTF8.GetBytes("drive_backend_explosion_500");
                    ctx.Response.StatusCode = 500;
                    ctx.Response.ContentLength64 = errBytes.Length;
                    await ctx.Response.OutputStream.WriteAsync(errBytes, cts.Token);
                    ctx.Response.Close();
                    continue;
                }

                if (ctx.Request.HttpMethod == "GET" && ctx.Request.Url!.AbsolutePath == "/drive/v3/files")
                {
                    capturedSearchQuery = ctx.Request.QueryString["q"];
                    var okBytes = Encoding.UTF8.GetBytes("""{"files":[{"id":"fld_escaped_1","name":"Test's\\Folder"}]}""");
                    ctx.Response.StatusCode = 200;
                    ctx.Response.ContentType = "application/json";
                    ctx.Response.ContentLength64 = okBytes.Length;
                    await ctx.Response.OutputStream.WriteAsync(okBytes, cts.Token);
                    ctx.Response.Close();
                }
                else if (ctx.Request.HttpMethod == "POST" && ctx.Request.Url!.AbsolutePath == "/upload/drive/v3/files")
                {
                    using var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
                    capturedUploadBody = await reader.ReadToEndAsync(cts.Token);
                    var okBytes = Encoding.UTF8.GetBytes("""{"id":"up_1","name":"bkp.db","size":"21","createdTime":"2026-12-28T10:00:00Z"}""");
                    ctx.Response.StatusCode = 200;
                    ctx.Response.ContentType = "application/json";
                    ctx.Response.ContentLength64 = okBytes.Length;
                    await ctx.Response.OutputStream.WriteAsync(okBytes, cts.Token);
                    ctx.Response.Close();
                }
            }
        }, cts.Token);

        using var drive = new GoogleDriveBackupService(tokenEndpoint: $"{baseUrl}/token", driveApiBase: baseUrl);

        // 1. Backslash and single-quote escaping in folder query
        var folderId = await drive.EnsureBackupFolderAsync("tok_1", @"Test's\Folder", cts.Token);
        Assert.Equal("fld_escaped_1", folderId);
        Assert.NotNull(capturedSearchQuery);
        Assert.Contains(@"Test\'s\\Folder", capturedSearchQuery, StringComparison.Ordinal);

        // 2. Streaming upload sends file content
        var localBackup = Path.Combine(_tempDir, "bkp.db");
        await File.WriteAllTextAsync(localBackup, "STREAMED-SQLITE-BYTES", cts.Token);
        var uploaded = await drive.UploadBackupAsync("tok_1", folderId, localBackup, cts.Token);
        Assert.Equal("up_1", uploaded.FileId);
        Assert.Contains("STREAMED-SQLITE-BYTES", capturedUploadBody, StringComparison.Ordinal);

        // 3. HTTP 400 & 500 include status code and body snippet
        Volatile.Write(ref mode, "400");
        var ex400 = await Assert.ThrowsAsync<HttpRequestException>(() =>
            drive.EnsureBackupFolderAsync("tok_1", "Any", cts.Token));
        Assert.Contains("400", ex400.Message, StringComparison.Ordinal);
        Assert.Contains("invalid_query_syntax_here", ex400.Message, StringComparison.Ordinal);

        Volatile.Write(ref mode, "500");
        var ex500 = await Assert.ThrowsAsync<HttpRequestException>(() =>
            drive.ListBackupsAsync("tok_1", "fld_1", cancellationToken: cts.Token));
        Assert.Contains("500", ex500.Message, StringComparison.Ordinal);
        Assert.Contains("drive_backend_explosion_500", ex500.Message, StringComparison.Ordinal);

        await serverTask;
    }

    // -------------------------------------------------------------------------
    // DB-001: Custom busyTimeoutSeconds Sets PRAGMA busy_timeout
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Db001_SqliteConnectionFactory_SetsBusyTimeoutPragmaFromConstructor()
    {
        var dbPath = Path.Combine(_tempDir, "busy_timeout.db");
        var customFactory = new SqliteConnectionFactory(dbPath, busyTimeoutSeconds: 12);

        await using var conn = await customFactory.OpenConnectionAsync();
        var busyTimeoutMs = await conn.ExecuteScalarAsync<long>("PRAGMA busy_timeout;");
        Assert.Equal(12_000L, busyTimeoutMs);
    }

    // -------------------------------------------------------------------------
    // CMP-001: Atomic Enqueue, Corrupt Quarantine, Path Traversal Rejection
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Cmp001_OfflineFiscalQueue_WritesAtomically_QuarantinesCorrupt_AndBlocksPathTraversal()
    {
        var queueRoot = Path.Combine(_tempDir, "fiscal_q");
        var queue = new OfflineFiscalSubmissionQueue(queueRoot);

        // 1. Atomic enqueue leaves no .tmp files
        var id = await queue.EnqueueAsync("TAX_INVOICE", "26DEC_XFSM_00001", "{\"gross\":5000}");
        var pendingDir = Path.Combine(queueRoot, "pending");
        var corruptDir = Path.Combine(queueRoot, "corrupt");
        Assert.Empty(Directory.GetFiles(pendingDir, "*.tmp"));

        // 2. Corrupt JSON in pending/ is quarantined to corrupt/ without halting valid items
        var corruptFile = Path.Combine(pendingDir, "0000_corrupt_entry.json");
        await File.WriteAllTextAsync(corruptFile, "{invalid-json-payload");

        var pending = await queue.GetPendingAsync();
        var validItem = Assert.Single(pending);
        Assert.Equal(id, validItem.QueueId);
        Assert.False(File.Exists(corruptFile));
        Assert.True(File.Exists(Path.Combine(corruptDir, "0000_corrupt_entry.json")));

        // 3. Traversal queue IDs are rejected with ArgumentException
        await Assert.ThrowsAsync<ArgumentException>(() => queue.MarkSubmittedAsync("../bad"));
        await Assert.ThrowsAsync<ArgumentException>(() => queue.MarkSubmittedAsync("a/b"));
        await Assert.ThrowsAsync<ArgumentException>(() => queue.MarkSubmittedAsync(@"a\b"));

        // Valid mark-submitted still works cleanly
        await queue.MarkSubmittedAsync(id);
        Assert.Empty(await queue.GetPendingAsync());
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
