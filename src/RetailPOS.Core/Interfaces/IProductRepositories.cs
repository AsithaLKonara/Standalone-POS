using RetailPOS.Core.DTOs;
using RetailPOS.Core.Entities;

namespace RetailPOS.Core.Interfaces;

public interface IProductRepository
{
    Task<Product?> GetByIdAsync(long productId, CancellationToken cancellationToken = default);
    Task<Product?> GetBySkuAsync(string sku, CancellationToken cancellationToken = default);
    Task<Product?> GetByBarcodeAsync(string barcode, CancellationToken cancellationToken = default);
    Task<PagedResult<Product>> SearchAsync(ProductSearchQuery query, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Product>> GetAllForExportAsync(bool includeInactive = false, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Product>> SearchAllForPickerAsync(string? searchText = null, bool missingBarcodeOnly = false, bool includeInactive = false, CancellationToken cancellationToken = default);
    Task<int> BulkImportProductsAsync(IReadOnlyList<Product> products, IReadOnlyList<string>? newCategoryNames = null, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ProductBarcode>> GetBarcodesAsync(long productId, CancellationToken cancellationToken = default);
    Task<long> CreateAsync(Product product, IReadOnlyList<string> additionalBarcodes, CancellationToken cancellationToken = default);
    Task UpdateAsync(Product product, CancellationToken cancellationToken = default);
    Task AddBarcodeAsync(long productId, string barcode, bool isPrimary = false, CancellationToken cancellationToken = default);
    Task SetPrimaryBarcodeAsync(long productId, string barcode, CancellationToken cancellationToken = default);
    Task RemoveBarcodeAsync(long barcodeId, CancellationToken cancellationToken = default);
    Task SetActiveAsync(long productId, bool isActive, CancellationToken cancellationToken = default);
    Task<bool> SkuExistsAsync(string sku, long? excludeProductId = null, CancellationToken cancellationToken = default);
    Task<bool> BarcodeExistsAsync(string barcode, long? excludeProductId = null, CancellationToken cancellationToken = default);
}

public interface ICategoryRepository
{
    Task<IReadOnlyList<Category>> GetAllAsync(bool includeInactive = false, CancellationToken cancellationToken = default);
    Task<Category?> GetByIdAsync(long categoryId, CancellationToken cancellationToken = default);
    Task<long> CreateAsync(Category category, CancellationToken cancellationToken = default);
    Task UpdateAsync(Category category, CancellationToken cancellationToken = default);
}

public interface IUnitRepository
{
    Task<IReadOnlyList<Unit>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<Unit?> GetByIdAsync(long unitId, CancellationToken cancellationToken = default);
    Task<long> CreateAsync(Unit unit, CancellationToken cancellationToken = default);
}
