using RetailPOS.Application.Authorization;
using RetailPOS.Application.Services;
using RetailPOS.Core.Interfaces;
using RetailPOS.Infrastructure.Backup;
using RetailPOS.Infrastructure.Database;
using RetailPOS.Infrastructure.External;
using RetailPOS.Infrastructure.Hardware;
using RetailPOS.Infrastructure.Logging;
using RetailPOS.Infrastructure.Repositories;
using RetailPOS.Infrastructure.Security;
using Serilog;

namespace RetailPOS.Desktop;

public sealed record LicenseStatusResult(bool IsActivated, bool IsVerified, string Summary, LicensePayload? Payload);

/// <summary>
/// Lightweight composition root (no heavy DI framework overhead for fast startup on 4 GB RAM PCs).
/// </summary>
public sealed class AppServices : IDisposable
{
    public const int DefaultDailyBackupRetention = 30;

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
    public IRolePermissionRepository RolePermissions { get; }
    public PermissionService PermissionService { get; }
    public EmployeeService EmployeeService { get; }
    public ICustomerRepository Customers { get; }
    public CustomerService CustomerService { get; }
    public ICashSessionRepository CashSessions { get; }
    public CashSessionService CashSessionService { get; }
    public IPurchasingRepository Purchasing { get; }
    public PurchasingService PurchasingService { get; }
    public IStockControlRepository StockControl { get; }
    public StockControlService StockControlService { get; }
    public IFinanceRepository Finance { get; }
    public FinanceService FinanceService { get; }
    public BarcodeRuleRepository BarcodeRules { get; }
    public PromotionRepository Promotions { get; }
    public HardwareDeviceRepository HardwareDevices { get; }
    public LossPreventionRepository LossPrevention { get; }
    public ElectronicJournalRepository ElectronicJournal { get; }
    public ZReportRepository ZReports { get; }
    public MultiUnitAndBundleRepository MultiUnitAndBundles { get; }
    public SqliteBackupService Backups { get; }
    public string ActiveTerminalId { get; private set; } = "TERM-01";
    public IPasswordHasher PasswordHasher { get; }
    public IBarcodeIntelligenceRepository BarcodeIntelligence { get; }
    public BarcodeLookupOrchestrator BarcodeOrchestrator { get; }
    public IExternalBarcodeLookupService BarcodeLookup { get; }
    public ProductImageCache ImageCache { get; }
    public AuthService Auth { get; }
    public ProductService ProductService { get; }
    public InventoryService InventoryService { get; }
    public SalesReturnService SalesReturnService { get; }
    public CheckoutService CheckoutService { get; private set; }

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
        RolePermissions = new RolePermissionRepository(ConnectionFactory);
        PermissionService = new PermissionService(RolePermissions);
        Customers = new CustomerRepository(ConnectionFactory);
        CustomerService = new CustomerService(Customers);
        CashSessions = new CashSessionRepository(ConnectionFactory);
        CashSessionService = new CashSessionService(CashSessions);
        Purchasing = new PurchasingRepository(ConnectionFactory);
        PurchasingService = new PurchasingService(Purchasing);
        StockControl = new StockControlRepository(ConnectionFactory);
        StockControlService = new StockControlService(StockControl);
        Finance = new FinanceRepository(ConnectionFactory);
        FinanceService = new FinanceService(Finance);
        BarcodeRules = new BarcodeRuleRepository(ConnectionFactory);
        Promotions = new PromotionRepository(ConnectionFactory);
        HardwareDevices = new HardwareDeviceRepository(ConnectionFactory);
        LossPrevention = new LossPreventionRepository(ConnectionFactory);
        ElectronicJournal = new ElectronicJournalRepository(ConnectionFactory);
        ZReports = new ZReportRepository(ConnectionFactory, ElectronicJournal);
        MultiUnitAndBundles = new MultiUnitAndBundleRepository(ConnectionFactory);
        Backups = new SqliteBackupService(ConnectionFactory);
        BarcodeIntelligence = new BarcodeIntelligenceRepository(ConnectionFactory);
        BarcodeOrchestrator = BarcodeLookupOrchestrator.CreateDefault(BarcodeIntelligence);
        BarcodeLookup = BarcodeOrchestrator;
        ImageCache = new ProductImageCache(Path.Combine(Paths.RootDirectory, "ImageCache"));
        PasswordHasher = new Pbkdf2PasswordHasher();
        Auth = new AuthService(Users, PasswordHasher, AuditLogs);
        EmployeeService = new EmployeeService(Users, RolePermissions, PasswordHasher, AuditLogs);
        ProductService = new ProductService(Products, Categories, Units);
        InventoryService = new InventoryService(Inventory, Products);
        SalesReturnService = new SalesReturnService(Sales, Inventory);
        CheckoutService = new CheckoutService(Sales);
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        var runner = new DatabaseMigrationRunner(ConnectionFactory);
        var applied = await runner.MigrateAsync(cancellationToken).ConfigureAwait(false);
        Logger.Information("Database initialized at {DbPath}. Applied {Count} migration(s).", Paths.DatabasePath, applied);

        await RefreshCheckoutServiceAsync(cancellationToken).ConfigureAwait(false);
        await EnsureDailyBackupAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task RefreshCheckoutServiceAsync(CancellationToken cancellationToken = default)
    {
        var storeName = await Settings.GetValueAsync("store.name", cancellationToken).ConfigureAwait(false);
        var storeId = await Settings.GetValueAsync("store.id", cancellationToken).ConfigureAwait(false);
        var terminalId = await Settings.GetValueAsync("terminal.id", cancellationToken).ConfigureAwait(false);
        ActiveTerminalId = string.IsNullOrWhiteSpace(terminalId) ? "TERM-01" : terminalId.Trim();
        var printer = await CreateReceiptPrinterAsync(cancellationToken).ConfigureAwait(false);

        CheckoutService = new CheckoutService(
            Sales,
            printer,
            string.IsNullOrWhiteSpace(storeId) ? "STORE-01" : storeId.Trim(),
            ActiveTerminalId,
            string.IsNullOrWhiteSpace(storeName) ? "XONIT Retail Store" : storeName.Trim());
    }

    public async Task<IReceiptPrinter?> CreateReceiptPrinterAsync(CancellationToken cancellationToken = default)
    {
        var target = await Settings.GetValueAsync("printer.target", cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(target)) return null;

        var trimmed = target.Trim();
        if (trimmed.StartsWith("win:", StringComparison.OrdinalIgnoreCase))
        {
            var logoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "xonit_logo.png");
            return new RetailPOS.Desktop.Hardware.WindowsUnicodeReceiptPrinter(
                trimmed[4..].Trim(),
                File.Exists(logoPath) ? logoPath : null);
        }

        return new EscPosReceiptPrinter(trimmed);
    }

    public string GetCurrentDeviceCode() => DeviceFingerprint.GetCurrentDeviceCode();

    public async Task<LicenseVerificationResult> ValidateStoredLicenseAsync(CancellationToken cancellationToken = default)
    {
        var stored = await Settings.GetValueAsync("license.signed_json", cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(stored))
            return new LicenseVerificationResult(false, "This terminal is not activated yet.", null);

        var verifier = new LicenseVerifier(LicensePublicKey.Pem);
        return verifier.Verify(stored, GetCurrentDeviceCode());
    }

    public async Task<LicenseVerificationResult> ActivateLicenseAsync(string codeOrJson, CancellationToken cancellationToken = default)
    {
        var verifier = new LicenseVerifier(LicensePublicKey.Pem);
        var result = verifier.Verify(codeOrJson, GetCurrentDeviceCode());
        if (result.IsValid)
        {
            await Settings.SetValueAsync("license.signed_json", codeOrJson.Trim(), cancellationToken).ConfigureAwait(false);
            Logger.Information("Lifetime license activated for {Customer} ({Edition}) on device {Device}.",
                result.Payload?.CustomerName, result.Payload?.Edition, result.Payload?.InstallationId);
        }
        return result;
    }

    public async Task<string> GetOrCreateInstallationIdAsync(CancellationToken cancellationToken = default)
    {
        await Task.CompletedTask;
        return GetCurrentDeviceCode();
    }

    public async Task<LicenseStatusResult> GetLicenseStatusAsync(CancellationToken cancellationToken = default)
    {
        var licenseJson = await Settings.GetValueAsync("license.signed_json", cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(licenseJson))
            return new LicenseStatusResult(false, false, "No license file installed (offline trial/unlicensed).", null);

        var pubKeyPem = await LoadPublicKeyPemAsync(cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(pubKeyPem))
            return new LicenseStatusResult(true, false, "License stored locally (public key not configured for signature verification).", null);

        var installId = await GetOrCreateInstallationIdAsync(cancellationToken).ConfigureAwait(false);
        var result = new LicenseVerifier(pubKeyPem).Verify(licenseJson, installId);
        return result.IsValid && result.Payload is not null
            ? new LicenseStatusResult(true, true, $"Licensed to {result.Payload.CustomerName} ({result.Payload.Edition})", result.Payload)
            : new LicenseStatusResult(false, false, $"Invalid license: {result.Error}", null);
    }

    public async Task<LicenseStatusResult> ValidateAndSaveLicenseAsync(string licenseJson, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(licenseJson))
            return new LicenseStatusResult(false, false, "License file is empty.", null);

        var pubKeyPem = await LoadPublicKeyPemAsync(cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(pubKeyPem))
        {
            var installId = await GetOrCreateInstallationIdAsync(cancellationToken).ConfigureAwait(false);
            var verify = new LicenseVerifier(pubKeyPem).Verify(licenseJson, installId);
            if (!verify.IsValid)
                return new LicenseStatusResult(false, false, $"License rejected: {verify.Error}", null);

            await Settings.SetValueAsync("license.signed_json", licenseJson, cancellationToken).ConfigureAwait(false);
            return new LicenseStatusResult(true, true, $"Activated for {verify.Payload!.CustomerName} ({verify.Payload.Edition})", verify.Payload);
        }

        // Still validate JSON envelope shape when public key is not yet provisioned.
        try
        {
            var parsed = System.Text.Json.JsonSerializer.Deserialize<SignedLicenseFile>(licenseJson);
            if (parsed is null || string.IsNullOrWhiteSpace(parsed.PayloadBase64) || string.IsNullOrWhiteSpace(parsed.SignatureBase64))
                return new LicenseStatusResult(false, false, "License JSON is malformed (missing PayloadBase64 or SignatureBase64).", null);
        }
        catch (Exception ex)
        {
            return new LicenseStatusResult(false, false, $"License JSON could not be parsed: {ex.Message}", null);
        }

        await Settings.SetValueAsync("license.signed_json", licenseJson, cancellationToken).ConfigureAwait(false);
        return new LicenseStatusResult(true, false, "License envelope saved (configure license_public_key.pem to verify RSA signature).", null);
    }

    private async Task<string?> LoadPublicKeyPemAsync(CancellationToken cancellationToken)
    {
        var fromSettings = await Settings.GetValueAsync("license.public_key_pem", cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(fromSettings)) return fromSettings;

        var keyPath = Path.Combine(Paths.ConfigDirectory, "license_public_key.pem");
        if (File.Exists(keyPath))
            return await File.ReadAllTextAsync(keyPath, cancellationToken).ConfigureAwait(false);

        return LicensePublicKey.IsConfigured ? LicensePublicKey.Pem : null;
    }

    private async Task EnsureDailyBackupAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (Backups.HasBackupForDate(Paths.DailyBackupsDirectory, "daily", DateTime.UtcNow))
                return;

            var record = await Backups.CreateBackupAsync(Paths.DailyBackupsDirectory, "daily", cancellationToken).ConfigureAwait(false);
            var pruned = Backups.PruneOldBackups(Paths.DailyBackupsDirectory, "daily", DefaultDailyBackupRetention);
            Logger.Information("Daily auto-backup completed ({Integrity}): {Path}. Pruned {Pruned} old backup(s).",
                record.IntegrityStatus, record.FilePath, pruned);
        }
        catch (Exception ex)
        {
            // Never block POS startup on a failed auto-backup.
            Logger.Warning(ex, "Daily auto-backup failed on startup.");
        }
    }

    public async Task<string?> GetStoreTinAsync(CancellationToken cancellationToken = default) =>
        await Settings.GetValueAsync("store.tin", cancellationToken).ConfigureAwait(false);

    public async Task<string> GetStoreCodeAsync(CancellationToken cancellationToken = default)
    {
        var code = await Settings.GetValueAsync("store.code", cancellationToken).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(code) ? "XONT" : code.Trim().ToUpperInvariant();
    }

    public BackupHealthStatus CheckBackupHealth(double maxHours = 24.0)
    {
        DateTime? latestUtc = null;
        foreach (var dir in new[] { Paths.DailyBackupsDirectory, Paths.ManualBackupsDirectory })
        {
            if (!Directory.Exists(dir)) continue;
            var latestFile = Directory.EnumerateFiles(dir, "*.db*")
                .Select(f => File.GetLastWriteTimeUtc(f))
                .OrderByDescending(t => t)
                .FirstOrDefault();
            if (latestFile != default && (!latestUtc.HasValue || latestFile > latestUtc.Value))
                latestUtc = latestFile;
        }
        return EncryptedBackupService.EvaluateHealth(latestUtc, DateTime.UtcNow, maxHours);
    }

    public void Dispose()
    {
        if (Logger is IDisposable d) d.Dispose();
    }
}
