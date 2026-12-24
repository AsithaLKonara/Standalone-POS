using Dapper;
using RetailPOS.Infrastructure.Database;

namespace RetailPOS.Tests.Integration;

public sealed class DatabaseMigrationTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _dbPath;

    public DatabaseMigrationTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"xonit_pos_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _dbPath = Path.Combine(_tempDir, "retailpos.db");
    }

    [Fact]
    public async Task MigrateAsync_CreatesSchemaAndIsIdempotent()
    {
        var factory = new SqliteConnectionFactory(_dbPath);
        var runner = new DatabaseMigrationRunner(factory);

        var firstRun = await runner.MigrateAsync();
        Assert.True(firstRun >= 4, $"Expected at least 4 migrations applied, got {firstRun}");

        // Re-running should apply 0 migrations
        var secondRun = await runner.MigrateAsync();
        Assert.Equal(0, secondRun);

        await using var conn = await factory.OpenConnectionAsync();

        var journalMode = await conn.ExecuteScalarAsync<string>("PRAGMA journal_mode;");
        Assert.Equal("wal", journalMode?.ToLowerInvariant());

        var foreignKeys = await conn.ExecuteScalarAsync<long>("PRAGMA foreign_keys;");
        Assert.Equal(1L, foreignKeys);

        var unitCount = await conn.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM Units;");
        Assert.True(unitCount >= 7);

        var categoryCount = await conn.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM Categories WHERE Name = 'General';");
        Assert.Equal(1L, categoryCount);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, true);
        }
        catch
        {
            // ignore cleanup errors on pooled handles
        }
    }
}
