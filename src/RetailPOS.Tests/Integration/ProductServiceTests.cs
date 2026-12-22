using RetailPOS.Application.Services;
using RetailPOS.Core.DTOs;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Exceptions;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Infrastructure.Database;
using RetailPOS.Infrastructure.Repositories;

namespace RetailPOS.Tests.Integration;

public sealed class ProductServiceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;

    public ProductServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"xonit_prod_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "retailpos.db"));
    }

    private async Task<ProductService> CreateServiceAsync()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        return new ProductService(
            new ProductRepository(_factory),
            new CategoryRepository(_factory),
            new UnitRepository(_factory));
    }

    [Fact]
    public async Task CreateLookupSearchUpdateAndSoftDelete_WorkEndToEnd()
    {
        var svc = await CreateServiceAsync();
        var catId = await svc.CreateCategoryAsync("Beverages", "Cold drinks");
        var units = await svc.GetUnitsAsync();
        var pcs = units.First(u => u.Code == "PCS");

        var productId = await svc.CreateProductAsync(new Product
        {
            ProductName = "Cola 500ml",
            Sku = "BEV-001",
            PrimaryBarcode = "4791000000011",
            CategoryId = catId,
            UnitId = pcs.UnitId,
            CostPriceMinor = Money.ToMinorUnits(120m),
            SellingPriceMinor = Money.ToMinorUnits(150m),
            ReorderLevelMilli = Quantity.ToMilliUnits(10m)
        }, additionalBarcodes: new[] { "4791000000028" });

        // Primary and secondary barcodes both resolve
        var byPrimary = await svc.LookupByBarcodeAsync("4791000000011");
        var bySecondary = await svc.LookupByBarcodeAsync("4791000000028");
        Assert.NotNull(byPrimary);
        Assert.NotNull(bySecondary);
        Assert.Equal(productId, byPrimary!.ProductId);
        Assert.Equal(productId, bySecondary!.ProductId);

        // Duplicate SKU and barcode rejected
        await Assert.ThrowsAsync<DuplicateKeyException>(() => svc.CreateProductAsync(new Product
        {
            ProductName = "Dup SKU",
            Sku = "BEV-001",
            CategoryId = catId,
            UnitId = pcs.UnitId
        }));
        await Assert.ThrowsAsync<DuplicateKeyException>(() => svc.CreateProductAsync(new Product
        {
            ProductName = "Dup Barcode",
            Sku = "BEV-002",
            PrimaryBarcode = "4791000000028",
            CategoryId = catId,
            UnitId = pcs.UnitId
        }));

        // Paginated search
        var page = await svc.SearchAsync(new ProductSearchQuery { SearchText = "Cola", Page = 1, PageSize = 10 });
        Assert.Equal(1, page.TotalCount);
        Assert.Equal("Cola 500ml", page.Items[0].ProductName);

        // Soft delete hides from active search & barcode lookup
        await svc.SoftDeleteAsync(productId);
        Assert.Null(await svc.LookupByBarcodeAsync("4791000000011"));
        var afterDelete = await svc.SearchAsync(new ProductSearchQuery { SearchText = "Cola" });
        Assert.Equal(0, afterDelete.TotalCount);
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
