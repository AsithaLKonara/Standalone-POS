using System.Diagnostics;
using Dapper;
using RetailPOS.Core.DTOs;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.Exceptions;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Infrastructure.Database;
using RetailPOS.Infrastructure.Repositories;
using RetailPOS.Infrastructure.Security;
using RetailPOS.Application.Services;

namespace RetailPOS.Tests.Performance;

public sealed class CatalogBenchmarkTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;

    public CatalogBenchmarkTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"xonit_perf_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "retailpos.db"));
    }

    [Fact]
    public async Task LargeCatalog_50000Products_BarcodeLookupAndSearchMeetTargets()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var catId = (await new CategoryRepository(_factory).GetAllAsync())[0].CategoryId;
        var unitId = (await new UnitRepository(_factory).GetAllAsync())[0].UnitId;
        var now = DateTime.UtcNow.ToString("O");

        // Bulk insert 50,000 products + barcodes in a single transaction
        const int productCount = 50_000;
        await using (var conn = await _factory.OpenConnectionAsync())
        await using (var tx = await conn.BeginTransactionAsync())
        {
            for (var i = 1; i <= productCount; i++)
            {
                var sku = $"SKU-{i:D6}";
                var barcode = $"479{i:D10}";
                var pid = await conn.ExecuteScalarAsync<long>(
                    """
                    INSERT INTO Products (ProductName, Sku, PrimaryBarcode, CategoryId, UnitId, CostPriceMinor, SellingPriceMinor, ReorderLevelMilli, IsActive, CreatedAtUtc, UpdatedAtUtc)
                    VALUES (@Name, @Sku, @Barcode, @CatId, @UnitId, 10000, 12500, 5000, 1, @Now, @Now);
                    SELECT last_insert_rowid();
                    """,
                    new { Name = $"Sample Product {i:D6}", Sku = sku, Barcode = barcode, CatId = catId, UnitId = unitId, Now = now },
                    transaction: tx);

                await conn.ExecuteAsync(
                    "INSERT INTO Barcodes (ProductId, Barcode, IsPrimary, CreatedAtUtc) VALUES (@Pid, @Barcode, 1, @Now);",
                    new { Pid = pid, Barcode = barcode, Now = now },
                    transaction: tx);
            }
            await tx.CommitAsync();
        }

        var prodRepo = new ProductRepository(_factory);

        // Measure indexed barcode lookup (target < 200 ms)
        var sw = Stopwatch.StartNew();
        var found = await prodRepo.GetByBarcodeAsync("4790000049999");
        sw.Stop();
        Assert.NotNull(found);
        Assert.Equal("SKU-049999", found!.Sku);
        Assert.True(sw.ElapsedMilliseconds < 200, $"Barcode lookup took {sw.ElapsedMilliseconds} ms (target < 200 ms)");

        // Measure paginated search
        sw.Restart();
        var page = await prodRepo.SearchAsync(new ProductSearchQuery { SearchText = "4999", Page = 1, PageSize = 50 });
        sw.Stop();
        Assert.True(page.TotalCount >= 1);
        Assert.True(sw.ElapsedMilliseconds < 1000, $"Search took {sw.ElapsedMilliseconds} ms");
    }

    [Fact]
    public async Task AtomicCheckout_RollsBackCompletelyOnInsufficientStock()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var auth = new AuthService(new UserRepository(_factory), new Pbkdf2PasswordHasher(10_000));
        var admin = await auth.CreateInitialAdminAsync("admin", "Admin", "Pass123!");
        var catId = (await new CategoryRepository(_factory).GetAllAsync())[0].CategoryId;
        var unitId = (await new UnitRepository(_factory).GetAllAsync())[0].UnitId;
        var prodRepo = new ProductRepository(_factory);
        var invRepo = new InventoryRepository(_factory);
        var salesRepo = new SalesRepository(_factory);

        var p1 = await prodRepo.CreateAsync(new Product { ProductName = "In Stock Item", Sku = "OK-1", CategoryId = catId, UnitId = unitId, SellingPriceMinor = 10000 }, Array.Empty<string>());
        var p2 = await prodRepo.CreateAsync(new Product { ProductName = "Short Item", Sku = "NO-1", CategoryId = catId, UnitId = unitId, SellingPriceMinor = 10000 }, Array.Empty<string>());

        var b1 = await invRepo.ReceiveBatchAsync(new StockBatch { BatchNumber = "B1", ProductId = p1, ReceivedQuantityMilli = Quantity.ToMilliUnits(10), UnitCostMinor = 5000 }, admin.UserId);
        // p2 has ZERO stock

        var cart = new CartService();
        cart.AddProduct((await prodRepo.GetByIdAsync(p1))!, Quantity.ToMilliUnits(2));
        cart.AddProduct((await prodRepo.GetByIdAsync(p2))!, Quantity.ToMilliUnits(1));

        await Assert.ThrowsAsync<InsufficientStockException>(() =>
            new CheckoutService(salesRepo).CompleteCheckoutAsync(
                cart,
                new[] { new CheckoutPaymentInput(PaymentMethod.Cash, Money.ToMinorUnits(300m)) },
                admin.UserId,
                "Admin"));

        // Verify rollback: p1 batch untouched & 0 sales committed
        Assert.Equal(Quantity.ToMilliUnits(10), (await invRepo.GetBatchByIdAsync(b1))!.RemainingQuantityMilli);
        Assert.Empty(await salesRepo.GetByDateRangeAsync("2000-01-01", "2099-12-31"));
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
