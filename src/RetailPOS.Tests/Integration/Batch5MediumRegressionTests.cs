using Dapper;
using RetailPOS.Application.Services;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.Exceptions;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Infrastructure.Database;
using RetailPOS.Infrastructure.Repositories;
using RetailPOS.Infrastructure.Security;

namespace RetailPOS.Tests.Integration;

public sealed class Batch5MediumRegressionTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;

    public Batch5MediumRegressionTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"xonit_b5_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "retailpos.db"));
    }

    private async Task<(long AdminId, long CatId, long UnitId, ProductRepository ProdRepo, InventoryRepository InvRepo, SalesRepository SalesRepo)> InitCoreAsync()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var auth = new AuthService(new UserRepository(_factory), new Pbkdf2PasswordHasher(10_000));
        var admin = await auth.CreateInitialAdminAsync("admin", "Admin User", "Pass123!");
        var catId = (await new CategoryRepository(_factory).GetAllAsync())[0].CategoryId;
        var unitId = (await new UnitRepository(_factory).GetAllAsync()).First(u => u.Code == "PCS").UnitId;
        return (admin.UserId, catId, unitId, new ProductRepository(_factory), new InventoryRepository(_factory), new SalesRepository(_factory));
    }

    // -------------------------------------------------------------------------
    // RET-003: Multi-Batch LIFO Return Split + Exact Rounding + Sequential Remainder
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Ret003_CustomerReturn_MultiBatchFefoSale_SplitsLifoWithZeroRoundingLoss_AndRespectsRemainingPerBatch()
    {
        var (adminId, catId, unitId, prodRepo, invRepo, salesRepo) = await InitCoreAsync();
        var pid = await prodRepo.CreateAsync(new Product
        {
            ProductName = "Artisan Tea",
            Sku = "RET3-TEA",
            CategoryId = catId,
            UnitId = unitId,
            CostPriceMinor = Money.ToMinorUnits(100m),
            SellingPriceMinor = Money.ToMinorUnits(101m)
        }, Array.Empty<string>());
        var product = (await prodRepo.GetByIdAsync(pid))!;

        var today = new DateTime(2026, 12, 28);
        // Batch 1 (earliest expiry, qty 3) and Batch 2 (later expiry, qty 4)
        var batch1Id = await invRepo.ReceiveBatchAsync(new StockBatch
        {
            BatchNumber = "RET3-B1",
            ProductId = pid,
            ReceivedQuantityMilli = Quantity.ToMilliUnits(3),
            UnitCostMinor = Money.ToMinorUnits(60m),
            ExpiryDate = today.AddDays(10)
        }, adminId);
        var batch2Id = await invRepo.ReceiveBatchAsync(new StockBatch
        {
            BatchNumber = "RET3-B2",
            ProductId = pid,
            ReceivedQuantityMilli = Quantity.ToMilliUnits(4),
            UnitCostMinor = Money.ToMinorUnits(70m),
            ExpiryDate = today.AddDays(20)
        }, adminId);

        // Sell 7 units @ 101.00 = 707.00, 7% bill discount -> odd minor refund sums when split across batches
        var cart = new CartService();
        cart.AddProduct(product, Quantity.ToMilliUnits(7));
        cart.SetBillDiscount(DiscountType.Percentage, 7m);
        var sale = (await new CheckoutService(salesRepo).CompleteCheckoutAsync(
            cart,
            new[] { new CheckoutPaymentInput(PaymentMethod.Cash, Money.ToMinorUnits(700m)) },
            adminId, "Admin User", idempotencyKey: "RET003-SALE", localNow: today, printReceipt: false)).Sale;

        Assert.Equal(0L, (await invRepo.GetBatchByIdAsync(batch1Id))!.RemainingQuantityMilli);
        Assert.Equal(0L, (await invRepo.GetBatchByIdAsync(batch2Id))!.RemainingQuantityMilli);

        var returnSvc = new SalesReturnService(salesRepo, invRepo);

        // Return 5 of 7 -> LIFO restocks Batch 2 completely (4) and Batch 1 partially (1)
        var ret1Id = await returnSvc.ProcessCustomerReturnAsync(
            sale, sale.Items[0], Quantity.ToMilliUnits(5),
            ItemInspectionStatus.Acceptable, "Partial multi-batch return", adminId, localDate: today);

        Assert.Equal(Quantity.ToMilliUnits(4), (await invRepo.GetBatchByIdAsync(batch2Id))!.RemainingQuantityMilli);
        Assert.Equal(Quantity.ToMilliUnits(1), (await invRepo.GetBatchByIdAsync(batch1Id))!.RemainingQuantityMilli);

        await using var conn = await _factory.OpenConnectionAsync();
        var ret1Header = await conn.QuerySingleAsync<long>("SELECT TotalRefundMinor FROM Returns WHERE ReturnId = @Id;", new { Id = ret1Id });
        var ret1Items = (await conn.QueryAsync<(long BatchId, long QtyMilli, long LineTotalMinor)>(
            "SELECT BatchId, QuantityMilli, LineTotalMinor FROM ReturnItems WHERE ReturnId = @Id ORDER BY ReturnItemId;",
            new { Id = ret1Id })).ToList();
        Assert.Equal(2, ret1Items.Count);
        Assert.Equal(ret1Header, ret1Items.Sum(i => i.LineTotalMinor));

        // Sequential return of remaining 2 -> Batch 2 untouched (4), Batch 1 gets remaining 2 (1 -> 3)
        var ret2Id = await returnSvc.ProcessCustomerReturnAsync(
            sale, sale.Items[0], Quantity.ToMilliUnits(2),
            ItemInspectionStatus.Acceptable, "Remaining return", adminId, localDate: today);

        Assert.Equal(Quantity.ToMilliUnits(4), (await invRepo.GetBatchByIdAsync(batch2Id))!.RemainingQuantityMilli);
        Assert.Equal(Quantity.ToMilliUnits(3), (await invRepo.GetBatchByIdAsync(batch1Id))!.RemainingQuantityMilli);

        var ret2Header = await conn.QuerySingleAsync<long>("SELECT TotalRefundMinor FROM Returns WHERE ReturnId = @Id;", new { Id = ret2Id });
        var ret2Items = (await conn.QueryAsync<(long BatchId, long QtyMilli, long LineTotalMinor)>(
            "SELECT BatchId, QuantityMilli, LineTotalMinor FROM ReturnItems WHERE ReturnId = @Id;",
            new { Id = ret2Id })).ToList();
        var onlyRet2 = Assert.Single(ret2Items);
        Assert.Equal(batch1Id, onlyRet2.BatchId);
        Assert.Equal(Quantity.ToMilliUnits(2), onlyRet2.QtyMilli);
        Assert.Equal(ret2Header, onlyRet2.LineTotalMinor);
        Assert.Equal(sale.TotalMinor, ret1Header + ret2Header);
    }

    // -------------------------------------------------------------------------
    // PAY-002: Voiding StoreCredit & Cash Sales (Ledger Reversal + Open Shift Enforcement)
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Pay002_VoidSale_RestoresStoreCreditWithLedgerReversal_AndRequiresOpenCashSessionForCashSales()
    {
        var (adminId, catId, unitId, prodRepo, invRepo, salesRepo) = await InitCoreAsync();
        var pid = await prodRepo.CreateAsync(new Product
        {
            ProductName = "Spice Pack",
            Sku = "PAY2-SPC",
            CategoryId = catId,
            UnitId = unitId,
            SellingPriceMinor = Money.ToMinorUnits(300m)
        }, Array.Empty<string>());
        var product = (await prodRepo.GetByIdAsync(pid))!;
        var today = new DateTime(2026, 12, 28);
        await invRepo.ReceiveBatchAsync(new StockBatch
        {
            BatchNumber = "SPC-B1",
            ProductId = pid,
            ReceivedQuantityMilli = Quantity.ToMilliUnits(20),
            UnitCostMinor = Money.ToMinorUnits(150m)
        }, adminId);

        // 1. StoreCredit sale void restores StoreCreditBalanceMinor & logs CustomerLedger SaleVoid reversal
        var custRepo = new CustomerRepository(_factory);
        var custId = await custRepo.CreateAsync(new Customer
        {
            FullName = "Store Credit Customer",
            Phone = "0771230000",
            StoreCreditBalanceMinor = Money.ToMinorUnits(1000m)
        });

        var scCart = new CartService();
        scCart.AddProduct(product, Quantity.ToMilliUnits(2)); // 600.00
        var scSale = (await new CheckoutService(salesRepo).CompleteCheckoutAsync(
            scCart,
            new[] { new CheckoutPaymentInput(PaymentMethod.StoreCredit, Money.ToMinorUnits(600m)) },
            adminId, "Admin User", idempotencyKey: "PAY002-SC", localNow: today, customerId: custId, printReceipt: false)).Sale;

        Assert.Equal(Money.ToMinorUnits(400m), (await custRepo.GetByIdAsync(custId))!.StoreCreditBalanceMinor);

        await salesRepo.VoidSaleAtomicAsync(scSale.SaleId, "Customer cancelled", adminId, today);

        Assert.Equal(Money.ToMinorUnits(1000m), (await custRepo.GetByIdAsync(custId))!.StoreCreditBalanceMinor);
        var ledger = await custRepo.GetLedgerAsync(custId, 10);
        Assert.Contains(ledger, l =>
            l.ReferenceType == "SaleVoid" &&
            l.ReferenceId == scSale.ReceiptNumber &&
            l.AmountMinor == Money.ToMinorUnits(600m));

        // 2. Cash sale void rejects null cashSessionId, succeeds with valid open cashSessionId
        var cashRepo = new CashSessionRepository(_factory);
        var sessionId = await cashRepo.OpenSessionAsync("TERM-01", adminId, Money.ToMinorUnits(1000m));

        var cashCart = new CartService();
        cashCart.AddProduct(product, Quantity.ToMilliUnits(1)); // 300.00
        var cashSale = (await new CheckoutService(salesRepo).CompleteCheckoutAsync(
            cashCart,
            new[] { new CheckoutPaymentInput(PaymentMethod.Cash, Money.ToMinorUnits(500m)) }, // 200 change -> net 300
            adminId, "Admin User", idempotencyKey: "PAY002-CASH", localNow: today, cashSessionId: sessionId, printReceipt: false)).Sale;

        Assert.Equal(Money.ToMinorUnits(1300m), await cashRepo.CalculateExpectedCashAsync(sessionId));

        await Assert.ThrowsAsync<ValidationException>(() =>
            salesRepo.VoidSaleAtomicAsync(cashSale.SaleId, "No shift", adminId, today, cashSessionId: null));
        Assert.Equal(SaleStatus.Completed, (await salesRepo.GetByIdAsync(cashSale.SaleId))!.Status);

        await salesRepo.VoidSaleAtomicAsync(cashSale.SaleId, "Valid shift void", adminId, today, cashSessionId: sessionId);
        Assert.Equal(SaleStatus.Voided, (await salesRepo.GetByIdAsync(cashSale.SaleId))!.Status);
        Assert.Equal(Money.ToMinorUnits(1000m), await cashRepo.CalculateExpectedCashAsync(sessionId));

        await using var conn = await _factory.OpenConnectionAsync();
        var voidMove = await conn.QuerySingleAsync<long>(
            "SELECT AmountMinor FROM CashMovements WHERE CashSessionId = @Sid AND ReferenceType = 'SaleVoid' AND ReferenceId = @Ref;",
            new { Sid = sessionId, Ref = cashSale.ReceiptNumber });
        Assert.Equal(-Money.ToMinorUnits(300m), voidMove);
    }

    // -------------------------------------------------------------------------
    // SHF-002: Double-Close Cash Session Guard
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Shf002_CloseSessionAsync_ThrowsDomainExceptionWhenAlreadyClosed()
    {
        var (adminId, _, _, _, _, _) = await InitCoreAsync();
        var cashRepo = new CashSessionRepository(_factory);
        var sessionId = await cashRepo.OpenSessionAsync("TERM-01", adminId, Money.ToMinorUnits(500m));

        var closed = await cashRepo.CloseSessionAsync(sessionId, Money.ToMinorUnits(500m), "First close");
        Assert.Equal(CashSessionStatus.Closed, closed.Status);

        await Assert.ThrowsAsync<DomainException>(() =>
            cashRepo.CloseSessionAsync(sessionId, Money.ToMinorUnits(500m), "Second close"));
    }

    // -------------------------------------------------------------------------
    // SHF-003: Per-Shift Scoped X-Report & Live Expected Cash
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Shf003_BuildXReportAsync_ScopesSalesReturnsAndExpectedCashToOpenShift()
    {
        var (adminId, catId, unitId, prodRepo, invRepo, salesRepo) = await InitCoreAsync();
        var pid = await prodRepo.CreateAsync(new Product
        {
            ProductName = "Milk 1L",
            Sku = "SHF3-MLK",
            CategoryId = catId,
            UnitId = unitId,
            SellingPriceMinor = Money.ToMinorUnits(200m)
        }, Array.Empty<string>());
        var product = (await prodRepo.GetByIdAsync(pid))!;
        var today = new DateTime(2026, 12, 28, 12, 0, 0);
        var dateStr = today.ToString("yyyy-MM-dd");
        await invRepo.ReceiveBatchAsync(new StockBatch
        {
            BatchNumber = "MLK-B1",
            ProductId = pid,
            ReceivedQuantityMilli = Quantity.ToMilliUnits(50),
            UnitCostMinor = Money.ToMinorUnits(150m)
        }, adminId);

        var cashRepo = new CashSessionRepository(_factory);
        var checkout = new CheckoutService(salesRepo);
        var returnSvc = new SalesReturnService(salesRepo, invRepo);

        // Shift 1 (closed): opening 500, Cash sale 1000 -> closed
        var shift1Id = await cashRepo.OpenSessionAsync("TERM-01", adminId, Money.ToMinorUnits(500m));
        var c1 = new CartService();
        c1.AddProduct(product, Quantity.ToMilliUnits(5)); // 1000
        await checkout.CompleteCheckoutAsync(
            c1, new[] { new CheckoutPaymentInput(PaymentMethod.Cash, Money.ToMinorUnits(1000m)) },
            adminId, "Admin User", idempotencyKey: "SHF3-S1", localNow: today, cashSessionId: shift1Id, printReceipt: false);
        await cashRepo.CloseSessionAsync(shift1Id, Money.ToMinorUnits(1500m), "Morning shift");

        // Shift 2 (open): opening 300, Cash sale 800 + Card sale 400 = 1200, Cash return 200
        var shift2Id = await cashRepo.OpenSessionAsync("TERM-01", adminId, Money.ToMinorUnits(300m));
        var c2 = new CartService();
        c2.AddProduct(product, Quantity.ToMilliUnits(4)); // 800 Cash
        var cashSale2 = (await checkout.CompleteCheckoutAsync(
            c2, new[] { new CheckoutPaymentInput(PaymentMethod.Cash, Money.ToMinorUnits(800m)) },
            adminId, "Admin User", idempotencyKey: "SHF3-S2A", localNow: today.AddHours(2), cashSessionId: shift2Id, printReceipt: false)).Sale;

        var c3 = new CartService();
        c3.AddProduct(product, Quantity.ToMilliUnits(2)); // 400 Card
        await checkout.CompleteCheckoutAsync(
            c3, new[] { new CheckoutPaymentInput(PaymentMethod.Card, Money.ToMinorUnits(400m), "CARD-2") },
            adminId, "Admin User", idempotencyKey: "SHF3-S2B", localNow: today.AddHours(3), cashSessionId: shift2Id, printReceipt: false);

        await returnSvc.ProcessCustomerReturnAsync(
            cashSale2, cashSale2.Items[0], Quantity.ToMilliUnits(1),
            ItemInspectionStatus.Acceptable, "Shift 2 return", adminId,
            localDate: today, refundMethod: PaymentMethod.Cash, cashSessionId: shift2Id);

        var zRepo = new ZReportRepository(_factory, new ElectronicJournalRepository(_factory));
        var xReport = await zRepo.BuildXReportAsync(dateStr, cashSessionId: shift2Id);

        // Shift 2 only: Gross 1200, Returns 200, Net 1000, ExpectedCash = 300 + 800 - 200 = 900
        Assert.Equal(Money.ToMinorUnits(1200m), xReport.GrossSalesMinor);
        Assert.Equal(Money.ToMinorUnits(200m), xReport.ReturnsMinor);
        Assert.Equal(Money.ToMinorUnits(1000m), xReport.NetSalesMinor);
        Assert.Equal(Money.ToMinorUnits(900m), xReport.ExpectedCashMinor);
    }

    // -------------------------------------------------------------------------
    // RPT-003: Dashboard KPIs Return Net Revenue Matching Gross Profit
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Rpt003_GetDashboardKpisAsync_ReturnsNetRevenueMatchingGrossProfitAndDailyReport()
    {
        var (adminId, catId, unitId, prodRepo, invRepo, salesRepo) = await InitCoreAsync();
        var pid = await prodRepo.CreateAsync(new Product
        {
            ProductName = "Coffee Beans 1kg",
            Sku = "RPT3-COF",
            CategoryId = catId,
            UnitId = unitId,
            SellingPriceMinor = Money.ToMinorUnits(1000m)
        }, Array.Empty<string>());
        var product = (await prodRepo.GetByIdAsync(pid))!;
        var today = new DateTime(2026, 12, 28);
        var dateStr = today.ToString("yyyy-MM-dd");
        await invRepo.ReceiveBatchAsync(new StockBatch
        {
            BatchNumber = "COF-R3",
            ProductId = pid,
            ReceivedQuantityMilli = Quantity.ToMilliUnits(10),
            UnitCostMinor = Money.ToMinorUnits(500m)
        }, adminId);

        // Sell 2 @ 1000 = 2000 gross, 10% discount (-200 -> 1800 net sale, 1000 COGS)
        var cart = new CartService();
        cart.AddProduct(product, Quantity.ToMilliUnits(2));
        cart.SetBillDiscount(DiscountType.Percentage, 10m);
        var sale = (await new CheckoutService(salesRepo).CompleteCheckoutAsync(
            cart, new[] { new CheckoutPaymentInput(PaymentMethod.Cash, Money.ToMinorUnits(1800m)) },
            adminId, "Admin User", idempotencyKey: "RPT003-S1", localNow: today, printReceipt: false)).Sale;

        // Return 1 unit (prorated refund = 900, restocked COGS = 500)
        await new SalesReturnService(salesRepo, invRepo).ProcessCustomerReturnAsync(
            sale, sale.Items[0], Quantity.ToMilliUnits(1),
            ItemInspectionStatus.Acceptable, "KPI net test", adminId, localDate: today);

        var reports = new ReportRepository(_factory);
        var kpis = await reports.GetDashboardKpisAsync(dateStr, today);
        var daily = Assert.Single(await reports.GetDailySalesReportAsync(dateStr, dateStr));

        // Net Revenue = 2000 - 200 - 900 = 900; Net COGS = 1000 - 500 = 500; Gross Profit = 400
        Assert.Equal(Money.ToMinorUnits(900m), kpis.RevenueMinor);
        Assert.Equal(Money.ToMinorUnits(200m), kpis.TotalDiscountsMinor);
        Assert.Equal(Money.ToMinorUnits(900m), kpis.ReturnsMinor);
        Assert.Equal(Money.ToMinorUnits(400m), kpis.GrossProfitMinor);
        Assert.Equal(daily.NetSalesMinor, kpis.RevenueMinor);
        Assert.Equal(daily.GrossProfitMinor, kpis.GrossProfitMinor);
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
