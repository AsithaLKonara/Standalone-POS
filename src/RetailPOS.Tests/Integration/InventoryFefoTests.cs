using RetailPOS.Application.Services;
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
