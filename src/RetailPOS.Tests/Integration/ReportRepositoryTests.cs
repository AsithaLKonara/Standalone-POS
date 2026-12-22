using RetailPOS.Application.Services;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Infrastructure.Database;
using RetailPOS.Infrastructure.Repositories;
using RetailPOS.Infrastructure.Security;

namespace RetailPOS.Tests.Integration;

public sealed class ReportRepositoryTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;

    public ReportRepositoryTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"xonit_rep_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "retailpos.db"));
    }

    [Fact]
    public async Task DashboardKpisAndReports_ComputeCanonicalGrossProfitAndLosses()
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

        var productId = await prodRepo.CreateAsync(new Product
        {
            ProductName = "Tea Pack",
            Sku = "TEA-01",
            CategoryId = catId,
            UnitId = unitId,
            CostPriceMinor = Money.ToMinorUnits(100m),
            SellingPriceMinor = Money.ToMinorUnits(150m),
            ReorderLevelMilli = Quantity.ToMilliUnits(5)
        }, Array.Empty<string>());

        var today = new DateTime(2026, 7, 1);
        var dateStr = today.ToString("yyyy-MM-dd");

        var batchId = await invRepo.ReceiveBatchAsync(new StockBatch
        {
            BatchNumber = "T-01",
            ProductId = productId,
            ReceivedQuantityMilli = Quantity.ToMilliUnits(10),
            UnitCostMinor = Money.ToMinorUnits(100m),
            ExpiryDate = today.AddDays(5) // critical
        }, admin.UserId);

        // Sell 6 units @ 150 = 900, COGS = 600 -> gross profit 300; remaining = 4 <= reorder 5
        var product = (await prodRepo.GetByIdAsync(productId))!;
        var cart = new CartService();
        cart.AddProduct(product, Quantity.ToMilliUnits(6));
        await new CheckoutService(salesRepo).CompleteCheckoutAsync(
            cart,
            new[] { new CheckoutPaymentInput(PaymentMethod.Cash, Money.ToMinorUnits(900m)) },
            admin.UserId,
            "Admin",
            localNow: today);

        // Record 1 damaged unit loss = 100
        await invRepo.AdjustBatchQuantityAsync(batchId, Quantity.ToMilliUnits(-1), StockMovementType.DamagedGoods, "Torn box", admin.UserId);

        var kpis = await reports.GetDashboardKpisAsync(dateStr, today);
        Assert.Equal(Money.ToMinorUnits(900m), kpis.RevenueMinor);
        Assert.Equal(1, kpis.TransactionCount);
        Assert.Equal(Money.ToMinorUnits(300m), kpis.GrossProfitMinor);
        Assert.Equal(1, kpis.LowStockCount);
        Assert.Equal(1, kpis.CriticalExpiryCount);

        var losses = await reports.GetLossReportAsync(DateTime.UtcNow.AddDays(-1), DateTime.UtcNow.AddDays(1));
        Assert.Single(losses);
        Assert.Equal(Money.ToMinorUnits(100m), losses[0].LossValueMinor);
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
