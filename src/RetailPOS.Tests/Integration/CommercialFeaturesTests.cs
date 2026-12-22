using System.Security.Cryptography;
using RetailPOS.Core.Entities;
using RetailPOS.Infrastructure.Backup;
using RetailPOS.Infrastructure.Database;
using RetailPOS.Infrastructure.Repositories;
using RetailPOS.Infrastructure.Security;

namespace RetailPOS.Tests.Integration;

public sealed class CommercialFeaturesTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;

    public CommercialFeaturesTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"xonit_comm_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "retailpos.db"));
    }

    [Fact]
    public void LicenseVerifier_AcceptsValidSignature_RejectsTamperedOrWrongInstallation()
    {
        using var rsa = RSA.Create(2048);
        var pubPem = rsa.ExportRSAPublicKeyPem();
        var privPem = rsa.ExportRSAPrivateKeyPem();

        var payload = new LicensePayload(
            LicenseVerifier.ExpectedProduct,
            "Demo Supermarket",
            "Lifetime",
            "INST-1234",
            DateTime.UtcNow);

        var signedJson = LicenseVerifier.SignLicenseForProvisioning(payload, privPem);
        var verifier = new LicenseVerifier(pubPem);

        var ok = verifier.Verify(signedJson, "INST-1234");
        Assert.True(ok.IsValid);
        Assert.Equal("Demo Supermarket", ok.Payload!.CustomerName);

        var wrongInstall = verifier.Verify(signedJson, "INST-9999");
        Assert.False(wrongInstall.IsValid);

        var tampered = verifier.Verify(signedJson.Replace("a", "b"), "INST-1234");
        Assert.False(tampered.IsValid);
    }

    [Fact]
    public async Task BackupAndRestore_PreservesDataWithValidIntegrityCheck()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var catRepo = new CategoryRepository(_factory);
        await catRepo.CreateAsync(new Category { Name = "Snacks", IsActive = true, CreatedAtUtc = DateTime.UtcNow });

        var backupSvc = new SqliteBackupService(_factory);
        var backupDir = Path.Combine(_tempDir, "backups");
        var record = await backupSvc.CreateBackupAsync(backupDir, "manual");
        Assert.Equal("ok", record.IntegrityStatus);
        Assert.True(File.Exists(record.FilePath));
        Assert.True(record.SizeBytes > 0);

        // Mutate live DB after backup
        await catRepo.CreateAsync(new Category { Name = "AfterBackup", IsActive = true, CreatedAtUtc = DateTime.UtcNow });
        Assert.Contains(await catRepo.GetAllAsync(), c => c.Name == "AfterBackup");

        // Restore backup -> AfterBackup disappears
        await backupSvc.RestoreBackupAsync(record.FilePath);
        var restoredCategories = await catRepo.GetAllAsync();
        Assert.Contains(restoredCategories, c => c.Name == "Snacks");
        Assert.DoesNotContain(restoredCategories, c => c.Name == "AfterBackup");
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, true);
        }
        catch { }
    }
}
