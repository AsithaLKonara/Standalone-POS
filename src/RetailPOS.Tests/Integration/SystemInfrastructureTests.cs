using RetailPOS.Core.Entities;
using RetailPOS.Infrastructure.Database;
using RetailPOS.Infrastructure.Logging;
using RetailPOS.Infrastructure.Repositories;

namespace RetailPOS.Tests.Integration;

public sealed class SystemInfrastructureTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;

    public SystemInfrastructureTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"xonit_sys_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "retailpos.db"));
    }

    [Fact]
    public async Task SettingsAndAuditLogs_PersistAndRetrieve()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();

        var settings = new SettingsRepository(_factory);
        await settings.SetValueAsync("store.name", "XONIT Mart");
        Assert.Equal("XONIT Mart", await settings.GetValueAsync("store.name"));
        await settings.SetValueAsync("store.name", "XONIT Super");
        Assert.Equal("XONIT Super", await settings.GetValueAsync("store.name"));
        Assert.Single(await settings.GetAllAsync());

        var audit = new AuditLogRepository(_factory);
        await audit.AddAsync(new AuditLog
        {
            Action = "test.action",
            EntityType = "Setting",
            EntityId = "store.name",
            Details = "Updated store name",
            CreatedAtUtc = DateTime.UtcNow
        });

        var recent = await audit.GetRecentAsync(10);
        Assert.Single(recent);
        Assert.Equal("test.action", recent[0].Action);
    }

    [Fact]
    public void PosLoggerFactory_WritesRollingLogFile()
    {
        var logDir = Path.Combine(_tempDir, "logs");
        using (var logger = PosLoggerFactory.CreateFileLogger(logDir) as IDisposable)
        {
            var serilog = (Serilog.ILogger)logger!;
            serilog.Information("Test startup log entry");
        }

        var files = Directory.GetFiles(logDir, "retailpos-*.log");
        Assert.Single(files);
        Assert.Contains("Test startup log entry", File.ReadAllText(files[0]));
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
