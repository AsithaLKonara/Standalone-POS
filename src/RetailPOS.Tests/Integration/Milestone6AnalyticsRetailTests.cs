using RetailPOS.Application.Services;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.Exceptions;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Infrastructure.Database;
using RetailPOS.Infrastructure.Repositories;
using RetailPOS.Infrastructure.Security;

namespace RetailPOS.Tests.Integration;

public sealed class Milestone6AnalyticsRetailTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;

    public Milestone6AnalyticsRetailTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"xonit_m6_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "retailpos.db"));
    }

    [Fact]
    public async Task Loyalty_Promotions_PriceHistory_AndUnits_WorkEndToEnd()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var units = await new UnitRepository(_factory).GetAllAsync();
        Assert.Contains(units, u => u.Code == "BOTTLE");
        Assert.Contains(units, u => u.Code == "PACK");
        Assert.Contains(units, u => u.Code == "DOZEN");

        var auth = new AuthService(new UserRepository(_factory), new Pbkdf2PasswordHasher(10_000));
        var admin = await auth.CreateInitialAdminAsync("admin", "Admin", "Pass123!");
        var catId = (await new CategoryRepository(_factory).GetAllAsync())[0].CategoryId;
        var unitId = units[0].UnitId;
        var pid = await new ProductRepository(_factory).CreateAsync(new Product
        {
            ProductName = "Juice Pack",
            Sku = "JUC-1",
            CategoryId = catId,
            UnitId = unitId,
            CostPriceMinor = 10000,
            SellingPriceMinor = 15000
        }, Array.Empty<string>());

        var custId = await new CustomerRepository(_factory).CreateAsync(new Customer { FullName = "Amal" });
        var adv = new AdvancedRetailRepository(_factory);

        // Loyalty earn + redeem + over-redeem guard
        Assert.Equal(120, await adv.AddLoyaltyPointsAsync(custId, 120, "Sale", "S1", "Earned"));
        Assert.Equal(70, await adv.AddLoyaltyPointsAsync(custId, -50, "Sale", "S2", "Redeemed"));
        await Assert.ThrowsAsync<DomainException>(() => adv.AddLoyaltyPointsAsync(custId, -100, "Sale", "S3", "Too many"));
        Assert.Equal(120, (await adv.GetLoyaltyBalanceAsync(custId)).LifetimePointsEarned);

        // Promotions pick best eligible discount
        var now = DateTime.UtcNow;
        await adv.CreatePromotionAsync("10% Weekend", DiscountType.Percentage, 10m, Money.ToMinorUnits(1000m), now.AddDays(-1), now.AddDays(1));
        await adv.CreatePromotionAsync("Rs 500 Off Big", DiscountType.FixedAmount, 500m, Money.ToMinorUnits(2000m), now.AddDays(-1), now.AddDays(1));
        await adv.CreatePromotionAsync("Expired 50%", DiscountType.Percentage, 50m, 0, now.AddDays(-10), now.AddDays(-5));

        var promos = await adv.GetPromotionsAsync();
        var (bestSmall, discSmall) = AdvancedRetailRepository.EvaluateBestBillPromotion(promos, Money.ToMinorUnits(1500m), now);
        Assert.Equal("10% Weekend", bestSmall!.Name);
        Assert.Equal(Money.ToMinorUnits(150m), discSmall);

        var (bestBig, discBig) = AdvancedRetailRepository.EvaluateBestBillPromotion(promos, Money.ToMinorUnits(2500m), now);
        Assert.Equal("Rs 500 Off Big", bestBig!.Name);
        Assert.Equal(Money.ToMinorUnits(500m), discBig);

        // Price history recording
        await adv.RecordPriceHistoryAsync(pid, 10000, 12000, 15000, 18000, admin.UserId, "Cost increase");
        var hist = await adv.GetPriceHistoryAsync(pid);
        Assert.Single(hist);
        Assert.Equal(18000, hist[0].NewSellingMinor);
    }

    [Fact]
    public async Task AnalyticsReports_AndCsvExport_ReturnExactResults()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var auth = new AuthService(new UserRepository(_factory), new Pbkdf2PasswordHasher(10_000));
        var admin = await auth.CreateInitialAdminAsync("admin", "Main Cashier", "Pass123!");
        var catId = (await new CategoryRepository(_factory).GetAllAsync())[0].CategoryId;
        var unitId = (await new UnitRepository(_factory).GetAllAsync())[0].UnitId;
        var prodRepo = new ProductRepository(_factory);
        var invRepo = new InventoryRepository(_factory);
        var salesRepo = new SalesRepository(_factory);
        var reports = new ReportRepository(_factory);

        var pSold = await prodRepo.CreateAsync(new Product { ProductName = "Fast Item", Sku = "F-1", CategoryId = catId, UnitId = unitId, SellingPriceMinor = 50000 }, Array.Empty<string>());
        var pDead = await prodRepo.CreateAsync(new Product { ProductName = "Slow Item", Sku = "S-1", CategoryId = catId, UnitId = unitId, SellingPriceMinor = 30000 }, Array.Empty<string>());

        await invRepo.ReceiveBatchAsync(new StockBatch { BatchNumber = "FB1", ProductId = pSold, ReceivedQuantityMilli = 5000, UnitCostMinor = 30000 }, admin.UserId);
        await invRepo.ReceiveBatchAsync(new StockBatch { BatchNumber = "SB1", ProductId = pDead, ReceivedQuantityMilli = 4000, UnitCostMinor = 20000 }, admin.UserId);

        var today = new DateTime(2026, 12, 20);
        var dateStr = today.ToString("yyyy-MM-dd");
        var cart = new CartService();
        cart.AddProduct((await prodRepo.GetByIdAsync(pSold))!, 2000);
        await new CheckoutService(salesRepo).CompleteCheckoutAsync(cart, new[] { new CheckoutPaymentInput(PaymentMethod.Cash, 100000) }, admin.UserId, "Main Cashier", localNow: today);

        // Cashier & Category reports
        var byCashier = Assert.Single(await reports.GetSalesByCashierReportAsync(dateStr, dateStr));
        Assert.Equal("Main Cashier", byCashier.CashierName);
        Assert.Equal(100000, byCashier.NetSalesMinor);
        Assert.Equal(40000, byCashier.GrossProfitMinor);

        var byCat = Assert.Single(await reports.GetSalesByCategoryReportAsync(dateStr, dateStr));
        Assert.Equal(100000, byCat.NetSalesMinor);

        // Dead stock detects ONLY Slow Item (value = 4 * 200 = 800)
        var dead = Assert.Single(await reports.GetDeadStockReportAsync(dateStr, dateStr, today));
        Assert.Equal("S-1", dead.Sku);
        Assert.Equal(80000, dead.StockValueMinor);

        // Inventory valuation sums Fast (3 * 300 = 900) + Slow (4 * 200 = 800) = 1700
        var valuation = await reports.GetInventoryValuationAsync(today);
        Assert.Equal(170000, valuation.Sum(v => v.TotalValueMinor));

        // RFC-4180 CSV escaping
        var csv = CsvExportService.BuildCsv(new[] { "Name", "Notes" }, new[] { new[] { "Tea, \"Gold\"", "Line1\nLine2" } });
        Assert.Contains("\"Tea, \"\"Gold\"\"\"", csv);
        Assert.Contains("\"Line1\nLine2\"", csv);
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
