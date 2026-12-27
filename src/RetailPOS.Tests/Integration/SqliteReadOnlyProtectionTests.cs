using RetailPOS.Application.Services;
using RetailPOS.Infrastructure.Backup;
using RetailPOS.Infrastructure.Database;
using RetailPOS.Infrastructure.Repositories;
using RetailPOS.Infrastructure.Security;

namespace RetailPOS.Tests.Integration;

public sealed class SqliteReadOnlyProtectionTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _dbPath;

    public SqliteReadOnlyProtectionTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"xonit_ro_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _dbPath = Path.Combine(_tempDir, "retailpos.db");
    }

    [Fact]
    public async Task ConnectionFactory_ClearsReadOnlyFlag_AndAllowsLoginAfterIntegrityCheck()
    {
        var initialFactory = new SqliteConnectionFactory(_dbPath);
        await new DatabaseMigrationRunner(initialFactory).MigrateAsync();
        var auth = new AuthService(new UserRepository(initialFactory), new Pbkdf2PasswordHasher(10_000));
        await auth.CreateInitialAdminAsync("admin", "Admin", "Secret123!");

        // Simulate ReadOnly integrity check (like backup verification)
        var backupSvc = new SqliteBackupService(initialFactory);
        Assert.Equal("ok", await backupSvc.VerifyIntegrityAsync(_dbPath));

        // Simulate accidentally marked ReadOnly attribute (e.g., copied from USB/ZIP)
        var attrs = File.GetAttributes(_dbPath);
        File.SetAttributes(_dbPath, attrs | FileAttributes.ReadOnly);

        // New factory clears ReadOnly attribute automatically so LoginAsync (which writes LastLoginAtUtc) succeeds
        var reopened = new SqliteConnectionFactory(_dbPath);
        var reopenedAuth = new AuthService(new UserRepository(reopened), new Pbkdf2PasswordHasher(10_000));
        var user = await reopenedAuth.LoginAsync("admin", "Secret123!");
        Assert.Equal("admin", user.Username);
    }

    public void Dispose()
    {
        try
        {
            if (File.Exists(_dbPath))
                File.SetAttributes(_dbPath, FileAttributes.Normal);
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, true);
        }
        catch { }
    }
}
