using RetailPOS.Core.Entities;
using RetailPOS.Core.Interfaces;
using RetailPOS.Infrastructure.Database;
using RetailPOS.Infrastructure.External;
using RetailPOS.Infrastructure.Repositories;

namespace RetailPOS.Tests.Integration;

public sealed class BarcodeOrchestratorTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;

    public BarcodeOrchestratorTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"xonit_bintel_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "retailpos.db"));
    }

    private sealed class StubProvider : IBarcodeLookupProvider
    {
        private readonly Func<string, int, Task<ExternalProductInfo?>> _handler;
        public string Name { get; }
        public int Priority { get; }
        public string AttributionText { get; }
        public bool IsEnabled => true;
        public int CallCount { get; private set; }

        public StubProvider(string name, int priority, string attribution, Func<string, int, Task<ExternalProductInfo?>> handler)
        {
            Name = name;
            Priority = priority;
            AttributionText = attribution;
            _handler = handler;
        }

        public bool CanHandle(BarcodeAnalysis analysis) => analysis.IsExternalLookupEligible;

        public Task<ExternalProductInfo?> LookupAsync(string barcode, CancellationToken cancellationToken = default)
        {
            CallCount++;
            return _handler(barcode, CallCount);
        }
    }

    [Fact]
    public async Task Orchestrator_MergesProviders_RetriesTransient_AndCachesNegativeLookups()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var repo = new BarcodeIntelligenceRepository(_factory);

        // Provider 1 (higher priority) fails once, then returns partial info (name + brand, NO package size)
        var p1 = new StubProvider("Verified by GS1", 5, "© GS1", (code, attempt) =>
        {
            if (attempt == 1) throw new HttpRequestException("transient 503");
            return Task.FromResult<ExternalProductInfo?>(new ExternalProductInfo(
                code, "Coca-Cola Zero", "Coca-Cola", null, null, "Coca-Cola Co", null, null, null, "Verified by GS1",
                FieldProvenance: new Dictionary<string, string> { ["ProductName"] = "Verified by GS1", ["Brand"] = "Verified by GS1" }));
        });

        // Provider 2 (lower priority) fills missing PackageSize & Ingredients
        var p2 = new StubProvider("Open Food Facts", 10, "ODbL", (code, _) =>
            Task.FromResult<ExternalProductInfo?>(new ExternalProductInfo(
                code, "Coke Zero Alt Name", "OtherBrand", "Beverages", "500ml", null, "Belgium", "Water, sweeteners", null, "Open Food Facts",
                FieldProvenance: new Dictionary<string, string> { ["PackageSize"] = "Open Food Facts", ["Ingredients"] = "Open Food Facts" })));

        var orchestrator = new BarcodeLookupOrchestrator(new[] { p2, p1 }, repo, maxRetries: 1);

        var res = await orchestrator.LookupDetailedAsync("5449000000996");
        Assert.NotNull(res.Product);
        Assert.Equal(2, p1.CallCount); // retried transient failure once
        Assert.Equal(1, p2.CallCount);
        Assert.Equal("Coca-Cola Zero", res.Product!.ProductName); // GS1 wins priority
        Assert.Equal("500ml", res.Product.PackageSize);           // OFF fills gap
        Assert.Equal("Verified by GS1", res.Product.FieldProvenance!["ProductName"]);
        Assert.Equal("Open Food Facts", res.Product.FieldProvenance!["PackageSize"]);
        Assert.Contains("© GS1", res.Attributions);
        Assert.Contains("ODbL", res.Attributions);

        // Second lookup comes from local cache (zero extra provider calls!)
        var cached = await orchestrator.LookupDetailedAsync("5449000000996");
        Assert.True(cached.FromCache);
        Assert.Equal(2, p1.CallCount);

        // Negative caching: unknown barcode is cached as NotFound
        var missProvider = new StubProvider("EmptyDB", 10, "None", (_, _) => Task.FromResult<ExternalProductInfo?>(null));
        var missOrch = new BarcodeLookupOrchestrator(new[] { missProvider }, repo);
        var miss1 = await missOrch.LookupDetailedAsync("012345678905");
        Assert.Null(miss1.Product);
        Assert.Equal(1, missProvider.CallCount);
        var miss2 = await missOrch.LookupDetailedAsync("012345678905");
        Assert.True(miss2.FromCache);
        Assert.Equal(1, missProvider.CallCount);
    }

    [Fact]
    public async Task Repository_NeverOverwritesManuallyLockedMetadata()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var catId = (await new CategoryRepository(_factory).GetAllAsync())[0].CategoryId;
        var unitId = (await new UnitRepository(_factory).GetAllAsync())[0].UnitId;
        var prodId = await new ProductRepository(_factory).CreateAsync(new Product
        {
            ProductName = "Milk",
            Sku = "MILK-1",
            CategoryId = catId,
            UnitId = unitId
        }, Array.Empty<string>());

        var repo = new BarcodeIntelligenceRepository(_factory);
        await repo.SaveExternalMetadataAsync(new ProductExternalMetadataRecord
        {
            ProductId = prodId,
            Provider = "Open Food Facts",
            Brand = "Verified Brand",
            IsManuallyLocked = true
        });

        // Attempt automatic overwrite with IsManuallyLocked = false -> must be ignored!
        await repo.SaveExternalMetadataAsync(new ProductExternalMetadataRecord
        {
            ProductId = prodId,
            Provider = "Open Food Facts",
            Brand = "Overwritten Brand",
            IsManuallyLocked = false
        });

        var records = await repo.GetExternalMetadataForProductAsync(prodId);
        Assert.Single(records);
        Assert.Equal("Verified Brand", records[0].Brand);
        Assert.True(records[0].IsManuallyLocked);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true); } catch { }
    }
}
