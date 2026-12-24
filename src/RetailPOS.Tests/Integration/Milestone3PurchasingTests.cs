using RetailPOS.Application.Services;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.Exceptions;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Infrastructure.Database;
using RetailPOS.Infrastructure.Repositories;
using RetailPOS.Infrastructure.Security;

namespace RetailPOS.Tests.Integration;

public sealed class Milestone3PurchasingTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;

    public Milestone3PurchasingTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"xonit_m3_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "retailpos.db"));
    }

    [Fact]
    public async Task PurchaseOrder_DraftDoesNotAddStock_PartialGrnCreatesInvoice_AndSupplierPaymentTracksCash()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var auth = new AuthService(new UserRepository(_factory), new Pbkdf2PasswordHasher(10_000));
        var admin = await auth.CreateInitialAdminAsync("admin", "Admin", "Pass123!");
        var catId = (await new CategoryRepository(_factory).GetAllAsync())[0].CategoryId;
        var unitId = (await new UnitRepository(_factory).GetAllAsync())[0].UnitId;
        var prodRepo = new ProductRepository(_factory);
        var invRepo = new InventoryRepository(_factory);
        var poSvc = new PurchasingService(new PurchasingRepository(_factory));
        var cashSvc = new CashSessionService(new CashSessionRepository(_factory));

        var supId = await invRepo.CreateSupplierAsync(new Supplier { Name = "Lanka Distributors" });
        var pid = await prodRepo.CreateAsync(new Product
        {
            ProductName = "Flour 1kg",
            Sku = "FLR-1",
            CategoryId = catId,
            UnitId = unitId,
            CostPriceMinor = Money.ToMinorUnits(200m),
            SellingPriceMinor = Money.ToMinorUnits(260m),
            ReorderLevelMilli = Quantity.ToMilliUnits(5)
        }, Array.Empty<string>());

        // Reorder suggestions should flag Flour (0 <= 5)
        var suggestions = await poSvc.GetReorderSuggestionsAsync(DateTime.Today);
        Assert.Contains(suggestions, s => s.ProductId == pid);

        // 1. Draft PO for 10 units -> stock remains 0!
        var poId = await poSvc.CreateDraftOrderAsync(
            new PurchaseOrder { ReferenceNumber = "PO-100", SupplierId = supId },
            new[] { new PurchaseOrderItem { ProductId = pid, QuantityMilli = Quantity.ToMilliUnits(10), UnitCostMinor = Money.ToMinorUnits(200m) } },
            admin.UserId);
        Assert.Equal(0L, await invRepo.GetSellableStockMilliAsync(pid, DateTime.Today));

        // 2. Approve PO -> receive 6 of 10 (partial GRN)
        await poSvc.ApproveOrderAsync(poId, admin.UserId);
        var poLoaded = (await poSvc.GetOrderByIdAsync(poId))!;
        var poLine = poLoaded.Items[0];

        await poSvc.ReceiveGoodsAsync(
            poId,
            "SUP-INV-1",
            new[] { new GoodsReceiptItemInput(poLine.PurchaseItemId, pid, Quantity.ToMilliUnits(6), Money.ToMinorUnits(200m), "F-B1", DateTime.Today.AddDays(90)) },
            admin.UserId);

        Assert.Equal(PurchaseOrderStatus.PartiallyReceived, (await poSvc.GetOrderByIdAsync(poId))!.Status);
        Assert.Equal(Quantity.ToMilliUnits(6), await invRepo.GetSellableStockMilliAsync(pid, DateTime.Today));

        // Supplier invoice created for 6 * 200 = 1200
        var inv = Assert.Single(await poSvc.GetInvoicesAsync(supId, unpaidOnly: true));
        Assert.Equal(Money.ToMinorUnits(1200m), inv.TotalAmountMinor);
        Assert.Equal(Money.ToMinorUnits(1200m), await poSvc.GetSupplierBalanceAsync(supId));

        // 3. Over-receive (5 > remaining 4) fails
        await Assert.ThrowsAsync<ValidationException>(() =>
            poSvc.ReceiveGoodsAsync(
                poId, "SUP-INV-2",
                new[] { new GoodsReceiptItemInput(poLine.PurchaseItemId, pid, Quantity.ToMilliUnits(5), Money.ToMinorUnits(200m), "F-B2", null) },
                admin.UserId));

        // 4. Receive remaining 4 -> PO becomes Received
        await poSvc.ReceiveGoodsAsync(
            poId, "SUP-INV-2",
            new[] { new GoodsReceiptItemInput(poLine.PurchaseItemId, pid, Quantity.ToMilliUnits(4), Money.ToMinorUnits(200m), "F-B2", null) },
            admin.UserId);
        Assert.Equal(PurchaseOrderStatus.Received, (await poSvc.GetOrderByIdAsync(poId))!.Status);
        Assert.Equal(Quantity.ToMilliUnits(10), await invRepo.GetSellableStockMilliAsync(pid, DateTime.Today));

        // 5. Pay first invoice: Rs. 500 Cash (reduces active shift drawer) + Rs. 700 Bank Transfer (does NOT reduce drawer)
        var sessionId = await cashSvc.OpenShiftAsync("TERM-01", admin.UserId, Money.ToMinorUnits(1000m));
        await poSvc.RecordSupplierPaymentAsync(inv.InvoiceId, Money.ToMinorUnits(500m), PaymentMethod.Cash, null, "Cash part", admin.UserId, sessionId);
        await poSvc.RecordSupplierPaymentAsync(inv.InvoiceId, Money.ToMinorUnits(700m), PaymentMethod.BankTransfer, "TX-99", "Bank part", admin.UserId, sessionId);

        Assert.Equal(Money.ToMinorUnits(500m), await cashSvc.GetExpectedCashAsync(sessionId));
        var paidInv = (await poSvc.GetInvoicesAsync(supId)).First(i => i.InvoiceId == inv.InvoiceId);
        Assert.Equal(SupplierPaymentStatus.Paid, paidInv.Status);
    }

    [Fact]
    public async Task StockCountAndTransfer_ReconcileVariances_AndMoveStockBetweenLocations()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var auth = new AuthService(new UserRepository(_factory), new Pbkdf2PasswordHasher(10_000));
        var admin = await auth.CreateInitialAdminAsync("admin", "Admin", "Pass123!");
        var catId = (await new CategoryRepository(_factory).GetAllAsync())[0].CategoryId;
        var unitId = (await new UnitRepository(_factory).GetAllAsync())[0].UnitId;
        var prodRepo = new ProductRepository(_factory);
        var invRepo = new InventoryRepository(_factory);
        var stockSvc = new StockControlService(new StockControlRepository(_factory));

        var locations = await stockSvc.GetLocationsAsync();
        Assert.True(locations.Count >= 2);
        var backroom = locations.First(l => l.Name.Contains("Backroom"));

        var pid = await prodRepo.CreateAsync(new Product
        {
            ProductName = "Soap Bar",
            Sku = "SP-1",
            CategoryId = catId,
            UnitId = unitId,
            SellingPriceMinor = Money.ToMinorUnits(150m)
        }, Array.Empty<string>());

        var batchId = await invRepo.ReceiveBatchAsync(new StockBatch
        {
            BatchNumber = "SP-B1",
            ProductId = pid,
            ReceivedQuantityMilli = Quantity.ToMilliUnits(10),
            UnitCostMinor = Money.ToMinorUnits(100m)
        }, admin.UserId);

        // 1. Physical stock count: system 10, counted 8 -> reconcile sets remaining to 8
        var countId = await stockSvc.CreateStockCountAsync(locations[0].LocationId, admin.UserId, "Monthly audit");
        await stockSvc.SaveCountItemAsync(countId, batchId, Quantity.ToMilliUnits(8), "2 missing");
        await stockSvc.ReconcileStockCountAsync(countId, admin.UserId);
        Assert.Equal(Quantity.ToMilliUnits(8), (await invRepo.GetBatchByIdAsync(batchId))!.RemainingQuantityMilli);
        Assert.Equal(StockCountStatus.Reconciled, (await stockSvc.GetStockCountByIdAsync(countId))!.Status);

        // 2. Transfer 3 units from Main Store to Backroom Warehouse (total stays 8)
        await stockSvc.TransferStockAsync(batchId, backroom.LocationId, Quantity.ToMilliUnits(3), "Move to reserve", admin.UserId);
        Assert.Equal(Quantity.ToMilliUnits(5), (await invRepo.GetBatchByIdAsync(batchId))!.RemainingQuantityMilli);
        Assert.Equal(Quantity.ToMilliUnits(8), await invRepo.GetSellableStockMilliAsync(pid, DateTime.Today));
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
