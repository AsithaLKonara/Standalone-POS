using RetailPOS.Application.Authorization;
using RetailPOS.Application.Services;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.Exceptions;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Infrastructure.Database;
using RetailPOS.Infrastructure.Repositories;
using RetailPOS.Infrastructure.Security;

namespace RetailPOS.Tests.Integration;

public sealed class Milestone2AdvancedPosTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;

    public Milestone2AdvancedPosTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"xonit_m2_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "retailpos.db"));
    }

    [Fact]
    public async Task Migrations002To004_AssignOwnerRole_AndSeedPermissions()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var userRepo = new UserRepository(_factory);
        var auth = new AuthService(userRepo, new Pbkdf2PasswordHasher(10_000));
        var admin = await auth.CreateInitialAdminAsync("admin", "Owner Admin", "Pass123!");

        var rpRepo = new RolePermissionRepository(_factory);
        var roles = await rpRepo.GetRolesAsync();
        Assert.Equal(6, roles.Count);

        var ownerRole = Assert.Single(roles, r => r.Name == "Owner");
        var cashierRole = Assert.Single(roles, r => r.Name == "Cashier");
        await rpRepo.AssignUserRoleAsync(admin.UserId, ownerRole.RoleId);

        var permSvc = new PermissionService(rpRepo);
        Assert.True(await permSvc.HasPermissionAsync(admin.UserId, PermissionKeys.UsersManage));
        Assert.True(await permSvc.HasPermissionAsync(admin.UserId, PermissionKeys.PosVoidSale));

        // Cashier cannot void sales or override prices
        var cashierPerms = await rpRepo.GetPermissionKeysForRoleAsync(cashierRole.RoleId);
        Assert.Contains(PermissionKeys.PosSell, cashierPerms);
        Assert.DoesNotContain(PermissionKeys.PosVoidSale, cashierPerms);
        Assert.DoesNotContain(PermissionKeys.PosPriceOverride, cashierPerms);
    }

    [Fact]
    public async Task CreditSale_EnforcesLimit_TracksLedger_AndCollectsPaymentWithoutAlteringSale()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var auth = new AuthService(new UserRepository(_factory), new Pbkdf2PasswordHasher(10_000));
        var admin = await auth.CreateInitialAdminAsync("admin", "Admin", "Pass123!");
        var catId = (await new CategoryRepository(_factory).GetAllAsync())[0].CategoryId;
        var unitId = (await new UnitRepository(_factory).GetAllAsync())[0].UnitId;
        var prodRepo = new ProductRepository(_factory);
        var invRepo = new InventoryRepository(_factory);
        var salesRepo = new SalesRepository(_factory);
        var custSvc = new CustomerService(new CustomerRepository(_factory));

        var pid = await prodRepo.CreateAsync(new Product
        {
            ProductName = "Bread Loaf",
            Sku = "BRD-1",
            CategoryId = catId,
            UnitId = unitId,
            SellingPriceMinor = Money.ToMinorUnits(500m)
        }, Array.Empty<string>());
        var product = (await prodRepo.GetByIdAsync(pid))!;

        var batchId = await invRepo.ReceiveBatchAsync(new StockBatch
        {
            BatchNumber = "B-BRD",
            ProductId = pid,
            ReceivedQuantityMilli = Quantity.ToMilliUnits(10),
            UnitCostMinor = Money.ToMinorUnits(300m)
        }, admin.UserId);

        var custId = await custSvc.CreateCustomerAsync(new Customer
        {
            FullName = "Nimal Perera",
            Phone = "0771234567",
            CreditLimitMinor = Money.ToMinorUnits(800m)
        });

        // 1. Over credit limit (1000 > 800) fails atomically and leaves stock untouched
        var overCart = new CartService();
        overCart.AddProduct(product, Quantity.ToMilliUnits(2));
        await Assert.ThrowsAsync<DomainException>(() =>
            new CheckoutService(salesRepo).CompleteCheckoutAsync(
                overCart,
                new[] { new CheckoutPaymentInput(PaymentMethod.CustomerCredit, Money.ToMinorUnits(1000m)) },
                admin.UserId,
                "Admin",
                customerId: custId));
        Assert.Equal(Quantity.ToMilliUnits(10), (await invRepo.GetBatchByIdAsync(batchId))!.RemainingQuantityMilli);

        // 2. Within limit (500 <= 800) succeeds
        var okCart = new CartService();
        okCart.AddProduct(product, Quantity.ToMilliUnits(1));
        var saleRes = await new CheckoutService(salesRepo).CompleteCheckoutAsync(
            okCart,
            new[] { new CheckoutPaymentInput(PaymentMethod.CustomerCredit, Money.ToMinorUnits(500m)) },
            admin.UserId,
            "Admin",
            customerId: custId);

        var afterSale = (await custSvc.GetByIdAsync(custId))!;
        Assert.Equal(Money.ToMinorUnits(500m), afterSale.OutstandingBalanceMinor);

        // 3. Collect partial payment (200) -> balance becomes 300, original sale unchanged
        await custSvc.CollectCreditPaymentAsync(custId, Money.ToMinorUnits(200m), PaymentMethod.Cash, null, "Partial", admin.UserId);
        Assert.Equal(Money.ToMinorUnits(300m), (await custSvc.GetByIdAsync(custId))!.OutstandingBalanceMinor);
        Assert.Equal(Money.ToMinorUnits(500m), (await salesRepo.GetByIdAsync(saleRes.Sale.SaleId))!.TotalMinor);
        Assert.Equal(2, (await custSvc.GetLedgerAsync(custId)).Count);
    }

    [Fact]
    public async Task CashSession_TracksOnlyCash_HandlesCashOut_AndCalculatesVarianceOnClose()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var auth = new AuthService(new UserRepository(_factory), new Pbkdf2PasswordHasher(10_000));
        var admin = await auth.CreateInitialAdminAsync("admin", "Admin", "Pass123!");
        var catId = (await new CategoryRepository(_factory).GetAllAsync())[0].CategoryId;
        var unitId = (await new UnitRepository(_factory).GetAllAsync())[0].UnitId;
        var prodRepo = new ProductRepository(_factory);
        var invRepo = new InventoryRepository(_factory);
        var salesRepo = new SalesRepository(_factory);
        var cashSvc = new CashSessionService(new CashSessionRepository(_factory));

        var pid = await prodRepo.CreateAsync(new Product
        {
            ProductName = "Milk 1L",
            Sku = "MLK-1",
            CategoryId = catId,
            UnitId = unitId,
            SellingPriceMinor = Money.ToMinorUnits(400m)
        }, Array.Empty<string>());
        var product = (await prodRepo.GetByIdAsync(pid))!;

        await invRepo.ReceiveBatchAsync(new StockBatch
        {
            BatchNumber = "M-01",
            ProductId = pid,
            ReceivedQuantityMilli = Quantity.ToMilliUnits(10),
            UnitCostMinor = Money.ToMinorUnits(250m)
        }, admin.UserId);

        // Opening float: Rs. 1,000
        var sessionId = await cashSvc.OpenShiftAsync("TERM-01", admin.UserId, Money.ToMinorUnits(1000m));

        // Cash sale Rs. 400 (tendered Rs. 500, change Rs. 100 -> drawer +400) + Card sale Rs. 400 (drawer +0)
        var cart = new CartService();
        cart.AddProduct(product, Quantity.ToMilliUnits(2)); // 800
        await new CheckoutService(salesRepo).CompleteCheckoutAsync(
            cart,
            new[]
            {
                new CheckoutPaymentInput(PaymentMethod.Cash, Money.ToMinorUnits(500m)),
                new CheckoutPaymentInput(PaymentMethod.Card, Money.ToMinorUnits(400m), "POS-123")
            },
            admin.UserId,
            "Admin",
            cashSessionId: sessionId);

        // Cash out Rs. 150 -> Expected = 1000 + 400 - 150 = 1250
        await cashSvc.RecordCashInOutAsync(sessionId, isCashIn: false, Money.ToMinorUnits(150m), "Courier fee", admin.UserId);
        Assert.Equal(Money.ToMinorUnits(1250m), await cashSvc.GetExpectedCashAsync(sessionId));

        // Close with actual Rs. 1200 -> variance -50
        var closed = await cashSvc.CloseShiftAsync(sessionId, Money.ToMinorUnits(1200m), "Short by Rs. 50");
        Assert.Equal(CashSessionStatus.Closed, closed.Status);
        Assert.Equal(Money.ToMinorUnits(-50m), closed.VarianceMinor);
    }

    [Fact]
    public async Task VoidSale_RestoresStock_ReversesCredit_AndExcludesFromReports()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var auth = new AuthService(new UserRepository(_factory), new Pbkdf2PasswordHasher(10_000));
        var admin = await auth.CreateInitialAdminAsync("admin", "Admin", "Pass123!");
        var catId = (await new CategoryRepository(_factory).GetAllAsync())[0].CategoryId;
        var unitId = (await new UnitRepository(_factory).GetAllAsync())[0].UnitId;
        var prodRepo = new ProductRepository(_factory);
        var invRepo = new InventoryRepository(_factory);
        var salesRepo = new SalesRepository(_factory);
        var reports = new ReportRepository(_factory);
        var custSvc = new CustomerService(new CustomerRepository(_factory));

        var pid = await prodRepo.CreateAsync(new Product
        {
            ProductName = "Cheese",
            Sku = "CHZ-1",
            CategoryId = catId,
            UnitId = unitId,
            SellingPriceMinor = Money.ToMinorUnits(700m)
        }, Array.Empty<string>());
        var product = (await prodRepo.GetByIdAsync(pid))!;

        var batchId = await invRepo.ReceiveBatchAsync(new StockBatch
        {
            BatchNumber = "CHZ-B1",
            ProductId = pid,
            ReceivedQuantityMilli = Quantity.ToMilliUnits(5),
            UnitCostMinor = Money.ToMinorUnits(500m)
        }, admin.UserId);

        var custId = await custSvc.CreateCustomerAsync(new Customer { FullName = "Kasun", CreditLimitMinor = Money.ToMinorUnits(5000m) });
        var today = new DateTime(2026, 10, 5);
        var dateStr = today.ToString("yyyy-MM-dd");

        var cart = new CartService();
        cart.AddProduct(product, Quantity.ToMilliUnits(2));
        var res = await new CheckoutService(salesRepo).CompleteCheckoutAsync(
            cart,
            new[] { new CheckoutPaymentInput(PaymentMethod.CustomerCredit, Money.ToMinorUnits(1400m)) },
            admin.UserId,
            "Admin",
            localNow: today,
            customerId: custId);

        Assert.Equal(Quantity.ToMilliUnits(3), (await invRepo.GetBatchByIdAsync(batchId))!.RemainingQuantityMilli);
        Assert.Equal(Money.ToMinorUnits(1400m), (await custSvc.GetByIdAsync(custId))!.OutstandingBalanceMinor);

        // Void sale -> restores batch to 5, credit balance to 0, excluded from KPIs/reports
        await salesRepo.VoidSaleAtomicAsync(res.Sale.SaleId, "Wrong customer", admin.UserId, today);
        Assert.Equal(SaleStatus.Voided, (await salesRepo.GetByIdAsync(res.Sale.SaleId))!.Status);
        Assert.Equal(Quantity.ToMilliUnits(5), (await invRepo.GetBatchByIdAsync(batchId))!.RemainingQuantityMilli);
        Assert.Equal(0L, (await custSvc.GetByIdAsync(custId))!.OutstandingBalanceMinor);

        var kpis = await reports.GetKpisForRangeAsync(dateStr, dateStr, today);
        Assert.Equal(0L, kpis.RevenueMinor);
        Assert.Equal(0, kpis.TransactionCount);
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
