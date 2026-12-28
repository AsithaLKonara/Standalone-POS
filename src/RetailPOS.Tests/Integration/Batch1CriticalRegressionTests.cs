using System.Net;
using System.Net.Sockets;
using System.Text;
using Dapper;
using RetailPOS.Application.Services;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.Exceptions;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Infrastructure.Database;
using RetailPOS.Infrastructure.External;
using RetailPOS.Infrastructure.Hardware;
using RetailPOS.Infrastructure.Repositories;
using RetailPOS.Infrastructure.Security;

namespace RetailPOS.Tests.Integration;

public sealed class Batch1CriticalRegressionTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;

    public Batch1CriticalRegressionTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"xonit_b1_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "retailpos.db"));
    }

    private async Task<(long AdminId, Product Product, InventoryRepository InvRepo, SalesRepository SalesRepo)> SeedCatalogAsync(
        decimal sellingPrice = 1000m,
        decimal costPrice = 600m,
        decimal initialQty = 20m)
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var auth = new AuthService(new UserRepository(_factory), new Pbkdf2PasswordHasher(10_000));
        var admin = await auth.CreateInitialAdminAsync("admin", "Admin User", "Pass123!");
        var catId = (await new CategoryRepository(_factory).GetAllAsync())[0].CategoryId;
        var unitId = (await new UnitRepository(_factory).GetAllAsync()).First(u => u.Code == "PCS").UnitId;

        var prodRepo = new ProductRepository(_factory);
        var invRepo = new InventoryRepository(_factory);
        var salesRepo = new SalesRepository(_factory);

        var pid = await prodRepo.CreateAsync(new Product
        {
            ProductName = "Premium Coffee 500g",
            Sku = "COF-01",
            CategoryId = catId,
            UnitId = unitId,
            CostPriceMinor = Money.ToMinorUnits(costPrice),
            SellingPriceMinor = Money.ToMinorUnits(sellingPrice)
        }, Array.Empty<string>());

        await invRepo.ReceiveBatchAsync(new StockBatch
        {
            BatchNumber = "COF-B1",
            ProductId = pid,
            ReceivedQuantityMilli = Quantity.ToMilliUnits(initialQty),
            UnitCostMinor = Money.ToMinorUnits(costPrice),
            ExpiryDate = DateTime.Today.AddDays(90)
        }, admin.UserId);

        var product = (await prodRepo.GetByIdAsync(pid))!;
        return (admin.UserId, product, invRepo, salesRepo);
    }

    // -------------------------------------------------------------------------
    // PAY-001: Card Surcharge Persistence, Change Calculation, Drawer Netting, Receipt
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Pay001_SingleCardPaymentWithSurcharge_PersistsAndFormatsReceipt()
    {
        var (adminId, product, _, salesRepo) = await SeedCatalogAsync(sellingPrice: 1000m);
        var cart = new CartService();
        cart.AddProduct(product, Quantity.ToMilliUnits(1)); // Subtotal = 1000.00 (100_000 minor)

        var surchargeMinor = Money.ToMinorUnits(30m); // 3% = 30.00 (3_000 minor)
        var cardPaidMinor = Money.ToMinorUnits(1030m);

        var checkout = new CheckoutService(salesRepo);
        var result = await checkout.CompleteCheckoutAsync(
            cart,
            new[] { new CheckoutPaymentInput(PaymentMethod.Card, cardPaidMinor, "AUTH-991") },
            adminId,
            "Admin User",
            idempotencyKey: "PAY001-CARD-1",
            localNow: new DateTime(2026, 12, 28, 10, 30, 0),
            printReceipt: false,
            cardSurchargeMinor: surchargeMinor);

        Assert.Equal(surchargeMinor, result.Sale.CardSurchargeMinor);
        Assert.Equal(result.Sale.SubtotalMinor + surchargeMinor, result.Sale.TotalMinor);
        Assert.Equal(0L, result.Sale.ChangeMinor);

        // Verify DB round-trip
        var persisted = await salesRepo.GetByIdAsync(result.Sale.SaleId);
        Assert.NotNull(persisted);
        Assert.Equal(surchargeMinor, persisted!.CardSurchargeMinor);
        Assert.Equal(persisted.SubtotalMinor + surchargeMinor, persisted.TotalMinor);
        Assert.Equal(0L, persisted.ChangeMinor);

        // Verify receipt plain-text & ESC/POS bytes include Card Fee / Surcharge
        var plainText = EscPosReceiptFormatter.FormatPlainText(result.Receipt);
        Assert.Contains("Card Fee / Surcharge", plainText, StringComparison.Ordinal);
        Assert.Contains("+30.00", plainText, StringComparison.Ordinal);

        var escPosText = Encoding.ASCII.GetString(EscPosReceiptFormatter.BuildEscPosBytes(result.Receipt));
        Assert.Contains("Card Fee / Surcharge", escPosText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Pay001_SplitCashAndCardWithSurcharge_ComputesTrueChangeAndExactCashMovement()
    {
        var (adminId, product, _, salesRepo) = await SeedCatalogAsync(sellingPrice: 1000m);
        var cashRepo = new CashSessionRepository(_factory);
        var sessionId = await cashRepo.OpenSessionAsync("TERM-01", adminId, Money.ToMinorUnits(500m));

        var cart = new CartService();
        cart.AddProduct(product, Quantity.ToMilliUnits(1)); // Subtotal = 1000.00 (100_000)

        var surchargeMinor = Money.ToMinorUnits(25m); // +25.00 -> effectiveTotal = 1025.00 (102_500)
        var cardMinor = Money.ToMinorUnits(525m);
        var cashTenderedMinor = Money.ToMinorUnits(600m); // paidTotal = 1125.00 -> true change = 100.00 (10_000)

        var result = await new CheckoutService(salesRepo).CompleteCheckoutAsync(
            cart,
            new[]
            {
                new CheckoutPaymentInput(PaymentMethod.Card, cardMinor, "CARD-SPLIT"),
                new CheckoutPaymentInput(PaymentMethod.Cash, cashTenderedMinor)
            },
            adminId,
            "Admin User",
            idempotencyKey: "PAY001-SPLIT-1",
            localNow: new DateTime(2026, 12, 28, 11, 0, 0),
            cashSessionId: sessionId,
            printReceipt: false,
            cardSurchargeMinor: surchargeMinor);

        // True change = 1125 - (1000 + 25) = 100.00 (NOT 125.00)
        Assert.Equal(Money.ToMinorUnits(100m), result.Sale.ChangeMinor);
        Assert.Equal(Money.ToMinorUnits(1025m), result.Sale.TotalMinor);

        // CashMovements must record physical cash net of true change: 600 - 100 = 500.00 (NOT reduced by surcharge)
        await using var conn = await _factory.OpenConnectionAsync();
        var cashMovementTotal = await conn.ExecuteScalarAsync<long>(
            """
            SELECT COALESCE(SUM(AmountMinor), 0)
            FROM CashMovements
            WHERE CashSessionId = @Sid AND MovementType = @MoveType AND ReferenceId = @Ref;
            """,
            new
            {
                Sid = sessionId,
                MoveType = (int)CashMovementType.CashSale,
                Ref = result.Sale.ReceiptNumber
            });

        Assert.Equal(Money.ToMinorUnits(500m), cashMovementTotal);
    }

    [Fact]
    public async Task Pay001_NegativeCardSurcharge_ThrowsValidationException()
    {
        var (adminId, product, _, salesRepo) = await SeedCatalogAsync(sellingPrice: 500m);
        var cart = new CartService();
        cart.AddProduct(product, Quantity.ToMilliUnits(1));

        await Assert.ThrowsAsync<ValidationException>(() =>
            new CheckoutService(salesRepo).CompleteCheckoutAsync(
                cart,
                new[] { new CheckoutPaymentInput(PaymentMethod.Card, Money.ToMinorUnits(500m)) },
                adminId,
                "Admin User",
                printReceipt: false,
                cardSurchargeMinor: -1));
    }

    // -------------------------------------------------------------------------
    // INT-001: Gs1VerificationProvider sends APIKey header over real HTTP
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Int001_Gs1VerificationProvider_SendsApiKeyHeaderOverLoopbackHttp()
    {
        var port = GetFreeLoopbackPort();
        var prefix = $"http://127.0.0.1:{port}/gs1/";
        const string expectedApiKey = "gs1-live-test-key-42";

        using var listener = new HttpListener();
        listener.Prefixes.Add(prefix);
        listener.Start();

        string? capturedApiKey = null;
        string? capturedMethod = null;
        string? capturedRawUrl = null;

        var serverTask = Task.Run(async () =>
        {
            var ctx = await listener.GetContextAsync();
            capturedMethod = ctx.Request.HttpMethod;
            capturedRawUrl = ctx.Request.RawUrl;
            capturedApiKey = ctx.Request.Headers["APIKey"];

            const string payload = """
                {
                  "productDescription": "Ceylon Black Tea 250g",
                  "brandName": "XONIT Tea",
                  "licenseeName": "XONIT Exports Ltd",
                  "productImageUrl": "https://example.test/tea.png"
                }
                """;
            var bytes = Encoding.UTF8.GetBytes(payload);
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentType = "application/json";
            ctx.Response.ContentLength64 = bytes.Length;
            await ctx.Response.OutputStream.WriteAsync(bytes);
            ctx.Response.Close();
        });

        using var provider = new Gs1VerificationProvider($"http://127.0.0.1:{port}/gs1", expectedApiKey);
        var info = await provider.LookupAsync("4792024000018");
        await serverTask;

        Assert.Equal("GET", capturedMethod);
        Assert.Equal("/gs1/04792024000018", capturedRawUrl);
        Assert.Equal(expectedApiKey, capturedApiKey);

        Assert.NotNull(info);
        Assert.Equal("Ceylon Black Tea 250g", info!.ProductName);
        Assert.Equal("XONIT Tea", info.Brand);
        Assert.Equal("XONIT Exports Ltd", info.BrandOwner);
    }

    private static int GetFreeLoopbackPort()
    {
        using var tcp = new TcpListener(IPAddress.Loopback, 0);
        tcp.Start();
        return ((IPEndPoint)tcp.LocalEndpoint).Port;
    }

    // -------------------------------------------------------------------------
    // INV-001: Stock Count Lifecycle, Status Preservation, Optimistic Concurrency
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Inv001_UpsertCountItem_ThrowsDomainException_WhenStockCountIsNotOpen()
    {
        var (adminId, product, invRepo, _) = await SeedCatalogAsync(initialQty: 10m);
        var stockCtrl = new StockControlRepository(_factory);
        var locations = await stockCtrl.GetLocationsAsync();
        var batches = await invRepo.GetBatchesForProductAsync(product.ProductId, includeDepleted: false);
        var batchId = Assert.Single(batches).BatchId;

        var countId = await stockCtrl.CreateStockCountAsync(locations[0].LocationId, adminId, "Closed count test");
        await stockCtrl.UpsertCountItemAsync(countId, batchId, Quantity.ToMilliUnits(9), "Initial count");
        await stockCtrl.ReconcileStockCountAsync(countId, adminId);

        await Assert.ThrowsAsync<DomainException>(() =>
            stockCtrl.UpsertCountItemAsync(countId, batchId, Quantity.ToMilliUnits(8), "Post-reconcile edit"));
    }

    [Fact]
    public async Task Inv001_ReconcileStockCount_PreservesBlockedAndExpiredBatchStatuses()
    {
        var (adminId, product, invRepo, _) = await SeedCatalogAsync(initialQty: 10m);
        var stockCtrl = new StockControlRepository(_factory);
        var locations = await stockCtrl.GetLocationsAsync();

        var blockedBatchId = await invRepo.ReceiveBatchAsync(new StockBatch
        {
            BatchNumber = "COF-BLK",
            ProductId = product.ProductId,
            ReceivedQuantityMilli = Quantity.ToMilliUnits(10),
            UnitCostMinor = Money.ToMinorUnits(600m),
            ExpiryDate = DateTime.Today.AddDays(60)
        }, adminId);
        await invRepo.UpdateBatchStatusAsync(blockedBatchId, BatchStatus.Blocked);

        var expiredBatchId = await invRepo.ReceiveBatchAsync(new StockBatch
        {
            BatchNumber = "COF-EXP",
            ProductId = product.ProductId,
            ReceivedQuantityMilli = Quantity.ToMilliUnits(10),
            UnitCostMinor = Money.ToMinorUnits(600m),
            ExpiryDate = DateTime.Today.AddDays(-5)
        }, adminId);
        await invRepo.UpdateBatchStatusAsync(expiredBatchId, BatchStatus.Expired);

        var countId = await stockCtrl.CreateStockCountAsync(locations[0].LocationId, adminId, "Preserve status audit");
        await stockCtrl.UpsertCountItemAsync(countId, blockedBatchId, Quantity.ToMilliUnits(4), "Damaged hold");
        await stockCtrl.UpsertCountItemAsync(countId, expiredBatchId, Quantity.ToMilliUnits(3), "Expired hold");

        await stockCtrl.ReconcileStockCountAsync(countId, adminId);

        var blockedAfter = await invRepo.GetBatchByIdAsync(blockedBatchId);
        var expiredAfter = await invRepo.GetBatchByIdAsync(expiredBatchId);

        Assert.NotNull(blockedAfter);
        Assert.Equal(Quantity.ToMilliUnits(4), blockedAfter!.RemainingQuantityMilli);
        Assert.Equal(BatchStatus.Blocked, blockedAfter.Status);

        Assert.NotNull(expiredAfter);
        Assert.Equal(Quantity.ToMilliUnits(3), expiredAfter!.RemainingQuantityMilli);
        Assert.Equal(BatchStatus.Expired, expiredAfter.Status);
    }

    [Fact]
    public async Task Inv001_ReconcileStockCount_ThrowsDomainException_OnConcurrentQuantityChange()
    {
        var (adminId, product, invRepo, _) = await SeedCatalogAsync(initialQty: 10m);
        var stockCtrl = new StockControlRepository(_factory);
        var locations = await stockCtrl.GetLocationsAsync();
        var batchId = Assert.Single(await invRepo.GetBatchesForProductAsync(product.ProductId, includeDepleted: false)).BatchId;

        var countId = await stockCtrl.CreateStockCountAsync(locations[0].LocationId, adminId, "Concurrency test");
        await stockCtrl.UpsertCountItemAsync(countId, batchId, Quantity.ToMilliUnits(8), "Counted before concurrent sale");

        // Concurrent stock mutation after SystemQuantityMilli (10) was captured
        await invRepo.AdjustBatchQuantityAsync(batchId, -Quantity.ToMilliUnits(1), StockMovementType.DamagedGoods, "Concurrent write-off", adminId);

        await Assert.ThrowsAsync<DomainException>(() =>
            stockCtrl.ReconcileStockCountAsync(countId, adminId));

        // Ensure count stayed Open and remaining quantity stayed at 9 (not overwritten to 8)
        var countAfter = await stockCtrl.GetStockCountByIdAsync(countId);
        Assert.Equal(StockCountStatus.Open, countAfter!.Status);
        Assert.Equal(Quantity.ToMilliUnits(9), (await invRepo.GetBatchByIdAsync(batchId))!.RemainingQuantityMilli);
    }

    // -------------------------------------------------------------------------
    // RPT-001: Z-Report ClosedByUserId Attribution & Cash-Only Payment Report
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Rpt001_ZReportRecordsNonOneUserId_AndCashReportExcludesNonCashPayments()
    {
        var (adminId, product, _, salesRepo) = await SeedCatalogAsync(sellingPrice: 500m, initialQty: 50m);
        var userRepo = new UserRepository(_factory);
        var rpRepo = new RolePermissionRepository(_factory);
        var roles = await rpRepo.GetRolesAsync();
        var ownerRole = Assert.Single(roles, r => r.Name == "Owner");
        await rpRepo.AssignUserRoleAsync(adminId, ownerRole.RoleId);
        var managerRole = Assert.Single(roles, r => r.Name == "Manager");
        var empSvc = new EmployeeService(userRepo, rpRepo, new Pbkdf2PasswordHasher(10_000));
        var secondUserId = await empSvc.CreateEmployeeAsync(
            "supervisor",
            "Shift Supervisor",
            "SupPass!23",
            managerRole.RoleId,
            "0771112223",
            null,
            "Manager",
            0m,
            adminId);
        Assert.NotEqual(1L, secondUserId);

        var bizDate = new DateTime(2026, 12, 28, 14, 0, 0);
        var dateStr = bizDate.ToString("yyyy-MM-dd");
        var checkout = new CheckoutService(salesRepo);

        // Sale 1: Cash 1000 tendered on 800 sale? Use 2 items = 1000, tender 1200 -> net cash = 1000
        var c1 = new CartService();
        c1.AddProduct(product, Quantity.ToMilliUnits(2));
        await checkout.CompleteCheckoutAsync(
            c1,
            new[] { new CheckoutPaymentInput(PaymentMethod.Cash, Money.ToMinorUnits(1200m)) },
            secondUserId,
            "Shift Supervisor",
            idempotencyKey: "RPT001-CASH",
            localNow: bizDate,
            printReceipt: false);

        // Sale 2: Card 1500
        var c2 = new CartService();
        c2.AddProduct(product, Quantity.ToMilliUnits(3));
        await checkout.CompleteCheckoutAsync(
            c2,
            new[] { new CheckoutPaymentInput(PaymentMethod.Card, Money.ToMinorUnits(1500m), "CARD-1") },
            secondUserId,
            "Shift Supervisor",
            idempotencyKey: "RPT001-CARD",
            localNow: bizDate.AddMinutes(5),
            printReceipt: false);

        // Sale 3: BankTransfer 500
        var c3 = new CartService();
        c3.AddProduct(product, Quantity.ToMilliUnits(1));
        await checkout.CompleteCheckoutAsync(
            c3,
            new[] { new CheckoutPaymentInput(PaymentMethod.BankTransfer, Money.ToMinorUnits(500m), "BANK-1") },
            secondUserId,
            "Shift Supervisor",
            idempotencyKey: "RPT001-BANK",
            localNow: bizDate.AddMinutes(10),
            printReceipt: false);

        // Sale 4: CustomerCredit 500
        var custId = await new CustomerService(new CustomerRepository(_factory)).CreateCustomerAsync(new Customer
        {
            FullName = "Credit Buyer",
            Phone = "0770001112",
            CreditLimitMinor = Money.ToMinorUnits(5000m)
        });
        var c4 = new CartService();
        c4.AddProduct(product, Quantity.ToMilliUnits(1));
        await checkout.CompleteCheckoutAsync(
            c4,
            new[] { new CheckoutPaymentInput(PaymentMethod.CustomerCredit, Money.ToMinorUnits(500m)) },
            secondUserId,
            "Shift Supervisor",
            idempotencyKey: "RPT001-CREDIT",
            localNow: bizDate.AddMinutes(15),
            customerId: custId,
            printReceipt: false);

        // Verify ReportRepository.GetPaymentReportAsync(..., PaymentMethod.Cash) returns Cash-only net total (1000.00)
        var reports = new ReportRepository(_factory);
        var cashOnly = await reports.GetPaymentReportAsync(dateStr, dateStr, PaymentMethod.Cash);
        var cashRow = Assert.Single(cashOnly);
        Assert.Equal(PaymentMethod.Cash, cashRow.Method);
        Assert.Equal(Money.ToMinorUnits(1000m), cashRow.TotalMinor);

        // Verify ZReportRepository records non-1 ClosedByUserId
        var ejRepo = new ElectronicJournalRepository(_factory);
        var zRepo = new ZReportRepository(_factory, ejRepo);
        var z = await zRepo.CloseAndSaveZReportAsync(
            dateStr,
            "TERM-01",
            cashSessionId: null,
            userId: secondUserId,
            actualCashMinor: cashRow.TotalMinor,
            expectedCashMinor: cashRow.TotalMinor);

        await using var conn = await _factory.OpenConnectionAsync();
        var closedBy = await conn.ExecuteScalarAsync<long>(
            "SELECT ClosedByUserId FROM ZReports WHERE ZReportNumber = @No;",
            new { No = z.ZReportNumber });
        Assert.Equal(secondUserId, closedBy);

        var ejEntries = await ejRepo.GetRecentAsync(5);
        var zEntry = Assert.Single(ejEntries, e => e.EventType == "ZReport" && e.ReferenceNumber == z.ZReportNumber);
        Assert.Equal(secondUserId, zEntry.UserId);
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
