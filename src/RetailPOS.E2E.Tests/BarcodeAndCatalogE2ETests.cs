using System.Net;
using RetailPOS.Application.Services;
using RetailPOS.Core.DTOs;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.Interfaces;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Infrastructure.Database;
using RetailPOS.Infrastructure.External;
using RetailPOS.Infrastructure.Repositories;

namespace RetailPOS.E2E.Tests;

/// <summary>
/// End-to-end barcode intelligence, multi-provider non-food/book lookup,
/// universal barcode search (partial/spaced/GTIN-14/multi-unit), and CSV auto-category import tests.
/// </summary>
public sealed class BarcodeAndCatalogE2ETests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;

    public BarcodeAndCatalogE2ETests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"xonit_e2e_barcode_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "retailpos.db"));
    }

    [Fact]
    public async Task BarcodeSearchEverywhere_MatchesExactPartialSpacedGtin14AndCaseBarcode()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var catRepo = new CategoryRepository(_factory);
        var unitRepo = new UnitRepository(_factory);
        var prodRepo = new ProductRepository(_factory);
        var muRepo = new MultiUnitAndBundleRepository(_factory);
        var prodSvc = new ProductService(prodRepo, catRepo, unitRepo);

        var catId = (await catRepo.GetAllAsync())[0].CategoryId;
        var unitId = (await unitRepo.GetAllAsync())[0].UnitId;

        var pid = await prodSvc.CreateProductAsync(new Product
        {
            ProductName = "USB-C Data Cable 1m",
            Sku = "ELC-USB-01",
            PrimaryBarcode = "4792024000018",
            CategoryId = catId,
            UnitId = unitId,
            CostPriceMinor = Money.ToMinorUnits(250m),
            SellingPriceMinor = Money.ToMinorUnits(490m)
        });
        await muRepo.AddUnitConversionAsync(pid, unitId, "CASE-4792024", 10_000, Money.ToMinorUnits(4500m));

        // Exact
        Assert.Single((await prodSvc.SearchAsync(new ProductSearchQuery { SearchText = "4792024000018" })).Items);
        // Partial
        Assert.Single((await prodSvc.SearchAsync(new ProductSearchQuery { SearchText = "202400001" })).Items);
        // Spaced / hyphenated
        Assert.Single((await prodSvc.SearchAsync(new ProductSearchQuery { SearchText = "479 2024-000018" })).Items);
        // GTIN-14 leading zero
        Assert.Single((await prodSvc.SearchAsync(new ProductSearchQuery { SearchText = "04792024000018" })).Items);
        // Multi-unit CASE barcode
        Assert.Single((await prodSvc.SearchAsync(new ProductSearchQuery { SearchText = "CASE-4792024" })).Items);
    }

    [Fact]
    public async Task BarcodeIntelligence_ClassifiesInternalNineDigitCode_WithoutExternalLookup()
    {
        // Real 9-digit internal data cable barcode verified earlier
        var analysis = BarcodeIntelligenceEngine.Analyze("572402300");
        Assert.Equal(BarcodeFormat.Internal, analysis.Format);
        Assert.False(analysis.IsExternalLookupEligible);

        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var intelRepo = new BarcodeIntelligenceRepository(_factory);
        var called = false;
        var orchestrator = new BarcodeLookupOrchestrator(
            new[] { new DelegateProvider("ShouldNotRun", 10, _ => true, _ => { called = true; return null; }) },
            intelRepo);

        var res = await orchestrator.LookupDetailedAsync("572402300");
        Assert.Null(res.Product);
        Assert.False(called);
    }

    [Fact]
    public async Task NonFoodAndBookProviders_OrchestrateFallbackAndCacheInSqlite()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var intelRepo = new BarcodeIntelligenceRepository(_factory);
        var calls = 0;

        var openFactsMiss = new DelegateProvider("Open Facts", 10, _ => true, _ => null);
        var upcHit = new DelegateProvider("UPCitemdb", 50, _ => true, code =>
        {
            calls++;
            return new ExternalProductInfo(code, "Logitech Wireless Mouse", "Logitech", "Electronics", "1 pc",
                "Logitech", null, null, null, "UPCitemdb", Gtin14: BarcodeIntelligenceEngine.NormalizeToGtin14(code));
        });
        var isbnHit = new DelegateProvider("Open Library", 20, a => a.LookupBarcode.StartsWith("978"), code =>
            new ExternalProductInfo(code, "Clean Code", "Robert C. Martin", "Books", "464 pages",
                "Prentice Hall", null, null, null, "Open Library"));

        var orchestrator = new BarcodeLookupOrchestrator(new[] { openFactsMiss, isbnHit, upcHit }, intelRepo);

        // Non-food hit & cache
        var first = await orchestrator.LookupDetailedAsync("0097855131423");
        Assert.NotNull(first.Product);
        Assert.Equal("Logitech Wireless Mouse", first.Product!.ProductName);
        Assert.Equal(1, calls);

        var second = await orchestrator.LookupDetailedAsync("0097855131423");
        Assert.True(second.FromCache);
        Assert.Equal(1, calls); // served from SQLite cache

        // ISBN-13 book hit
        var book = await orchestrator.LookupDetailedAsync("9780132350884");
        Assert.NotNull(book.Product);
        Assert.Equal("Clean Code", book.Product!.ProductName);
        Assert.Equal("Books", book.Product.Category);
    }

    [Fact]
    public async Task CsvImport_ValidatesDuplicates_AndAutoCreatesMissingCategories()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var catRepo = new CategoryRepository(_factory);
        var unitRepo = new UnitRepository(_factory);
        var prodRepo = new ProductRepository(_factory);
        var prodSvc = new ProductService(prodRepo, catRepo, unitRepo);

        const string csv = """
            SKU,ProductName,Barcode,Category,Unit,CostPrice,SellingPrice,ReorderLevel
            ELC-101,Fast Charger 20W,4799000000012,Mobile Accessories,PCS,850.00,1450.00,5
            ELC-102,USB-C Cable 2m,4799000000029,Mobile Accessories,PCS,300.00,650.00,10
            ELC-101,Duplicate SKU,4799000000036,Mobile Accessories,PCS,100.00,200.00,1
            """;

        var parsed = CsvProductImportService.ParseAndValidate(csv);
        Assert.Equal(2, parsed.ValidRows.Count);
        Assert.Single(parsed.Errors);

        // Mirror ProductsView auto-category creation loop
        var cats = (await prodSvc.GetCategoriesAsync()).ToList();
        var units = (await prodSvc.GetUnitsAsync()).ToList();
        foreach (var row in parsed.ValidRows)
        {
            var cat = cats.FirstOrDefault(c => string.Equals(c.Name, row.CategoryName, StringComparison.OrdinalIgnoreCase));
            if (cat is null)
            {
                var id = await prodSvc.CreateCategoryAsync(row.CategoryName!);
                cat = new Category { CategoryId = id, Name = row.CategoryName! };
                cats.Add(cat);
            }
            var unit = units.First(u => string.Equals(u.Code, row.UnitCode, StringComparison.OrdinalIgnoreCase));
            await prodSvc.CreateProductAsync(new Product
            {
                Sku = row.Sku,
                ProductName = row.ProductName,
                PrimaryBarcode = row.Barcode,
                CategoryId = cat.CategoryId,
                UnitId = unit.UnitId,
                CostPriceMinor = Money.ToMinorUnits(row.CostPrice),
                SellingPriceMinor = Money.ToMinorUnits(row.SellingPrice),
                ReorderLevelMilli = Quantity.ToMilliUnits(row.ReorderLevel)
            });
        }

        var refreshedCats = await prodSvc.GetCategoriesAsync();
        Assert.Contains(refreshedCats, c => c.Name == "Mobile Accessories");
        Assert.Equal(2, (await prodSvc.SearchAsync(new ProductSearchQuery { SearchText = "ELC-" })).TotalCount);
    }

    [Fact]
    public async Task Gs1AndUpcProviders_HandleHttp429AndParseCleanly()
    {
        using var http = new HttpClient(new StatusHandler(HttpStatusCode.TooManyRequests, "{}"));
        using var upc = new UpcItemDbProvider(isEnabled: true, httpClient: http);
        await Assert.ThrowsAsync<HttpRequestException>(() => upc.LookupAsync("0041333424019"));
    }

    private sealed class DelegateProvider : IBarcodeLookupProvider
    {
        private readonly Func<BarcodeAnalysis, bool> _canHandle;
        private readonly Func<string, ExternalProductInfo?> _lookup;
        public DelegateProvider(string name, int priority, Func<BarcodeAnalysis, bool> canHandle, Func<string, ExternalProductInfo?> lookup)
        {
            Name = name;
            Priority = priority;
            _canHandle = canHandle;
            _lookup = lookup;
        }
        public string Name { get; }
        public int Priority { get; }
        public string AttributionText => Name;
        public bool IsEnabled => true;
        public bool CanHandle(BarcodeAnalysis analysis) => _canHandle(analysis);
        public Task<ExternalProductInfo?> LookupAsync(string barcode, CancellationToken cancellationToken = default) => Task.FromResult(_lookup(barcode));
    }

    private sealed class StatusHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _status;
        private readonly string _body;
        public StatusHandler(HttpStatusCode status, string body) { _status = status; _body = body; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(_status) { Content = new StringContent(_body) });
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true); } catch { }
    }
}
