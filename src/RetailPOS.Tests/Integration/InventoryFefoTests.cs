using RetailPOS.Application.Services;
using RetailPOS.Core.DTOs;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.Exceptions;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Infrastructure.Database;
using RetailPOS.Infrastructure.Repositories;

namespace RetailPOS.Tests.Integration;

public sealed class InventoryFefoTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;

    public InventoryFefoTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"xonit_inv_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "retailpos.db"));
    }

    [Fact]
    public async Task FefoOrdering_AllocatesEarliestExpiryFirst_AndExcludesExpiredAndBlocked()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var catRepo = new CategoryRepository(_factory);
        var unitRepo = new UnitRepository(_factory);
        var prodRepo = new ProductRepository(_factory);
        var invRepo = new InventoryRepository(_factory);
        var invSvc = new InventoryService(invRepo);

        var catId = (await catRepo.GetAllAsync())[0].CategoryId;
        var unitId = (await unitRepo.GetAllAsync()).First(u => u.Code == "PCS").UnitId;
        var productId = await prodRepo.CreateAsync(new Product
        {
            ProductName = "Fresh Milk 1L",
            Sku = "DRY-001",
            CategoryId = catId,
            UnitId = unitId,
            CostPriceMinor = Money.ToMinorUnits(300m),
            SellingPriceMinor = Money.ToMinorUnits(380m)
        }, Array.Empty<string>());

        var today = new DateTime(2026, 1, 1);

        // Expired batch (should NOT be returned)
        await invSvc.ReceiveBatchAsync(new StockBatch
        {
            BatchNumber = "EXP",
            ProductId = productId,
            ReceivedQuantityMilli = Quantity.ToMilliUnits(5),
            UnitCostMinor = Money.ToMinorUnits(250m),
            ExpiryDate = today.AddDays(-1)
        }, null);

        // Blocked batch (should NOT be returned)
        var blockedId = await invSvc.ReceiveBatchAsync(new StockBatch
        {
            BatchNumber = "BLK",
            ProductId = productId,
            ReceivedQuantityMilli = Quantity.ToMilliUnits(5),
            UnitCostMinor = Money.ToMinorUnits(250m),
            ExpiryDate = today.AddDays(5)
        }, null);
        await invSvc.BlockBatchAsync(blockedId);

        // Spec example batches: A=10 (Jan 10), B=25 (Jan 20), C=40 (Feb 15)
        await invSvc.ReceiveBatchAsync(new StockBatch
        {
            BatchNumber = "C",
            ProductId = productId,
            ReceivedQuantityMilli = Quantity.ToMilliUnits(40),
            UnitCostMinor = Money.ToMinorUnits(310m),
            ExpiryDate = new DateTime(2026, 2, 15)
        }, null);
        await invSvc.ReceiveBatchAsync(new StockBatch
        {
            BatchNumber = "A",
            ProductId = productId,
            ReceivedQuantityMilli = Quantity.ToMilliUnits(10),
            UnitCostMinor = Money.ToMinorUnits(280m),
            ExpiryDate = new DateTime(2026, 1, 10)
        }, null);
        await invSvc.ReceiveBatchAsync(new StockBatch
        {
            BatchNumber = "B",
            ProductId = productId,
            ReceivedQuantityMilli = Quantity.ToMilliUnits(25),
            UnitCostMinor = Money.ToMinorUnits(290m),
            ExpiryDate = new DateTime(2026, 1, 20)
        }, null);

        var sellable = await invRepo.GetSellableBatchesFefoAsync(productId, today);
        Assert.Equal(new[] { "A", "B", "C" }, sellable.Select(b => b.BatchNumber).ToArray());

        // Allocate 15 units -> 10 from A + 5 from B
        var allocs = InventoryService.CalculateFefoAllocation(productId, "Fresh Milk 1L", Quantity.ToMilliUnits(15), sellable);
        Assert.Equal(2, allocs.Count);
        Assert.Equal("A", allocs[0].BatchNumber);
        Assert.Equal(Quantity.ToMilliUnits(10), allocs[0].QuantityMilli);
        Assert.Equal("B", allocs[1].BatchNumber);
        Assert.Equal(Quantity.ToMilliUnits(5), allocs[1].QuantityMilli);

        // Requesting more than available (75) throws InsufficientStockException
        Assert.Throws<InsufficientStockException>(() =>
            InventoryService.CalculateFefoAllocation(productId, "Fresh Milk 1L", Quantity.ToMilliUnits(76), sellable));
    }

    [Fact]
    public async Task RecordLoss_ReducesBatchAndWritesStockMovement()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var catId = (await new CategoryRepository(_factory).GetAllAsync())[0].CategoryId;
        var unitId = (await new UnitRepository(_factory).GetAllAsync())[0].UnitId;
        var productId = await new ProductRepository(_factory).CreateAsync(new Product
        {
            ProductName = "Yogurt",
            Sku = "DRY-002",
            CategoryId = catId,
            UnitId = unitId
        }, Array.Empty<string>());

        var invRepo = new InventoryRepository(_factory);
        var invSvc = new InventoryService(invRepo);
        var batchId = await invSvc.ReceiveBatchAsync(new StockBatch
        {
            BatchNumber = "Y-01",
            ProductId = productId,
            ReceivedQuantityMilli = Quantity.ToMilliUnits(10),
            UnitCostMinor = Money.ToMinorUnits(80m)
        }, null);

        await invSvc.RecordLossAsync(batchId, Quantity.ToMilliUnits(3), StockMovementType.DamagedGoods, "Broken cups", null);

        var updated = await invRepo.GetBatchByIdAsync(batchId);
        Assert.Equal(Quantity.ToMilliUnits(7), updated!.RemainingQuantityMilli);

        var movements = await new StockMovementRepository(_factory).GetByProductAsync(productId);
        Assert.Equal(2, movements.Count);
        Assert.Contains(movements, m => m.MovementType == StockMovementType.DamagedGoods && m.QuantityChangeMilli == Quantity.ToMilliUnits(-3));
    }

    [Fact]
    public async Task StockAndExpiryFiltersAndAlertSummary_ReturnExpectedBuckets()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var catId = (await new CategoryRepository(_factory).GetAllAsync())[0].CategoryId;
        var unitId = (await new UnitRepository(_factory).GetAllAsync()).First(u => u.Code == "PCS").UnitId;
        var prodRepo = new ProductRepository(_factory);
        var invRepo = new InventoryRepository(_factory);
        var invSvc = new InventoryService(invRepo, prodRepo);
        var today = DateTime.Today;

        var supA = await invRepo.CreateSupplierAsync(new Supplier { Name = "Alpha Supply" });
        var supB = await invRepo.CreateSupplierAsync(new Supplier { Name = "Beta Foods" });

        // Out-of-stock product (only expired stock)
        var outProd = await prodRepo.CreateAsync(new Product
        {
            ProductName = "Expired Only Item", Sku = "STK-OUT", CategoryId = catId, UnitId = unitId,
            ReorderLevelMilli = Quantity.ToMilliUnits(5)
        }, Array.Empty<string>());

        // Low-stock product (4 available, reorder 10)
        var lowProd = await prodRepo.CreateAsync(new Product
        {
            ProductName = "Low Stock Milk", Sku = "STK-LOW", CategoryId = catId, UnitId = unitId,
            ReorderLevelMilli = Quantity.ToMilliUnits(10)
        }, Array.Empty<string>());

        // In-stock product (50 available, reorder 10)
        var okProd = await prodRepo.CreateAsync(new Product
        {
            ProductName = "Healthy Soap", Sku = "STK-OK", CategoryId = catId, UnitId = unitId,
            ReorderLevelMilli = Quantity.ToMilliUnits(10)
        }, Array.Empty<string>());

        // Expired (2d ago), value = 3 * 100 = 300
        await invSvc.ReceiveBatchAsync(new StockBatch
        {
            BatchNumber = "B-EXP", ProductId = outProd, SupplierId = supA,
            ReceivedQuantityMilli = Quantity.ToMilliUnits(3), UnitCostMinor = Money.ToMinorUnits(100m),
            ExpiryDate = today.AddDays(-2)
        }, null);

        // Critical (4d left), Low Stock product
        await invSvc.ReceiveBatchAsync(new StockBatch
        {
            BatchNumber = "B-CRIT", ProductId = lowProd, SupplierId = supA,
            ReceivedQuantityMilli = Quantity.ToMilliUnits(4), UnitCostMinor = Money.ToMinorUnits(200m),
            ExpiryDate = today.AddDays(4)
        }, null);

        // Warning (20d left)
        await invSvc.ReceiveBatchAsync(new StockBatch
        {
            BatchNumber = "B-WARN", ProductId = okProd, SupplierId = supB,
            ReceivedQuantityMilli = Quantity.ToMilliUnits(15), UnitCostMinor = Money.ToMinorUnits(50m),
            ExpiryDate = today.AddDays(20)
        }, null);

        // Upcoming (45d left)
        await invSvc.ReceiveBatchAsync(new StockBatch
        {
            BatchNumber = "B-UP", ProductId = okProd, SupplierId = supB,
            ReceivedQuantityMilli = Quantity.ToMilliUnits(15), UnitCostMinor = Money.ToMinorUnits(50m),
            ExpiryDate = today.AddDays(45)
        }, null);

        // Normal (120d left)
        await invSvc.ReceiveBatchAsync(new StockBatch
        {
            BatchNumber = "B-NORM", ProductId = okProd, SupplierId = supB,
            ReceivedQuantityMilli = Quantity.ToMilliUnits(10), UnitCostMinor = Money.ToMinorUnits(50m),
            ExpiryDate = today.AddDays(120)
        }, null);

        // No expiry + blocked batch
        var blockedNoExpId = await invSvc.ReceiveBatchAsync(new StockBatch
        {
            BatchNumber = "B-NOEXP-BLK", ProductId = okProd, SupplierId = supA,
            ReceivedQuantityMilli = Quantity.ToMilliUnits(10), UnitCostMinor = Money.ToMinorUnits(50m),
            ExpiryDate = null
        }, null);
        await invSvc.BlockBatchAsync(blockedNoExpId);

        // Healthy no-expiry batch so okProd remains above reorder (15+15+10+10 = 50)
        await invSvc.ReceiveBatchAsync(new StockBatch
        {
            BatchNumber = "B-NOEXP-OK", ProductId = okProd, SupplierId = supB,
            ReceivedQuantityMilli = Quantity.ToMilliUnits(10), UnitCostMinor = Money.ToMinorUnits(50m),
            ExpiryDate = null
        }, null);

        // Stock status filters on Products
        Assert.Equal("STK-OUT", Assert.Single((await prodRepo.SearchAsync(new ProductSearchQuery { StockFilter = StockStatusFilter.OutOfStock })).Items).Sku);
        Assert.Equal("STK-LOW", Assert.Single((await prodRepo.SearchAsync(new ProductSearchQuery { StockFilter = StockStatusFilter.LowStock })).Items).Sku);
        Assert.Equal("STK-OK", Assert.Single((await prodRepo.SearchAsync(new ProductSearchQuery { StockFilter = StockStatusFilter.InStock })).Items).Sku);
        Assert.Equal(2, (await prodRepo.SearchAsync(new ProductSearchQuery { StockFilter = StockStatusFilter.NeedsAttention })).TotalCount);

        // Expiry & batch filters
        Assert.Equal("B-EXP", Assert.Single(await invSvc.SearchBatchesAsync(new BatchFilterQuery { ExpiryFilter = ExpiryFilterOption.Expired }, today)).BatchNumber);
        Assert.Equal("B-CRIT", Assert.Single(await invSvc.SearchBatchesAsync(new BatchFilterQuery { ExpiryFilter = ExpiryFilterOption.Critical7 }, today)).BatchNumber);
        Assert.Equal("B-WARN", Assert.Single(await invSvc.SearchBatchesAsync(new BatchFilterQuery { ExpiryFilter = ExpiryFilterOption.Warning30 }, today)).BatchNumber);
        Assert.Equal("B-UP", Assert.Single(await invSvc.SearchBatchesAsync(new BatchFilterQuery { ExpiryFilter = ExpiryFilterOption.Upcoming60 }, today)).BatchNumber);
        Assert.Equal("B-NORM", Assert.Single(await invSvc.SearchBatchesAsync(new BatchFilterQuery { ExpiryFilter = ExpiryFilterOption.Normal }, today)).BatchNumber);
        Assert.Equal(2, (await invSvc.SearchBatchesAsync(new BatchFilterQuery { ExpiryFilter = ExpiryFilterOption.NoExpiry }, today)).Count);
        Assert.Equal(4, (await invSvc.SearchBatchesAsync(new BatchFilterQuery { ExpiryFilter = ExpiryFilterOption.ExpiringOrExpired60 }, today)).Count);
        Assert.Equal("B-NOEXP-BLK", Assert.Single(await invSvc.SearchBatchesAsync(new BatchFilterQuery { Status = BatchStatus.Blocked }, today)).BatchNumber);
        Assert.Equal(3, (await invSvc.SearchBatchesAsync(new BatchFilterQuery { SupplierId = supA }, today)).Count);
        Assert.Equal("B-CRIT", Assert.Single(await invSvc.SearchBatchesAsync(new BatchFilterQuery { SearchText = "Low Stock" }, today)).BatchNumber);

        // Alert summary
        var summary = await invSvc.GetAlertSummaryAsync(today);
        Assert.Equal(1, summary.OutOfStockCount);
        Assert.Equal(1, summary.LowStockCount);
        Assert.Equal(1, summary.ExpiredBatchCount);
        Assert.Equal(1, summary.CriticalExpiryCount);
        Assert.Equal(1, summary.WarningExpiryCount);
        Assert.Equal(1, summary.UpcomingExpiryCount);
        Assert.Equal(1, summary.BlockedBatchCount);
        Assert.Equal(Money.ToMinorUnits(300m), summary.ExpiredStockValueMinor);
        Assert.True(summary.HasCriticalAlerts);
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
