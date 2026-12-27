using System.Security.Cryptography;
using RetailPOS.Application.Services;
using RetailPOS.Core.Interfaces;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Infrastructure.Compliance;
using RetailPOS.Infrastructure.Database;
using RetailPOS.Infrastructure.Hardware;
using RetailPOS.Infrastructure.Repositories;
using RetailPOS.Infrastructure.Security;

namespace RetailPOS.E2E.Tests;

/// <summary>
/// End-to-end tests for security, licensing, binary integrity, offline fiscal queue,
/// password recovery, cash drawer pulse, and TSPL barcode label printer adapters.
/// </summary>
public sealed class SecurityHardwareAndComplianceE2ETests : IDisposable
{
    private readonly string _tempDir;

    public SecurityHardwareAndComplianceE2ETests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"xonit_e2e_sec_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public async Task HardwareAdapters_WriteExactCashDrawerKickAndTsplBarcodeLabelCommands()
    {
        // Cash drawer kick pulse
        var drawerOut = Path.Combine(_tempDir, "drawer.bin");
        await new EscPosCashDrawer(drawerOut).OpenDrawerAsync();
        Assert.Equal(EscPosCashDrawer.StandardKickCommand, await File.ReadAllBytesAsync(drawerOut));

        // TSPL barcode label output
        var labelOut = Path.Combine(_tempDir, "label.tspl");
        var req = new BarcodeLabelRequest("USB-C Data Cable 1m", "ELC-01", "4792024000018", Money.ToMinorUnits(490m));
        await new TsplLabelPrinter(labelOut).PrintLabelAsync(req, copies: 3);
        var tspl = await File.ReadAllTextAsync(labelOut);
        Assert.Contains("BARCODE 16,66,\"128\"", tspl);
        Assert.Contains("4792024000018", tspl);
        Assert.Contains("PRINT 3,1", tspl);
        Assert.Contains("Rs. 490.00", tspl);
    }

    [Fact]
    public async Task OfflineFiscalQueue_PersistsPendingAndArchivesSubmitted()
    {
        var qDir = Path.Combine(_tempDir, "fiscal_queue");
        var queue = new OfflineFiscalSubmissionQueue(qDir);
        var id = await queue.EnqueueAsync("TAX_INVOICE", "26DEC_XFSM_00001", "{\"gross\":118000}");
        var pending = await queue.GetPendingAsync();
        Assert.Single(pending);
        Assert.Equal(64, pending[0].Sha256Hex.Length);

        await queue.MarkSubmittedAsync(id);
        Assert.Empty(await queue.GetPendingAsync());
        Assert.True(File.Exists(Path.Combine(qDir, "submitted", $"{id}.json")));
    }

    [Fact]
    public void BinaryIntegrityAndRsaLicensing_DetectTamperingAndDeviceMismatch()
    {
        // Binary SHA-256 manifest
        var f1 = Path.Combine(_tempDir, "XONIT.RetailPOS.dll");
        var f2 = Path.Combine(_tempDir, "RetailPOS.Core.dll");
        File.WriteAllText(f1, "desktop-v5");
        File.WriteAllText(f2, "core-v5");
        var manifest = Path.Combine(_tempDir, "integrity_manifest.json");
        BinaryIntegrityChecker.SaveManifest(manifest, BinaryIntegrityChecker.GenerateManifest(_tempDir, new[] { "XONIT.RetailPOS.dll", "RetailPOS.Core.dll" }));
        Assert.True(BinaryIntegrityChecker.VerifyManifest(_tempDir, manifest).IsValid);

        File.WriteAllText(f1, "tampered");
        File.Delete(f2);
        var check = BinaryIntegrityChecker.VerifyManifest(_tempDir, manifest);
        Assert.False(check.IsValid);
        Assert.Contains("XONIT.RetailPOS.dll", check.MismatchedFiles);
        Assert.Contains("RetailPOS.Core.dll", check.MissingFiles);

        // RSA-2048 hardware-bound license
        using var rsa = RSA.Create(2048);
        var pub = rsa.ExportSubjectPublicKeyInfoPem();
        var priv = rsa.ExportPkcs8PrivateKeyPem();
        var devA = DeviceFingerprint.FormatFromRawSeed("POS-TERMINAL-A");
        var devB = DeviceFingerprint.FormatFromRawSeed("POS-TERMINAL-B");
        var code = LicenseVerifier.SignActivationCodeForProvisioning(
            new LicensePayload(LicenseVerifier.ExpectedProduct, "E2E Store", "Enterprise", devA, DateTime.UtcNow), priv);
        var verifier = new LicenseVerifier(pub);
        Assert.True(verifier.Verify(code, devA).IsValid);
        Assert.False(verifier.Verify(code, devB).IsValid);
    }

    [Fact]
    public async Task Auth_PasswordChangeAndRecoveryCodeReset_WorkEndToEnd()
    {
        var dbPath = Path.Combine(_tempDir, "auth.db");
        var factory = new SqliteConnectionFactory(dbPath);
        await new DatabaseMigrationRunner(factory).MigrateAsync();
        var auth = new AuthService(new UserRepository(factory), new Pbkdf2PasswordHasher(10_000), new AuditLogRepository(factory));

        var setup = await auth.CreateInitialAdminAsync("admin", "Admin User", "InitialPass!1");
        await auth.ChangePasswordAsync(setup.UserId, "InitialPass!1", "ChangedPass!2");
        var logged = await auth.LoginAsync("admin", "ChangedPass!2");
        Assert.Equal("admin", logged.Username);

        await auth.ResetPasswordWithRecoveryCodeAsync("admin", setup.RecoveryCode, "RecoveredPass!3");
        var recovered = await auth.LoginAsync("admin", "RecoveredPass!3");
        Assert.Equal("admin", recovered.Username);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true); } catch { }
    }
}
