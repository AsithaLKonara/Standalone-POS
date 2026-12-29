using RetailPOS.Application.Authorization;
using RetailPOS.Application.Services;
using RetailPOS.Core.DTOs;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Interfaces;
using RetailPOS.Infrastructure.Backup;
using RetailPOS.Infrastructure.Compliance;
using RetailPOS.Infrastructure.Database;
using RetailPOS.Infrastructure.External;
using RetailPOS.Infrastructure.Hardware;
using RetailPOS.Infrastructure.Logging;
using RetailPOS.Infrastructure.Repositories;
using RetailPOS.Infrastructure.Security;
using RetailPOS.Infrastructure.Updates;
using Serilog;

namespace RetailPOS.Desktop;

public sealed record LicenseStatusResult(bool IsActivated, bool IsVerified, string Summary, LicensePayload? Payload);

/// <summary>
/// Lightweight composition root (no heavy DI framework overhead for fast startup on 4 GB RAM PCs).
/// </summary>
public sealed class AppServices : IDisposable
{
    public const int DefaultDailyBackupRetention = 30;

    private readonly SemaphoreSlim _dailyBackupLock = new(1, 1);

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
    public BarcodeLookupOrchestrator BarcodeOrchestrator { get; private set; }
    public IExternalBarcodeLookupService BarcodeLookup { get; private set; }
    public ProductImageCache ImageCache { get; }
    public OfflineFiscalSubmissionQueue FiscalQueue { get; }
    public UpdateClientService Updates { get; }
    public RetailPOS.Infrastructure.Backup.GoogleDriveBackupService GoogleDrive { get; }
    public ISecretProtector SecretProtector { get; }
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
        FinanceService = new FinanceService(Finance, PermissionService);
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
        FiscalQueue = new OfflineFiscalSubmissionQueue(Path.Combine(Paths.RootDirectory, "FiscalQueue"));
        Updates = new UpdateClientService(ConnectionFactory);
        GoogleDrive = new RetailPOS.Infrastructure.Backup.GoogleDriveBackupService();
        SecretProtector = new DpapiSecretProtector();
        PasswordHasher = new Pbkdf2PasswordHasher();
        Auth = new AuthService(Users, PasswordHasher, AuditLogs, roles: RolePermissions);
        EmployeeService = new EmployeeService(Users, RolePermissions, PasswordHasher, AuditLogs, PermissionService);
        ProductService = new ProductService(Products, Categories, Units);
        InventoryService = new InventoryService(Inventory, Products);
        SalesReturnService = new SalesReturnService(Sales, Inventory);
        CheckoutService = new CheckoutService(Sales);
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await EnsureDatabaseReadyAsync(cancellationToken).ConfigureAwait(false);
        await InitializePostLicenseAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task EnsureDatabaseReadyAsync(CancellationToken ct = default)
    {
        var runner = new DatabaseMigrationRunner(ConnectionFactory);
        var applied = await runner.MigrateAsync(ct).ConfigureAwait(false);
        Logger.Information("Database initialized at {DbPath}. Applied {Count} migration(s).", Paths.DatabasePath, applied);
    }

    public async Task InitializePostLicenseAsync(CancellationToken ct = default)
    {
        await RefreshCheckoutServiceAsync(ct).ConfigureAwait(false);
        await RefreshBarcodeOrchestratorAsync(ct).ConfigureAwait(false);
        await EnsureDailyBackupAsync(ct).ConfigureAwait(false);
        await RunStartupIntegrityCheckAsync(ct).ConfigureAwait(false);
        await IngestLastUpdateResultAsync(ct).ConfigureAwait(false);
    }

    private async Task IngestLastUpdateResultAsync(CancellationToken cancellationToken)
    {
        try
        {
            var resultPath = Path.Combine(Paths.UpdatesDirectory, "last_update_result.json");
            if (!File.Exists(resultPath))
                return;

            var json = await File.ReadAllTextAsync(resultPath, cancellationToken).ConfigureAwait(false);
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            var root = doc.RootElement;
            var toVer = root.TryGetProperty("ToVersion", out var tv) ? tv.GetString() ?? "unknown" : "unknown";
            var status = root.TryGetProperty("Status", out var st) ? st.GetString() ?? "unknown" : "unknown";
            var msg = root.TryGetProperty("Message", out var m) ? m.GetString() : null;
            var currentVer = typeof(AppServices).Assembly.GetName().Version?.ToString(3) ?? "5.1.0";

            string? fromVer = null;
            if (root.ValueKind == System.Text.Json.JsonValueKind.Object)
            {
                foreach (var prop in root.EnumerateObject())
                {
                    if (string.Equals(prop.Name, "FromVersion", StringComparison.OrdinalIgnoreCase))
                    {
                        var val = prop.Value.ValueKind == System.Text.Json.JsonValueKind.String ? prop.Value.GetString() : null;
                        if (!string.IsNullOrWhiteSpace(val))
                            fromVer = val.Trim();
                        break;
                    }
                }
            }

            var pendingFromVerPath = Path.Combine(Paths.UpdatesDirectory, "pending_update_from_version.txt");
            if (File.Exists(pendingFromVerPath))
            {
                try
                {
                    if (string.IsNullOrWhiteSpace(fromVer))
                    {
                        var pendingText = (await File.ReadAllTextAsync(pendingFromVerPath, cancellationToken).ConfigureAwait(false)).Trim();
                        if (!string.IsNullOrWhiteSpace(pendingText))
                            fromVer = pendingText;
                    }
                }
                finally
                {
                    try { File.Delete(pendingFromVerPath); } catch { }
                }
            }

            fromVer ??= currentVer;

            await Updates.RecordUpdateHistoryAsync(new RetailPOS.Core.Entities.UpdateHistoryRecord
            {
                FromVersion = fromVer,
                ToVersion = toVer,
                Status = status,
                Message = msg,
                ExecutedAtUtc = DateTime.UtcNow
            }, cancellationToken).ConfigureAwait(false);

            File.Delete(resultPath);
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Could not ingest last_update_result.json.");
        }
    }

    public async Task RunStartupIntegrityCheckAsync(CancellationToken cancellationToken = default)
    {
        var manifestPath = Path.Combine(AppContext.BaseDirectory, "integrity.manifest.json");
        if (!File.Exists(manifestPath))
        {
            Logger.Warning("Startup binary integrity manifest not found at {ManifestPath}.", manifestPath);
            await AuditLogs.AddAsync(new AuditLog
            {
                Action = "security.integrity_manifest_missing",
                EntityType = "Application",
                EntityId = "XONIT.RetailPOS",
                Details = $"Binary integrity manifest missing at {manifestPath}.",
                CreatedAtUtc = DateTime.UtcNow
            }, cancellationToken).ConfigureAwait(false);

            var requireManifest = await Settings.GetValueAsync("integrity.require_manifest", cancellationToken).ConfigureAwait(false);
            if (string.Equals(requireManifest, "true", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Required binary integrity manifest (integrity.manifest.json) is missing.");

            return;
        }

        var result = UpdatePublicKey.IsConfigured
            ? BinaryIntegrityChecker.VerifySignedManifest(AppContext.BaseDirectory, manifestPath, UpdatePublicKey.Pem)
            : BinaryIntegrityChecker.VerifyManifest(AppContext.BaseDirectory, manifestPath);

        if (!result.IsValid)
        {
            // Gracefully handle legacy unsigned JSON-array manifests left over from pre-v5.4.0 installs
            // unless integrity.require_manifest is explicitly set to "true".
            if (UpdatePublicKey.IsConfigured &&
                result.MismatchedFiles.Count == 1 &&
                string.Equals(result.MismatchedFiles[0], "integrity.manifest.json", StringComparison.OrdinalIgnoreCase) &&
                result.MissingFiles.Count == 0)
            {
                var requireManifest = await Settings.GetValueAsync("integrity.require_manifest", cancellationToken).ConfigureAwait(false);
                if (!string.Equals(requireManifest, "true", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        var raw = await File.ReadAllTextAsync(manifestPath, cancellationToken).ConfigureAwait(false);
                        if (raw.TrimStart().StartsWith('['))
                        {
                            Logger.Warning("Legacy unsigned integrity.manifest.json detected; skipping strict block until next signed release overwrites it.");
                            return;
                        }
                    }
                    catch { /* fall through to normal integrity failure */ }
                }
            }

            var detail = $"Binary integrity verification failed: mismatched=[{string.Join(", ", result.MismatchedFiles)}], missing=[{string.Join(", ", result.MissingFiles)}]";
            Logger.Error(detail);
            await AuditLogs.AddAsync(new AuditLog
            {
                Action = "security.integrity_mismatch",
                EntityType = "Application",
                EntityId = "XONIT.RetailPOS",
                Details = detail,
                CreatedAtUtc = DateTime.UtcNow
            }, cancellationToken).ConfigureAwait(false);
            throw new InvalidOperationException(detail);
        }
    }

    public async Task RefreshBarcodeOrchestratorAsync(CancellationToken cancellationToken = default)
    {
        var gs1Url = await Settings.GetValueAsync("barcode.gs1_endpoint", cancellationToken).ConfigureAwait(false);
        var gs1Key = await Settings.GetValueAsync("barcode.gs1_api_key", cancellationToken).ConfigureAwait(false);
        var upcEnabledStr = await Settings.GetValueAsync("barcode.upcitemdb_enabled", cancellationToken).ConfigureAwait(false);
        var upcKey = await Settings.GetValueAsync("barcode.upcitemdb_api_key", cancellationToken).ConfigureAwait(false);
        var isbnEnabledStr = await Settings.GetValueAsync("barcode.openlibrary_enabled", cancellationToken).ConfigureAwait(false);

        var upcEnabled = !string.Equals(upcEnabledStr, "false", StringComparison.OrdinalIgnoreCase);
        var isbnEnabled = !string.Equals(isbnEnabledStr, "false", StringComparison.OrdinalIgnoreCase);

        BarcodeOrchestrator = BarcodeLookupOrchestrator.CreateDefault(
            BarcodeIntelligence,
            new BarcodeProviderSettings(
                Gs1Endpoint: gs1Url,
                Gs1ApiKey: gs1Key,
                UpcItemDbEnabled: upcEnabled,
                UpcItemDbUserKey: upcKey,
                OpenLibraryEnabled: isbnEnabled));
        BarcodeLookup = BarcodeOrchestrator;
    }

    public async Task<StoreProfile> GetStoreProfileAsync(CancellationToken cancellationToken = default)
    {
        var name = await Settings.GetValueAsync("store.name", cancellationToken).ConfigureAwait(false);
        var tagline = await Settings.GetValueAsync("store.tagline", cancellationToken).ConfigureAwait(false);
        var address = await Settings.GetValueAsync("store.address", cancellationToken).ConfigureAwait(false);
        var phone = await Settings.GetValueAsync("store.phone", cancellationToken).ConfigureAwait(false);
        var email = await Settings.GetValueAsync("store.email", cancellationToken).ConfigureAwait(false);
        var website = await Settings.GetValueAsync("store.website", cancellationToken).ConfigureAwait(false);
        var brn = await Settings.GetValueAsync("store.brn", cancellationToken).ConfigureAwait(false);
        var tin = await Settings.GetValueAsync("store.tin", cancellationToken).ConfigureAwait(false);
        var logoPath = await Settings.GetValueAsync("store.logo_path", cancellationToken).ConfigureAwait(false);
        var widthStr = await Settings.GetValueAsync("printer.width", cancellationToken).ConfigureAwait(false);
        var footer = await Settings.GetValueAsync("store.footer_message", cancellationToken).ConfigureAwait(false);
        var policy = await Settings.GetValueAsync("store.return_policy", cancellationToken).ConfigureAwait(false);

        return new StoreProfile(
            StoreName: string.IsNullOrWhiteSpace(name) ? "XONIT Retail Store" : name.Trim(),
            Tagline: string.IsNullOrWhiteSpace(tagline) ? null : tagline.Trim(),
            Address: string.IsNullOrWhiteSpace(address) ? null : address.Trim(),
            Phone: string.IsNullOrWhiteSpace(phone) ? null : phone.Trim(),
            Email: string.IsNullOrWhiteSpace(email) ? null : email.Trim(),
            Website: string.IsNullOrWhiteSpace(website) ? null : website.Trim(),
            RegistrationNo: string.IsNullOrWhiteSpace(brn) ? null : brn.Trim(),
            Tin: string.IsNullOrWhiteSpace(tin) ? null : tin.Trim(),
            LogoPath: !string.IsNullOrWhiteSpace(logoPath) && File.Exists(logoPath) ? logoPath : null,
            PaperWidth: widthStr == "58mm" ? Core.Enums.PaperWidth.Mm58 : Core.Enums.PaperWidth.Mm80,
            FooterMessage: string.IsNullOrWhiteSpace(footer) ? "Thank you for shopping with us!" : footer.Trim(),
            ReturnPolicy: string.IsNullOrWhiteSpace(policy) ? null : policy.Trim());
    }

    public async Task<Receipt> BuildSampleReceiptAsync(string cashierName, CancellationToken cancellationToken = default)
    {
        var profile = await GetStoreProfileAsync(cancellationToken).ConfigureAwait(false);
        return new Receipt
        {
            StoreName = profile.StoreName,
            StoreTagline = profile.Tagline,
            StoreAddress = profile.Address,
            StorePhone = profile.Phone,
            StoreEmail = profile.Email,
            StoreWebsite = profile.Website,
            StoreRegistrationNo = profile.RegistrationNo,
            StoreTin = profile.Tin,
            LogoPath = profile.LogoPath,
            IsTaxInvoice = !string.IsNullOrWhiteSpace(profile.Tin),
            PaperWidth = profile.PaperWidth,
            ReceiptNumber = $"{ActiveTerminalId}-{DateTime.Now:yyyyMMdd}-00042",
            TerminalId = ActiveTerminalId,
            CashierName = cashierName,
            CustomerName = "Sample Customer",
            CustomerPhone = "077-1234567",
            SaleTimeLocal = DateTime.Now,
            Lines = new List<ReceiptLineItem>
            {
                new("Ceylon Gold Tea 400g", 2000, "PKT", 89000, 10000, 168000, "TEA-01"),
                new("Fresh Full Cream Milk 1L", 1000, "BOX", 52000, 0, 52000, "MLK-01"),
                new("USB-C Data Cable 1m", 1000, "PCS", 45000, 0, 45000, "BAR-72402300")
            },
            SubtotalMinor = 275000,
            TotalDiscountMinor = 10000,
            TotalMinor = 265000,
            PaidMinor = 300000,
            ChangeMinor = 35000,
            Payments = new List<ReceiptPaymentLine> { new(Core.Enums.PaymentMethod.Cash, 300000, null) },
            FooterMessage = profile.FooterMessage,
            ReturnPolicy = profile.ReturnPolicy
        };
    }

    public async Task RefreshCheckoutServiceAsync(CancellationToken cancellationToken = default)
    {
        var profile = await GetStoreProfileAsync(cancellationToken).ConfigureAwait(false);
        var storeId = await Settings.GetValueAsync("store.id", cancellationToken).ConfigureAwait(false);
        var terminalId = await Settings.GetValueAsync("terminal.id", cancellationToken).ConfigureAwait(false);
        ActiveTerminalId = string.IsNullOrWhiteSpace(terminalId) ? "TERM-01" : terminalId.Trim();
        var printer = await CreateReceiptPrinterAsync(cancellationToken).ConfigureAwait(false);

        CheckoutService = new CheckoutService(
            Sales,
            printer,
            string.IsNullOrWhiteSpace(storeId) ? "STORE-01" : storeId.Trim(),
            ActiveTerminalId,
            profile.StoreName,
            profile);
    }

    public async Task<IWeighingScale> CreateWeighingScaleAsync(CancellationToken cancellationToken = default)
    {
        var port = await Settings.GetValueAsync("scale.port", cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(port))
            return new NullWeighingScale();
        var protocol = await Settings.GetValueAsync("scale.protocol", cancellationToken).ConfigureAwait(false) ?? "AUTO";
        return new SerialWeighingScale(new SerialDeviceOptions { PortName = port.Trim(), Protocol = protocol });
    }

    public async Task<ICustomerDisplay?> CreatePoleDisplayAsync(CancellationToken cancellationToken = default)
    {
        var port = await Settings.GetValueAsync("display.port", cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(port))
            return null;
        return new SerialPoleDisplay(new SerialDeviceOptions { PortName = port.Trim() });
    }

    public async Task<PrinterPrintSettings> LoadPrinterPrintSettingsAsync(CancellationToken cancellationToken = default)
    {
        var widthStr = await Settings.GetValueAsync("printer.width", cancellationToken).ConfigureAwait(false) ?? "80mm";
        var preset = await Settings.GetValueAsync("printer.paper_preset", cancellationToken).ConfigureAwait(false) ?? widthStr;
        var defWidth = preset.Contains("58") ? 58m : (preset == PrinterPrintSettings.PresetA4 ? 210m : (preset == PrinterPrintSettings.PresetLetter ? 215.9m : 80m));
        var defAuto = preset is PrinterPrintSettings.Preset80mm or PrinterPrintSettings.Preset58mm;

        static decimal ParseDec(string? raw, decimal fallback) =>
            decimal.TryParse(raw, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : fallback;
        static int ParseInt(string? raw, int fallback) =>
            int.TryParse(raw, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : fallback;
        static bool ParseBool(string? raw, bool fallback) =>
            bool.TryParse(raw, out var v) ? v : fallback;

        return new PrinterPrintSettings
        {
            PaperPreset = preset,
            PaperWidthMm = ParseDec(await Settings.GetValueAsync("printer.paper_width_mm", cancellationToken).ConfigureAwait(false), defWidth),
            PaperHeightMm = ParseDec(await Settings.GetValueAsync("printer.paper_height_mm", cancellationToken).ConfigureAwait(false), defAuto ? 0m : 297m),
            AutoHeight = ParseBool(await Settings.GetValueAsync("printer.auto_height", cancellationToken).ConfigureAwait(false), defAuto),
            MarginTopMm = ParseDec(await Settings.GetValueAsync("printer.margin_top_mm", cancellationToken).ConfigureAwait(false), 2m),
            MarginBottomMm = ParseDec(await Settings.GetValueAsync("printer.margin_bottom_mm", cancellationToken).ConfigureAwait(false), 2m),
            MarginLeftMm = ParseDec(await Settings.GetValueAsync("printer.margin_left_mm", cancellationToken).ConfigureAwait(false), 1.5m),
            MarginRightMm = ParseDec(await Settings.GetValueAsync("printer.margin_right_mm", cancellationToken).ConfigureAwait(false), 1.5m),
            PrintableWidthMm = ParseDec(await Settings.GetValueAsync("printer.printable_width_mm", cancellationToken).ConfigureAwait(false), 0m),
            OffsetXMm = ParseDec(await Settings.GetValueAsync("printer.offset_x_mm", cancellationToken).ConfigureAwait(false), 0m),
            BottomFeedMm = ParseDec(await Settings.GetValueAsync("printer.bottom_feed_mm", cancellationToken).ConfigureAwait(false), 6m),
            FontScale = ParseDec(await Settings.GetValueAsync("printer.font_scale", cancellationToken).ConfigureAwait(false), 1.0m),
            LineSpacing = ParseDec(await Settings.GetValueAsync("printer.line_spacing", cancellationToken).ConfigureAwait(false), 1.0m),
            Copies = ParseInt(await Settings.GetValueAsync("printer.copies", cancellationToken).ConfigureAwait(false), 1),
            Landscape = ParseBool(await Settings.GetValueAsync("printer.landscape", cancellationToken).ConfigureAwait(false), false)
        };
    }

    public async Task SavePrinterPrintSettingsAsync(PrinterPrintSettings s, CancellationToken cancellationToken = default)
    {
        var ic = System.Globalization.CultureInfo.InvariantCulture;
        await Settings.SetValueAsync("printer.paper_preset", s.PaperPreset, cancellationToken).ConfigureAwait(false);
        await Settings.SetValueAsync("printer.width", s.PaperWidthMm <= 62m ? "58mm" : "80mm", cancellationToken).ConfigureAwait(false);
        await Settings.SetValueAsync("printer.paper_width_mm", s.PaperWidthMm.ToString("0.##", ic), cancellationToken).ConfigureAwait(false);
        await Settings.SetValueAsync("printer.paper_height_mm", s.PaperHeightMm.ToString("0.##", ic), cancellationToken).ConfigureAwait(false);
        await Settings.SetValueAsync("printer.auto_height", s.AutoHeight ? "true" : "false", cancellationToken).ConfigureAwait(false);
        await Settings.SetValueAsync("printer.margin_top_mm", s.MarginTopMm.ToString("0.##", ic), cancellationToken).ConfigureAwait(false);
        await Settings.SetValueAsync("printer.margin_bottom_mm", s.MarginBottomMm.ToString("0.##", ic), cancellationToken).ConfigureAwait(false);
        await Settings.SetValueAsync("printer.margin_left_mm", s.MarginLeftMm.ToString("0.##", ic), cancellationToken).ConfigureAwait(false);
        await Settings.SetValueAsync("printer.margin_right_mm", s.MarginRightMm.ToString("0.##", ic), cancellationToken).ConfigureAwait(false);
        await Settings.SetValueAsync("printer.printable_width_mm", s.PrintableWidthMm.ToString("0.##", ic), cancellationToken).ConfigureAwait(false);
        await Settings.SetValueAsync("printer.offset_x_mm", s.OffsetXMm.ToString("0.##", ic), cancellationToken).ConfigureAwait(false);
        await Settings.SetValueAsync("printer.bottom_feed_mm", s.BottomFeedMm.ToString("0.##", ic), cancellationToken).ConfigureAwait(false);
        await Settings.SetValueAsync("printer.font_scale", s.FontScale.ToString("0.##", ic), cancellationToken).ConfigureAwait(false);
        await Settings.SetValueAsync("printer.line_spacing", s.LineSpacing.ToString("0.##", ic), cancellationToken).ConfigureAwait(false);
        await Settings.SetValueAsync("printer.copies", s.Copies.ToString(ic), cancellationToken).ConfigureAwait(false);
        await Settings.SetValueAsync("printer.landscape", s.Landscape ? "true" : "false", cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReceiptPrinter?> CreateReceiptPrinterAsync(CancellationToken cancellationToken = default)
    {
        var target = await Settings.GetValueAsync("printer.target", cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(target)) return null;

        var trimmed = target.Trim();
        if (trimmed.StartsWith("win:", StringComparison.OrdinalIgnoreCase))
        {
            var customLogo = await Settings.GetValueAsync("store.logo_path", cancellationToken).ConfigureAwait(false);
            var fallbackLogo = Path.Combine(AppContext.BaseDirectory, "Assets", "xonit_logo.png");
            var logoPath = !string.IsNullOrWhiteSpace(customLogo) && File.Exists(customLogo)
                ? customLogo
                : (File.Exists(fallbackLogo) ? fallbackLogo : null);
            var printSettings = await LoadPrinterPrintSettingsAsync(cancellationToken).ConfigureAwait(false);
            return new RetailPOS.Desktop.Hardware.WindowsUnicodeReceiptPrinter(trimmed[4..].Trim(), logoPath, printSettings);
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
        if (string.IsNullOrWhiteSpace(pubKeyPem))
            return new LicenseStatusResult(false, false, "License rejected: embedded verification public key is not configured.", null);

        var installId = await GetOrCreateInstallationIdAsync(cancellationToken).ConfigureAwait(false);
        var verify = new LicenseVerifier(pubKeyPem).Verify(licenseJson, installId);
        if (!verify.IsValid || verify.Payload is null)
            return new LicenseStatusResult(false, false, $"License rejected: {verify.Error}", null);

        await Settings.SetValueAsync("license.signed_json", licenseJson, cancellationToken).ConfigureAwait(false);
        return new LicenseStatusResult(true, true, $"Activated for {verify.Payload.CustomerName} ({verify.Payload.Edition})", verify.Payload);
    }

    private Task<string?> LoadPublicKeyPemAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<string?>(LicensePublicKey.IsConfigured ? LicensePublicKey.Pem : null);
    }

    public async Task<bool> IsAutoDailyBackupEnabledAsync(CancellationToken cancellationToken = default)
    {
        var val = await Settings.GetValueAsync("backup.auto_daily_enabled", cancellationToken).ConfigureAwait(false);
        return !string.Equals(val, "false", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<BackupRecord?> EnsureDailyBackupAsync(CancellationToken cancellationToken = default, bool force = false)
    {
        var lockAcquired = false;
        try
        {
            await _dailyBackupLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            lockAcquired = true;

            if (!force && !await IsAutoDailyBackupEnabledAsync(cancellationToken).ConfigureAwait(false))
                return null;

            if (!force && Backups.HasBackupForDate(Paths.DailyBackupsDirectory, "daily", DateTime.UtcNow))
                return null;

            var record = await Backups.CreateBackupAsync(Paths.DailyBackupsDirectory, "daily", cancellationToken).ConfigureAwait(false);
            var pruned = Backups.PruneOldBackups(Paths.DailyBackupsDirectory, "daily", DefaultDailyBackupRetention);

            // Also mirror to custom backup folder if configured (e.g. external USB / secondary drive)
            var customDir = await Settings.GetValueAsync("backup.directory", cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(customDir)
                && !string.Equals(Path.GetFullPath(customDir.Trim()), Path.GetFullPath(Paths.DailyBackupsDirectory), StringComparison.OrdinalIgnoreCase)
                && !string.Equals(Path.GetFullPath(customDir.Trim()), Path.GetFullPath(Paths.ManualBackupsDirectory), StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    Directory.CreateDirectory(customDir.Trim());
                    File.Copy(record.FilePath, Path.Combine(customDir.Trim(), Path.GetFileName(record.FilePath)), overwrite: true);
                }
                catch (Exception copyEx)
                {
                    Logger.Warning(copyEx, "Failed to mirror daily backup to custom folder {Dir}.", customDir);
                }
            }

            Logger.Information("Daily auto-backup completed ({Integrity}): {Path}. Pruned {Pruned} old backup(s).",
                record.IntegrityStatus, record.FilePath, pruned);
            return record;
        }
        catch (Exception ex)
        {
            // Never block POS startup on a failed auto-backup.
            Logger.Warning(ex, "Daily auto-backup failed.");
            return null;
        }
        finally
        {
            if (lockAcquired)
                _dailyBackupLock.Release();
        }
    }

    public async Task<bool> IsBlindCashCountEnabledAsync(CancellationToken cancellationToken = default)
    {
        var raw = await Settings.GetValueAsync("shift.blind_count", cancellationToken).ConfigureAwait(false);
        return !string.Equals(raw, "false", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<bool> IsOpenShiftRequiredForSaleAsync(CancellationToken cancellationToken = default)
    {
        var raw = await Settings.GetValueAsync("shift.require_open_for_sale", cancellationToken).ConfigureAwait(false);
        return !string.Equals(raw, "false", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<decimal> GetCardSurchargePercentAsync(CancellationToken cancellationToken = default)
    {
        var raw = await Settings.GetValueAsync("payment.card_surcharge_percent", cancellationToken).ConfigureAwait(false);
        return decimal.TryParse(raw, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var pct)
            ? Math.Clamp(pct, 0m, 20m)
            : 0m;
    }

    public async Task SetCardSurchargePercentAsync(decimal percent, CancellationToken cancellationToken = default)
    {
        var clamped = Math.Clamp(percent, 0m, 20m);
        await Settings.SetValueAsync("payment.card_surcharge_percent", clamped.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture), cancellationToken).ConfigureAwait(false);
    }

    public async Task<BarcodeLabelSettings> LoadBarcodeLabelSettingsAsync(CancellationToken cancellationToken = default)
    {
        static decimal ParseDec(string? raw, decimal fallback) =>
            decimal.TryParse(raw, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : fallback;
        static int ParseInt(string? raw, int fallback) =>
            int.TryParse(raw, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : fallback;
        static bool ParseBool(string? raw, bool fallback) =>
            bool.TryParse(raw, out var v) ? v : fallback;

        return new BarcodeLabelSettings
        {
            PrinterTarget = await Settings.GetValueAsync("label.printer_target", cancellationToken).ConfigureAwait(false) ?? string.Empty,
            SizePreset = await Settings.GetValueAsync("label.size_preset", cancellationToken).ConfigureAwait(false) ?? BarcodeLabelSettings.Preset50x25,
            WidthMm = ParseDec(await Settings.GetValueAsync("label.width_mm", cancellationToken).ConfigureAwait(false), 50m),
            HeightMm = ParseDec(await Settings.GetValueAsync("label.height_mm", cancellationToken).ConfigureAwait(false), 25m),
            GapMm = ParseDec(await Settings.GetValueAsync("label.gap_mm", cancellationToken).ConfigureAwait(false), 2m),
            ShowStoreName = ParseBool(await Settings.GetValueAsync("label.show_store_name", cancellationToken).ConfigureAwait(false), false),
            ShowPrice = ParseBool(await Settings.GetValueAsync("label.show_price", cancellationToken).ConfigureAwait(false), true),
            ShowSku = ParseBool(await Settings.GetValueAsync("label.show_sku", cancellationToken).ConfigureAwait(false), true),
            ShowBarcodeText = ParseBool(await Settings.GetValueAsync("label.show_barcode_text", cancellationToken).ConfigureAwait(false), true),
            ShowCutGuides = ParseBool(await Settings.GetValueAsync("label.show_cut_guides", cancellationToken).ConfigureAwait(false), false),
            SheetColumns = Math.Clamp(ParseInt(await Settings.GetValueAsync("label.sheet_columns", cancellationToken).ConfigureAwait(false), 3), 1, 6),
            SheetRows = Math.Clamp(ParseInt(await Settings.GetValueAsync("label.sheet_rows", cancellationToken).ConfigureAwait(false), 8), 1, 16)
        };
    }

    public async Task SaveBarcodeLabelSettingsAsync(BarcodeLabelSettings s, CancellationToken cancellationToken = default)
    {
        var ic = System.Globalization.CultureInfo.InvariantCulture;
        await Settings.SetValueAsync("label.printer_target", s.PrinterTarget.Trim(), cancellationToken).ConfigureAwait(false);
        await Settings.SetValueAsync("label.size_preset", s.SizePreset, cancellationToken).ConfigureAwait(false);
        await Settings.SetValueAsync("label.width_mm", s.WidthMm.ToString("0.##", ic), cancellationToken).ConfigureAwait(false);
        await Settings.SetValueAsync("label.height_mm", s.HeightMm.ToString("0.##", ic), cancellationToken).ConfigureAwait(false);
        await Settings.SetValueAsync("label.gap_mm", s.GapMm.ToString("0.##", ic), cancellationToken).ConfigureAwait(false);
        await Settings.SetValueAsync("label.show_store_name", s.ShowStoreName ? "true" : "false", cancellationToken).ConfigureAwait(false);
        await Settings.SetValueAsync("label.show_price", s.ShowPrice ? "true" : "false", cancellationToken).ConfigureAwait(false);
        await Settings.SetValueAsync("label.show_sku", s.ShowSku ? "true" : "false", cancellationToken).ConfigureAwait(false);
        await Settings.SetValueAsync("label.show_barcode_text", s.ShowBarcodeText ? "true" : "false", cancellationToken).ConfigureAwait(false);
        await Settings.SetValueAsync("label.show_cut_guides", s.ShowCutGuides ? "true" : "false", cancellationToken).ConfigureAwait(false);
        await Settings.SetValueAsync("label.sheet_columns", s.SheetColumns.ToString(ic), cancellationToken).ConfigureAwait(false);
        await Settings.SetValueAsync("label.sheet_rows", s.SheetRows.ToString(ic), cancellationToken).ConfigureAwait(false);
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
        Updates.Dispose();
        GoogleDrive.Dispose();
        _dailyBackupLock.Dispose();
        if (Logger is IDisposable d) d.Dispose();
    }
}
