using RetailPOS.Application.Services;
using RetailPOS.Core.Interfaces;
using RetailPOS.Infrastructure.Backup;
using RetailPOS.Infrastructure.Database;
using RetailPOS.Infrastructure.Hardware;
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
    public ICategoryRepository Categories { get; }
    public IUnitRepository Units { get; }
    public IProductRepository Products { get; }
    public IInventoryRepository Inventory { get; }
    public IStockMovementRepository StockMovements { get; }
    public ISalesRepository Sales { get; }
    public ReportRepository Reports { get; }
    public SqliteBackupService Backups { get; }
    public IPasswordHasher PasswordHasher { get; }
    public AuthService Auth { get; }
    public ProductService ProductService { get; }
    public InventoryService InventoryService { get; }
    public CheckoutService CheckoutService { get; }

    public AppServices(AppDataPaths paths)
    {
        Paths = paths;
        Paths.EnsureDirectoriesExist();
        Logger = PosLoggerFactory.CreateFileLogger(Paths.LogsDirectory);
        ConnectionFactory = new SqliteConnectionFactory(Paths.DatabasePath);
        Users = new UserRepository(ConnectionFactory);
        Settings = new SettingsRepository(ConnectionFactory);
        AuditLogs = new AuditLogRepository(ConnectionFactory);
        Categories = new CategoryRepository(ConnectionFactory);
        Units = new UnitRepository(ConnectionFactory);
        Products = new ProductRepository(ConnectionFactory);
        Inventory = new InventoryRepository(ConnectionFactory);
        StockMovements = new StockMovementRepository(ConnectionFactory);
        Sales = new SalesRepository(ConnectionFactory);
        Reports = new ReportRepository(ConnectionFactory);
        Backups = new SqliteBackupService(ConnectionFactory);
        PasswordHasher = new Pbkdf2PasswordHasher();
        Auth = new AuthService(Users, PasswordHasher, AuditLogs);
        ProductService = new ProductService(Products, Categories, Units);
        InventoryService = new InventoryService(Inventory);
        CheckoutService = new CheckoutService(Sales);
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        var runner = new DatabaseMigrationRunner(ConnectionFactory);
        var applied = await runner.MigrateAsync(cancellationToken).ConfigureAwait(false);
        Logger.Information("Database initialized at {DbPath}. Applied {Count} migration(s).", Paths.DatabasePath, applied);
    }

    public async Task<IReceiptPrinter?> CreateReceiptPrinterAsync(CancellationToken cancellationToken = default)
    {
        var target = await Settings.GetValueAsync("printer.target", cancellationToken).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(target) ? null : new EscPosReceiptPrinter(target.Trim());
    }

    public async Task<string> GetOrCreateInstallationIdAsync(CancellationToken cancellationToken = default)
    {
        var existing = await Settings.GetValueAsync("license.installation_id", cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(existing)) return existing;
        var generated = $"XONIT-{Guid.NewGuid():N}"[..16].ToUpperInvariant();
        await Settings.SetValueAsync("license.installation_id", generated, cancellationToken).ConfigureAwait(false);
        return generated;
    }

    public void Dispose()
    {
        if (Logger is IDisposable d) d.Dispose();
    }
}
