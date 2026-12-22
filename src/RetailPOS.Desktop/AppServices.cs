using RetailPOS.Application.Services;
using RetailPOS.Core.Interfaces;
using RetailPOS.Infrastructure.Database;
using RetailPOS.Infrastructure.Logging;
using RetailPOS.Infrastructure.Repositories;
using RetailPOS.Infrastructure.Security;
using Serilog;

namespace RetailPOS.Desktop;

/// <summary>
/// Lightweight composition root (no heavy DI framework overhead for fast startup on 4 GB RAM PCs).
/// </summary>
public sealed class AppServices : IDisposable
{
    public AppDataPaths Paths { get; }
    public ISqliteConnectionFactory ConnectionFactory { get; }
    public ILogger Logger { get; }
    public IUserRepository Users { get; }
    public ISettingsRepository Settings { get; }
    public IAuditLogRepository AuditLogs { get; }
    public IPasswordHasher PasswordHasher { get; }
    public AuthService Auth { get; }

    public AppServices(AppDataPaths paths)
    {
        Paths = paths;
        Paths.EnsureDirectoriesExist();
        Logger = PosLoggerFactory.CreateFileLogger(Paths.LogsDirectory);
        ConnectionFactory = new SqliteConnectionFactory(Paths.DatabasePath);
        Users = new UserRepository(ConnectionFactory);
        Settings = new SettingsRepository(ConnectionFactory);
        AuditLogs = new AuditLogRepository(ConnectionFactory);
        PasswordHasher = new Pbkdf2PasswordHasher();
        Auth = new AuthService(Users, PasswordHasher, AuditLogs);
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        var runner = new DatabaseMigrationRunner(ConnectionFactory);
        var applied = await runner.MigrateAsync(cancellationToken).ConfigureAwait(false);
        Logger.Information("Database initialized at {DbPath}. Applied {Count} migration(s).", Paths.DatabasePath, applied);
    }

    public void Dispose()
    {
        if (Logger is IDisposable d) d.Dispose();
    }
}
