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

public sealed class Batch2HighRegressionTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;

    public Batch2HighRegressionTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"xonit_b2_test_{Guid.NewGuid():N}");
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

    private static async Task<Product> CreateProductWithStockAsync(
        ProductRepository prodRepo,
        InventoryRepository invRepo,
        long catId,
        long unitId,
        long adminId,
        string name,
        string sku,
        decimal sellingPrice,
        decimal costPrice,
        decimal qty)
    {
        var pid = await prodRepo.CreateAsync(new Product
        {
            ProductName = name,
            Sku = sku,
            CategoryId = catId,
            UnitId = unitId,
            CostPriceMinor = Money.ToMinorUnits(costPrice),
            SellingPriceMinor = Money.ToMinorUnits(sellingPrice)
        }, Array.Empty<string>());

        await invRepo.ReceiveBatchAsync(new StockBatch
        {
            BatchNumber = $"{sku}-B1",
            ProductId = pid,
            ReceivedQuantityMilli = Quantity.ToMilliUnits(qty),
            UnitCostMinor = Money.ToMinorUnits(costPrice),
            ExpiryDate = DateTime.Today.AddDays(90)
        }, adminId);

        return (await prodRepo.GetByIdAsync(pid))!;
    }

    // -------------------------------------------------------------------------
    // RET-001: Customer Return Refund Settlement (Cash, CustomerCredit, StoreCredit)
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Ret001_CustomerReturn_CashRefund_InsertsRefundAndNegativeCashMovementInShift()
    {
        var (adminId, catId, unitId, prodRepo, invRepo, salesRepo) = await InitCoreAsync();
        var product = await CreateProductWithStockAsync(prodRepo, invRepo, catId, unitId, adminId, "Coffee 200g", "COF-200", 500m, 300m, 10m);
        var cashRepo = new CashSessionRepository(_factory);
        var sessionId = await cashRepo.OpenSessionAsync("TERM-01", adminId, Money.ToMinorUnits(1000m));

        var saleDate = new DateTime(2026, 12, 28, 10, 0, 0);
        var cart = new CartService();
        cart.AddProduct(product, Quantity.ToMilliUnits(2)); // 1000.00
        var checkout = await new CheckoutService(salesRepo).CompleteCheckoutAsync(
            cart,
            new[] { new CheckoutPaymentInput(PaymentMethod.Cash, Money.ToMinorUnits(1000m)) },
            adminId, "Admin User", idempotencyKey: "RET001-CASH-SALE", localNow: saleDate, cashSessionId: sessionId, printReceipt: false);

        // Expected cash before return = 1000 opening + 1000 sale = 2000
        Assert.Equal(Money.ToMinorUnits(2000m), await new CashSessionService(cashRepo).GetExpectedCashAsync(sessionId));

        var returnSvc = new SalesReturnService(salesRepo, invRepo);
        var returnId = await returnSvc.ProcessCustomerReturnAsync(
            checkout.Sale,
            checkout.Sale.Items[0],
            Quantity.ToMilliUnits(1),
            ItemInspectionStatus.Acceptable,
            "Changed mind",
            adminId,
            localDate: saleDate,
            refundMethod: PaymentMethod.Cash,
            cashSessionId: sessionId);

        Assert.True(returnId > 0);

        // Expected cash after 500 cash refund = 1500
        Assert.Equal(Money.ToMinorUnits(1500m), await new CashSessionService(cashRepo).GetExpectedCashAsync(sessionId));

        await using var conn = await _factory.OpenConnectionAsync();
        var refund = await conn.QuerySingleAsync<dynamic>(
            "SELECT Method, AmountMinor, CashSessionId FROM Refunds WHERE ReturnId = @Rid;",
            new { Rid = returnId });
        Assert.Equal((long)PaymentMethod.Cash, (long)refund.Method);
        Assert.Equal(Money.ToMinorUnits(500m), (long)refund.AmountMinor);
        Assert.Equal(sessionId, (long)refund.CashSessionId);

        var cashRefundMove = await conn.QuerySingleAsync<long>(
            "SELECT AmountMinor FROM CashMovements WHERE CashSessionId = @Sid AND MovementType = @Mt;",
            new { Sid = sessionId, Mt = (int)CashMovementType.CashRefund });
        Assert.Equal(-Money.ToMinorUnits(500m), cashRefundMove);
    }

    [Fact]
    public async Task Ret001_CustomerReturn_CustomerCreditAndStoreCredit_UpdateBalancesAndLedger()
    {
        var (adminId, catId, unitId, prodRepo, invRepo, salesRepo) = await InitCoreAsync();
        var product = await CreateProductWithStockAsync(prodRepo, invRepo, catId, unitId, adminId, "Olive Oil", "OIL-1", 400m, 250m, 20m);
        var custRepo = new CustomerRepository(_factory);
        var custSvc = new CustomerService(custRepo);
        var custId = await custSvc.CreateCustomerAsync(new Customer
        {
            FullName = "Amal Silva",
            Phone = "0775551234",
            CreditLimitMinor = Money.ToMinorUnits(5000m)
        });

        var saleDate = new DateTime(2026, 12, 28, 11, 0, 0);
        var checkoutSvc = new CheckoutService(salesRepo);
        var returnSvc = new SalesReturnService(salesRepo, invRepo);

        // Sale A: 2 units on CustomerCredit (800.00), then collect 500.00 payment so outstanding = 300.00.
        // Returning 2 units (800.00) via CustomerCredit clears 300.00 outstanding AND credits 500.00 excess to StoreCreditBalanceMinor.
        var cartA = new CartService();
        cartA.AddProduct(product, Quantity.ToMilliUnits(2));
        var saleA = (await checkoutSvc.CompleteCheckoutAsync(
            cartA,
            new[] { new CheckoutPaymentInput(PaymentMethod.CustomerCredit, Money.ToMinorUnits(800m)) },
            adminId, "Admin User", idempotencyKey: "RET001-CC", localNow: saleDate, customerId: custId, printReceipt: false)).Sale;

        await custSvc.CollectCreditPaymentAsync(custId, Money.ToMinorUnits(500m), PaymentMethod.Cash, null, "Partial settle", adminId);
        Assert.Equal(Money.ToMinorUnits(300m), (await custRepo.GetByIdAsync(custId))!.OutstandingBalanceMinor);

        await returnSvc.ProcessCustomerReturnAsync(
            saleA, saleA.Items[0], Quantity.ToMilliUnits(2), ItemInspectionStatus.Acceptable,
            "Credit return with excess", adminId, localDate: saleDate, refundMethod: PaymentMethod.CustomerCredit);

        var custAfterA = (await custRepo.GetByIdAsync(custId))!;
        Assert.Equal(0L, custAfterA.OutstandingBalanceMinor);
        Assert.Equal(Money.ToMinorUnits(500m), custAfterA.StoreCreditBalanceMinor);

        var ledgerA = await custRepo.GetLedgerAsync(custId, 20);
        Assert.Contains(ledgerA, l => l.EntryType == CustomerLedgerEntryType.Adjustment && l.AmountMinor == -Money.ToMinorUnits(300m));
        Assert.Contains(ledgerA, l => l.EntryType == CustomerLedgerEntryType.StoreCreditIssued && l.AmountMinor == Money.ToMinorUnits(500m));

        // Sale B: 1 unit paid Cash (400.00), returned as StoreCredit -> StoreCreditBalanceMinor increments by 400.00 (500 -> 900)
        var cartB = new CartService();
        cartB.AddProduct(product, Quantity.ToMilliUnits(1));
        var saleB = (await checkoutSvc.CompleteCheckoutAsync(
            cartB,
            new[] { new CheckoutPaymentInput(PaymentMethod.Cash, Money.ToMinorUnits(400m)) },
            adminId, "Admin User", idempotencyKey: "RET001-SC", localNow: saleDate.AddMinutes(5), customerId: custId, printReceipt: false)).Sale;

        await returnSvc.ProcessCustomerReturnAsync(
            saleB, saleB.Items[0], Quantity.ToMilliUnits(1), ItemInspectionStatus.Acceptable,
            "Store credit issue", adminId, localDate: saleDate, refundMethod: PaymentMethod.StoreCredit);

        var custAfterB = (await custRepo.GetByIdAsync(custId))!;
        Assert.Equal(Money.ToMinorUnits(900m), custAfterB.StoreCreditBalanceMinor);
        var ledgerB = await custRepo.GetLedgerAsync(custId, 20);
        Assert.Contains(ledgerB, l => l.EntryType == CustomerLedgerEntryType.StoreCreditIssued && l.AmountMinor == Money.ToMinorUnits(400m));
    }

    // -------------------------------------------------------------------------
    // RET-002: Reject Returns on Voided Sales
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Ret002_VoidedSale_RejectsProcessCustomerReturnAndRecordReturnWithoutMutatingStockOrRefunds()
    {
        var (adminId, catId, unitId, prodRepo, invRepo, salesRepo) = await InitCoreAsync();
        var product = await CreateProductWithStockAsync(prodRepo, invRepo, catId, unitId, adminId, "Sugar 1kg", "SUG-V", 250m, 180m, 10m);
        var today = new DateTime(2026, 12, 28);

        var cashRepo = new CashSessionRepository(_factory);
        var sessionId = await cashRepo.OpenSessionAsync("TERM-01", adminId, Money.ToMinorUnits(500m));

        var cart = new CartService();
        cart.AddProduct(product, Quantity.ToMilliUnits(2));
        var sale = (await new CheckoutService(salesRepo).CompleteCheckoutAsync(
            cart,
            new[] { new CheckoutPaymentInput(PaymentMethod.Cash, Money.ToMinorUnits(500m)) },
            adminId, "Admin User", idempotencyKey: "RET002-VOID", localNow: today, cashSessionId: sessionId, printReceipt: false)).Sale;

        await salesRepo.VoidSaleAtomicAsync(sale.SaleId, "Mistake", adminId, today, cashSessionId: sessionId);
        var voidedSale = (await salesRepo.GetByIdAsync(sale.SaleId))!;
        Assert.Equal(SaleStatus.Voided, voidedSale.Status);
        var stockBefore = await invRepo.GetSellableStockMilliAsync(product.ProductId, today);

        var returnSvc = new SalesReturnService(salesRepo, invRepo);
        await Assert.ThrowsAsync<DomainException>(() =>
            returnSvc.ProcessCustomerReturnAsync(
                voidedSale, voidedSale.Items[0], Quantity.ToMilliUnits(1),
                ItemInspectionStatus.Acceptable, "Attempt on voided", adminId, localDate: today));

        // Also test SalesRepository.RecordReturnAsync directly
        await Assert.ThrowsAsync<DomainException>(() =>
            salesRepo.RecordReturnAsync(new ReturnRecord
            {
                ReturnNumber = "RET-VOID-DIRECT",
                ReturnType = ReturnType.Customer,
                SaleId = voidedSale.SaleId,
                ReturnDateLocal = today.ToString("yyyy-MM-dd"),
                CreatedByUserId = adminId,
                TotalRefundMinor = Money.ToMinorUnits(250m),
                RefundMethod = PaymentMethod.Cash,
                Items = new List<ReturnItem>
                {
                    new()
                    {
                        ProductId = product.ProductId,
                        SaleItemId = voidedSale.Items[0].SaleItemId,
                        QuantityMilli = Quantity.ToMilliUnits(1),
                        UnitAmountMinor = Money.ToMinorUnits(250m),
                        LineTotalMinor = Money.ToMinorUnits(250m),
                        InspectionStatus = ItemInspectionStatus.Acceptable
                    }
                }
            }));

        Assert.Equal(stockBefore, await invRepo.GetSellableStockMilliAsync(product.ProductId, today));
        await using var conn = await _factory.OpenConnectionAsync();
        Assert.Equal(0L, await conn.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM Returns WHERE SaleId = @Sid;", new { Sid = voidedSale.SaleId }));
        Assert.Equal(0L, await conn.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM Refunds WHERE SaleId = @Sid;", new { Sid = voidedSale.SaleId }));
    }

    // -------------------------------------------------------------------------
    // RPT-002: Report Accuracy (Return-Only Dates/Products, Rename, Cashier, Category, Split Cash)
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Rpt002_ReportsHandleReturnOnlyDates_ProductRenames_CashierReturns_UncategorizedBillDiscounts_AndMultiCashPayments()
    {
        var (adminId, catId, unitId, prodRepo, invRepo, salesRepo) = await InitCoreAsync();
        var rpRepo = new RolePermissionRepository(_factory);
        var roles = await rpRepo.GetRolesAsync();
        var ownerRole = Assert.Single(roles, r => r.Name == "Owner");
        await rpRepo.AssignUserRoleAsync(adminId, ownerRole.RoleId);
        var cashierRole = Assert.Single(roles, r => r.Name == "Cashier");
        var empSvc = new EmployeeService(new UserRepository(_factory), rpRepo, new Pbkdf2PasswordHasher(10_000));
        var cashier2Id = await empSvc.CreateEmployeeAsync("kasun", "Kasun Perera", "Pass!123", cashierRole.RoleId, null, null, null, 10m, adminId);

        var p1 = await CreateProductWithStockAsync(prodRepo, invRepo, catId, unitId, adminId, "Original Tea", "TEA-OLD", 1000m, 600m, 20m);
        var pUncat = await CreateProductWithStockAsync(prodRepo, invRepo, catId, unitId, adminId, "Mystery Item", "UNC-1", 500m, 200m, 20m);

        // Detach pUncat from Categories (LEFT JOIN Categories yields NULL -> 'Uncategorized')
        await using (var conn = await _factory.OpenConnectionAsync())
        {
            await conn.ExecuteAsync("PRAGMA foreign_keys = OFF; UPDATE Products SET CategoryId = 999999 WHERE ProductId = @Pid; PRAGMA foreign_keys = ON;", new { Pid = pUncat.ProductId });
        }

        var day1 = new DateTime(2026, 12, 20, 10, 0, 0);
        var day2 = new DateTime(2026, 12, 21, 10, 0, 0); // Return-only date (no sales on day2)
        var d1 = day1.ToString("yyyy-MM-dd");
        var d2 = day2.ToString("yyyy-MM-dd");

        var checkout = new CheckoutService(salesRepo);

        // Sale 1 on day1 by cashier2: p1 (1000) + pUncat (500) = 1500, 10% bill discount (-150 -> Total = 1350).
        // Multiple Cash Payments rows: Cash row #1 = 200 (smaller than change 300!), Cash row #2 = 1450 -> total tendered = 1650, ChangeMinor = 300.
        var c1 = new CartService();
        c1.AddProduct(p1, Quantity.ToMilliUnits(1));
        c1.AddProduct(pUncat, Quantity.ToMilliUnits(1));
        c1.SetBillDiscount(DiscountType.Percentage, 10m);
        var sale1 = (await checkout.CompleteCheckoutAsync(
            c1,
            new[]
            {
                new CheckoutPaymentInput(PaymentMethod.Cash, Money.ToMinorUnits(200m), "DRAWER-A"),
                new CheckoutPaymentInput(PaymentMethod.Cash, Money.ToMinorUnits(1450m), "DRAWER-B")
            },
            cashier2Id, "Kasun Perera", idempotencyKey: "RPT002-S1", localNow: day1, printReceipt: false)).Sale;
        Assert.Equal(Money.ToMinorUnits(300m), sale1.ChangeMinor);

        // Rename p1 AFTER sale1 to verify ProductSalesReport doesn't double-subtract returns due to GROUP BY ProductName/Sku
        p1.ProductName = "Renamed Premium Tea";
        p1.Sku = "TEA-NEW";
        await prodRepo.UpdateAsync(p1);

        // Return p1 on day2 (return-only date): prorated refund for p1 = 900.00, restocked COGS = 600.00
        var returnSvc = new SalesReturnService(salesRepo, invRepo);
        await returnSvc.ProcessCustomerReturnAsync(
            sale1, sale1.Items[0], Quantity.ToMilliUnits(1),
            ItemInspectionStatus.Acceptable, "Day2 return", adminId, localDate: day2, refundMethod: PaymentMethod.Cash);

        var reports = new ReportRepository(_factory);

        // 1. Daily sales report includes return-only day2 with negative NetSalesMinor = -900.00
        var dailyD2 = await reports.GetDailySalesReportAsync(d2, d2);
        var day2Row = Assert.Single(dailyD2);
        Assert.Equal(d2, day2Row.SaleDate);
        Assert.Equal(0, day2Row.Transactions);
        Assert.Equal(-Money.ToMinorUnits(900m), day2Row.NetSalesMinor);

        // 2. Product sales report on day2 (return-only window) includes p1 AND over d1..d2 nets p1 to 0 without double-subtraction
        var prodD2 = await reports.GetProductSalesReportAsync(d2, d2, p1.ProductId);
        var p1ReturnOnly = Assert.Single(prodD2);
        Assert.Equal(-Money.ToMinorUnits(900m), p1ReturnOnly.NetSalesMinor);

        var prodRange = await reports.GetProductSalesReportAsync(d1, d2, p1.ProductId);
        var p1Range = Assert.Single(prodRange);
        Assert.Equal(0L, p1Range.QuantitySoldMilli);
        Assert.Equal(0L, p1Range.NetSalesMinor);
        Assert.Equal(0L, p1Range.CogsMinor);

        // 3. Sales by cashier report attributes sale1's return & returned restocked COGS to cashier2
        var byCashier = await reports.GetSalesByCashierReportAsync(d1, d2);
        var kRow = Assert.Single(byCashier, r => r.UserId == cashier2Id);
        Assert.Equal(Money.ToMinorUnits(450m), kRow.NetSalesMinor); // 1350 - 900 = 450 (only pUncat net of 10% bill discount)
        Assert.Equal(Money.ToMinorUnits(200m), kRow.CogsMinor);     // (600 + 200) - 600 = 200

        // 4. Sales by category report includes 'Uncategorized' with accurate prorated bill discount (500 * 0.9 = 450)
        //    and subtracts category return on General (900 - 900 = 0)
        var byCat = await reports.GetSalesByCategoryReportAsync(d1, d2);
        var uncatRow = Assert.Single(byCat, c => c.CategoryName == "Uncategorized");
        Assert.Equal(Money.ToMinorUnits(450m), uncatRow.NetSalesMinor);
        var generalRow = Assert.Single(byCat, c => c.CategoryName == "General");
        Assert.Equal(0L, generalRow.NetSalesMinor);

        // 5. Payment report subtracts ChangeMinor (300) only ONCE across the 2 Cash payment rows: (200 + 1450) - 300 = 1350
        var payments = await reports.GetPaymentReportAsync(d1, d1, PaymentMethod.Cash);
        var cashPay = Assert.Single(payments);
        Assert.Equal(Money.ToMinorUnits(1350m), cashPay.TotalMinor);
    }

    // -------------------------------------------------------------------------
    // INV-002: Block Stock Transfer for Blocked, Expired, and Depleted Batches
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData(BatchStatus.Blocked)]
    [InlineData(BatchStatus.Expired)]
    [InlineData(BatchStatus.Depleted)]
    public async Task Inv002_TransferStock_RejectsBlockedExpiredOrDepletedBatches(BatchStatus nonTransferableStatus)
    {
        var (adminId, catId, unitId, prodRepo, invRepo, _) = await InitCoreAsync();
        var product = await CreateProductWithStockAsync(prodRepo, invRepo, catId, unitId, adminId, "Dairy Milk", "MLK-T", 300m, 200m, 10m);
        var stockCtrl = new StockControlRepository(_factory);
        var locations = await stockCtrl.GetLocationsAsync();
        var backroom = locations.First(l => l.Name.Contains("Backroom"));
        var batchId = Assert.Single(await invRepo.GetBatchesForProductAsync(product.ProductId, includeDepleted: true)).BatchId;

        await invRepo.UpdateBatchStatusAsync(batchId, nonTransferableStatus);

        await Assert.ThrowsAsync<DomainException>(() =>
            stockCtrl.TransferStockAsync(batchId, backroom.LocationId, Quantity.ToMilliUnits(2), "Attempt invalid transfer", adminId));
    }

    // -------------------------------------------------------------------------
    // PUR-001 & PUR-002: Negative Cost Validation, Partial Payment Rollup, Missing Account, GRN Void/Reversal
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Pur001_ReceiveGoodsRejectsNegativeCost_AndPaymentRollupTracksMultipleGrnsAndMissingAccount()
    {
        var (adminId, catId, unitId, prodRepo, invRepo, _) = await InitCoreAsync();
        var poRepo = new PurchasingRepository(_factory);
        var poSvc = new PurchasingService(poRepo);
        var supId = await invRepo.CreateSupplierAsync(new Supplier { Name = "Metro Wholesale" });
        var p = await CreateProductWithStockAsync(prodRepo, invRepo, catId, unitId, adminId, "Rice 5kg", "RIC-5", 1500m, 1100m, 1m);

        var poId = await poSvc.CreateDraftOrderAsync(
            new PurchaseOrder { ReferenceNumber = "PO-PUR001", SupplierId = supId },
            new[] { new PurchaseOrderItem { ProductId = p.ProductId, QuantityMilli = Quantity.ToMilliUnits(10), UnitCostMinor = Money.ToMinorUnits(1000m) } },
            adminId);
        await poSvc.ApproveOrderAsync(poId, adminId);
        var poLine = (await poSvc.GetOrderByIdAsync(poId))!.Items[0];

        // 1. Negative UnitCostMinor rejected with ValidationException
        await Assert.ThrowsAsync<ValidationException>(() =>
            poSvc.ReceiveGoodsAsync(
                poId, "INV-NEG",
                new[] { new GoodsReceiptItemInput(poLine.PurchaseItemId, p.ProductId, Quantity.ToMilliUnits(5), -100, "R-NEG", null) },
                adminId));

        // 2. Receive two partial GRNs (4 units = 4000, then 6 units = 6000 -> total PO = 10000)
        await poSvc.ReceiveGoodsAsync(
            poId, "INV-G1",
            new[] { new GoodsReceiptItemInput(poLine.PurchaseItemId, p.ProductId, Quantity.ToMilliUnits(4), Money.ToMinorUnits(1000m), "R-G1", null) },
            adminId);
        await poSvc.ReceiveGoodsAsync(
            poId, "INV-G2",
            new[] { new GoodsReceiptItemInput(poLine.PurchaseItemId, p.ProductId, Quantity.ToMilliUnits(6), Money.ToMinorUnits(1000m), "R-G2", null) },
            adminId);

        var invoices = (await poSvc.GetInvoicesAsync(supId)).OrderBy(i => i.InvoiceId).ToList();
        Assert.Equal(2, invoices.Count);

        // Pay first invoice in full -> PurchaseOrder.PaidAmountMinor = 4000, PaymentStatus = Partial
        await poSvc.RecordSupplierPaymentAsync(invoices[0].InvoiceId, Money.ToMinorUnits(4000m), PaymentMethod.Cash, null, "Pay G1", adminId);
        var poMid = (await poSvc.GetOrderByIdAsync(poId))!;
        Assert.Equal(Money.ToMinorUnits(4000m), poMid.PaidAmountMinor);
        Assert.Equal(SupplierPaymentStatus.Partial, poMid.PaymentStatus);

        // Pay second invoice in full -> PurchaseOrder.PaidAmountMinor = 10000, PaymentStatus = Paid
        await poSvc.RecordSupplierPaymentAsync(invoices[1].InvoiceId, Money.ToMinorUnits(6000m), PaymentMethod.BankTransfer, "TX-G2", "Pay G2", adminId);
        var poEnd = (await poSvc.GetOrderByIdAsync(poId))!;
        Assert.Equal(Money.ToMinorUnits(10000m), poEnd.PaidAmountMinor);
        Assert.Equal(SupplierPaymentStatus.Paid, poEnd.PaymentStatus);

        // 3. Missing active FinancialAccounts throws DomainException
        var po2Id = await poSvc.CreateDraftOrderAsync(
            new PurchaseOrder { ReferenceNumber = "PO-PUR001-B", SupplierId = supId },
            new[] { new PurchaseOrderItem { ProductId = p.ProductId, QuantityMilli = Quantity.ToMilliUnits(2), UnitCostMinor = Money.ToMinorUnits(1000m) } },
            adminId);
        await poSvc.ApproveOrderAsync(po2Id, adminId);
        var po2Line = (await poSvc.GetOrderByIdAsync(po2Id))!.Items[0];
        await poSvc.ReceiveGoodsAsync(
            po2Id, "INV-NOACCT",
            new[] { new GoodsReceiptItemInput(po2Line.PurchaseItemId, p.ProductId, Quantity.ToMilliUnits(2), Money.ToMinorUnits(1000m), "R-NA", null) },
            adminId);
        var invNoAcct = Assert.Single(await poSvc.GetInvoicesAsync(supId, unpaidOnly: true));

        await using (var conn = await _factory.OpenConnectionAsync())
        {
            await conn.ExecuteAsync("UPDATE FinancialAccounts SET IsActive = 0 WHERE AccountType = 1;");
        }

        await Assert.ThrowsAsync<DomainException>(() =>
            poSvc.RecordSupplierPaymentAsync(invNoAcct.InvoiceId, Money.ToMinorUnits(500m), PaymentMethod.Cash, null, "No cash acct", adminId));
    }

    [Fact]
    public async Task Pur002_ReverseGoodsReceipt_VoidsUntouchedGrn_AndRejectsAlreadyVoidedPaidOrConsumedGrn()
    {
        var (adminId, catId, unitId, prodRepo, invRepo, salesRepo) = await InitCoreAsync();
        var poSvc = new PurchasingService(new PurchasingRepository(_factory));
        var supId = await invRepo.CreateSupplierAsync(new Supplier { Name = "Ceylon Traders" });
        var pid = await prodRepo.CreateAsync(new Product
        {
            ProductName = "Pasta 500g",
            Sku = "PAS-5",
            CategoryId = catId,
            UnitId = unitId,
            CostPriceMinor = Money.ToMinorUnits(300m),
            SellingPriceMinor = Money.ToMinorUnits(450m)
        }, Array.Empty<string>());
        var p = (await prodRepo.GetByIdAsync(pid))!;

        var poId = await poSvc.CreateDraftOrderAsync(
            new PurchaseOrder { ReferenceNumber = "PO-PUR002", SupplierId = supId },
            new[] { new PurchaseOrderItem { ProductId = p.ProductId, QuantityMilli = Quantity.ToMilliUnits(10), UnitCostMinor = Money.ToMinorUnits(300m) } },
            adminId);
        await poSvc.ApproveOrderAsync(poId, adminId);
        var poLine = (await poSvc.GetOrderByIdAsync(poId))!.Items[0];

        // GRN 1: Receive 4 units, then reverse cleanly
        var grn1Id = await poSvc.ReceiveGoodsAsync(
            poId, "INV-REV-1",
            new[] { new GoodsReceiptItemInput(poLine.PurchaseItemId, p.ProductId, Quantity.ToMilliUnits(4), Money.ToMinorUnits(300m), "PAS-G1", null) },
            adminId);
        Assert.Equal(Quantity.ToMilliUnits(4), await invRepo.GetSellableStockMilliAsync(p.ProductId, DateTime.Today));

        await poSvc.ReverseGoodsReceiptAsync(grn1Id, "Wrong invoice", adminId);

        Assert.Equal(0L, await invRepo.GetSellableStockMilliAsync(p.ProductId, DateTime.Today));
        var poAfterVoid = (await poSvc.GetOrderByIdAsync(poId))!;
        Assert.Equal(PurchaseOrderStatus.Approved, poAfterVoid.Status);
        Assert.Equal(0L, poAfterVoid.Items[0].ReceivedQuantityMilli);

        await using (var conn = await _factory.OpenConnectionAsync())
        {
            Assert.Equal(2L, await conn.ExecuteScalarAsync<long>("SELECT Status FROM GoodsReceipts WHERE GoodsReceiptId = @Id;", new { Id = grn1Id }));
            var invStatus = await conn.QuerySingleAsync<dynamic>("SELECT TotalAmountMinor, Status FROM SupplierInvoices WHERE GoodsReceiptId = @Id;", new { Id = grn1Id });
            Assert.Equal(0L, (long)invStatus.TotalAmountMinor);
            Assert.Equal((long)SupplierPaymentStatus.Paid, (long)invStatus.Status); // voided/settled zeroed invoice
            var voidMove = await conn.QuerySingleAsync<long>(
                "SELECT QuantityChangeMilli FROM StockMovements WHERE ReferenceType = 'GrnVoid' AND ProductId = @Pid;",
                new { Pid = p.ProductId });
            Assert.Equal(-Quantity.ToMilliUnits(4), voidMove);
        }

        // Cannot reverse an already voided GRN
        await Assert.ThrowsAsync<DomainException>(() => poSvc.ReverseGoodsReceiptAsync(grn1Id, "Double void", adminId));

        // GRN 2: Receive 3 units and record payment -> reversal rejected
        var grn2Id = await poSvc.ReceiveGoodsAsync(
            poId, "INV-PAID-2",
            new[] { new GoodsReceiptItemInput(poLine.PurchaseItemId, p.ProductId, Quantity.ToMilliUnits(3), Money.ToMinorUnits(300m), "PAS-G2", null) },
            adminId);
        var inv2 = (await poSvc.GetInvoicesAsync(supId, unpaidOnly: true)).Single(i => i.GoodsReceiptId == grn2Id);
        await poSvc.RecordSupplierPaymentAsync(inv2.InvoiceId, Money.ToMinorUnits(100m), PaymentMethod.Cash, null, "Partial pay", adminId);

        await Assert.ThrowsAsync<DomainException>(() => poSvc.ReverseGoodsReceiptAsync(grn2Id, "Paid GRN", adminId));

        // GRN 3: Receive 3 units, sell 1 unit -> reversal rejected because batch stock was consumed
        var grn3Id = await poSvc.ReceiveGoodsAsync(
            poId, "INV-USED-3",
            new[] { new GoodsReceiptItemInput(poLine.PurchaseItemId, p.ProductId, Quantity.ToMilliUnits(3), Money.ToMinorUnits(300m), "PAS-G3", null) },
            adminId);

        // Consume all of G2 (3) + 1 of G3 (total 4 units) so G3 is partially consumed
        var cart = new CartService();
        cart.AddProduct(p, Quantity.ToMilliUnits(4));
        await new CheckoutService(salesRepo).CompleteCheckoutAsync(
            cart,
            new[] { new CheckoutPaymentInput(PaymentMethod.Cash, Money.ToMinorUnits(1800m)) },
            adminId, "Admin User", idempotencyKey: "PUR002-CONSUME", localNow: DateTime.Today, printReceipt: false);

        await Assert.ThrowsAsync<DomainException>(() => poSvc.ReverseGoodsReceiptAsync(grn3Id, "Consumed GRN", adminId));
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
