using RetailPOS.Application.Services;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Infrastructure.Database;
using RetailPOS.Infrastructure.Repositories;
using RetailPOS.Infrastructure.Security;

namespace RetailPOS.Tests.Integration;

public sealed class Milestone4FinanceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;

    public Milestone4FinanceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"xonit_m4_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "retailpos.db"));
    }

    [Fact]
    public async Task ProfitAndLoss_Cashbook_Expenses_Receivables_Payables_AndShiftReview_AreAccurate()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var auth = new AuthService(new UserRepository(_factory), new Pbkdf2PasswordHasher(10_000));
        var admin = await auth.CreateInitialAdminAsync("admin", "Owner", "Pass123!");
        var catId = (await new CategoryRepository(_factory).GetAllAsync())[0].CategoryId;
        var unitId = (await new UnitRepository(_factory).GetAllAsync())[0].UnitId;
        var prodRepo = new ProductRepository(_factory);
        var invRepo = new InventoryRepository(_factory);
        var salesRepo = new SalesRepository(_factory);
        var custSvc = new CustomerService(new CustomerRepository(_factory));
        var poSvc = new PurchasingService(new PurchasingRepository(_factory));
        var cashSvc = new CashSessionService(new CashSessionRepository(_factory));
        var finSvc = new FinanceService(new FinanceRepository(_factory));

        var today = new DateTime(2026, 11, 15);
        var dateStr = today.ToString("yyyy-MM-dd");

        var supId = await invRepo.CreateSupplierAsync(new Supplier { Name = "Mega Supply" });
        var pid = await prodRepo.CreateAsync(new Product
        {
            ProductName = "Coffee Jar",
            Sku = "COF-1",
            CategoryId = catId,
            UnitId = unitId,
            CostPriceMinor = Money.ToMinorUnits(600m),
            SellingPriceMinor = Money.ToMinorUnits(1000m)
        }, Array.Empty<string>());
        var product = (await prodRepo.GetByIdAsync(pid))!;

        // Create approved PO & receive 5 @ 600 = payable Rs. 3,000
        var poId = await poSvc.CreateDraftOrderAsync(
            new PurchaseOrder { ReferenceNumber = "PO-FIN-1", SupplierId = supId },
            new[] { new PurchaseOrderItem { ProductId = pid, QuantityMilli = Quantity.ToMilliUnits(5), UnitCostMinor = Money.ToMinorUnits(600m) } },
            admin.UserId);
        await poSvc.ApproveOrderAsync(poId, admin.UserId);
        var poLine = (await poSvc.GetOrderByIdAsync(poId))!.Items[0];
        await poSvc.ReceiveGoodsAsync(poId, "INV-FIN-1",
            new[] { new GoodsReceiptItemInput(poLine.PurchaseItemId, pid, Quantity.ToMilliUnits(5), Money.ToMinorUnits(600m), "C-B1", null) },
            admin.UserId);

        // Open shift with Rs. 2,000 float
        var sessionId = await cashSvc.OpenShiftAsync("TERM-01", admin.UserId, Money.ToMinorUnits(2000m));

        // Sell 2 Cash (2000, COGS 1200 -> GP 800) + 1 Credit to customer (1000, COGS 600 -> GP 400)
        var custId = await custSvc.CreateCustomerAsync(new Customer { FullName = "Sunil", CreditLimitMinor = Money.ToMinorUnits(5000m) });
        var c1 = new CartService();
        c1.AddProduct(product, Quantity.ToMilliUnits(2));
        await new CheckoutService(salesRepo).CompleteCheckoutAsync(c1, new[] { new CheckoutPaymentInput(PaymentMethod.Cash, Money.ToMinorUnits(2000m)) }, admin.UserId, "Owner", localNow: today, cashSessionId: sessionId);

        var c2 = new CartService();
        c2.AddProduct(product, Quantity.ToMilliUnits(1));
        await new CheckoutService(salesRepo).CompleteCheckoutAsync(c2, new[] { new CheckoutPaymentInput(PaymentMethod.CustomerCredit, Money.ToMinorUnits(1000m)) }, admin.UserId, "Owner", localNow: today, customerId: custId, cashSessionId: sessionId);

        // Record Rs. 300 Cash expense (reduces drawer) + Rs. 500 Bank expense (does NOT reduce drawer)
        var expCats = await finSvc.GetExpenseCategoriesAsync();
        Assert.True(expCats.Count >= 6);
        await finSvc.RecordExpenseAsync(new Expense { CategoryId = expCats[0].ExpenseCategoryId, Category = "Transport", Description = "Fuel", AmountMinor = Money.ToMinorUnits(300m), ExpenseDateLocal = dateStr, PaymentMethod = PaymentMethod.Cash, CreatedByUserId = admin.UserId }, sessionId);
        await finSvc.RecordExpenseAsync(new Expense { CategoryId = expCats[0].ExpenseCategoryId, Category = "Electricity", Description = "CEB Bill", AmountMinor = Money.ToMinorUnits(500m), ExpenseDateLocal = dateStr, PaymentMethod = PaymentMethod.BankTransfer, CreatedByUserId = admin.UserId }, sessionId);

        // Verify expected cash in drawer: 2000 float + 2000 cash sale - 300 cash expense = 3700
        Assert.Equal(Money.ToMinorUnits(3700m), await cashSvc.GetExpectedCashAsync(sessionId));

        // Verify Finance Overview invariants
        var overview = await finSvc.GetFinanceOverviewAsync();
        Assert.Equal(Money.ToMinorUnits(3700m), overview.CashBalanceMinor);
        Assert.Equal(Money.ToMinorUnits(-500m), overview.BankBalanceMinor);
        Assert.Equal(Money.ToMinorUnits(1000m), overview.TotalReceivablesMinor);
        Assert.Equal(Money.ToMinorUnits(3000m), overview.TotalPayablesMinor);

        // Verify Profit & Loss invariant:
        // Net Sales = 3000, COGS = 1800, Gross Profit = 1200, Expenses = 800 -> Net Operating Profit = 400
        var pl = await finSvc.GetProfitAndLossAsync(dateStr, dateStr);
        Assert.Equal(Money.ToMinorUnits(3000m), pl.NetSalesMinor);
        Assert.Equal(Money.ToMinorUnits(1800m), pl.CogsMinor);
        Assert.Equal(Money.ToMinorUnits(1200m), pl.GrossProfitMinor);
        Assert.Equal(Money.ToMinorUnits(800m), pl.OperatingExpensesMinor);
        Assert.Equal(Money.ToMinorUnits(400m), pl.NetOperatingProfitMinor);

        // Close & Review shift
        await cashSvc.CloseShiftAsync(sessionId, Money.ToMinorUnits(3650m), "Short 50");
        await finSvc.ReviewCashSessionAsync(sessionId, admin.UserId, "Checked and approved");
        var sessions = await finSvc.GetCashSessionsAsync();
        Assert.Equal(CashSessionStatus.Reviewed, sessions[0].Status);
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
