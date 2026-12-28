using RetailPOS.Core.DTOs;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Exceptions;
using RetailPOS.Core.Interfaces;

namespace RetailPOS.Application.Services;

public sealed class ProductService
{
    private readonly IProductRepository _products;
    private readonly ICategoryRepository _categories;
    private readonly IUnitRepository _units;

    public ProductService(IProductRepository products, ICategoryRepository categories, IUnitRepository units)
    {
        _products = products;
        _categories = categories;
        _units = units;
    }

    public Task<IReadOnlyList<Category>> GetCategoriesAsync(bool includeInactive = false, CancellationToken ct = default) =>
        _categories.GetAllAsync(includeInactive, ct);

    public Task<IReadOnlyList<Unit>> GetUnitsAsync(CancellationToken ct = default) =>
        _units.GetAllAsync(ct);

    public Task<Product?> LookupByBarcodeAsync(string barcode, CancellationToken ct = default) =>
        string.IsNullOrWhiteSpace(barcode) ? Task.FromResult<Product?>(null) : _products.GetByBarcodeAsync(barcode.Trim(), ct);

    public Task<PagedResult<Product>> SearchAsync(ProductSearchQuery query, CancellationToken ct = default) =>
        _products.SearchAsync(query, ct);

    public Task<IReadOnlyList<Product>> GetAllForExportAsync(bool includeInactive = false, CancellationToken ct = default) =>
        _products.GetAllForExportAsync(includeInactive, ct);

    public Task<IReadOnlyList<Product>> SearchAllForPickerAsync(
        string? searchText = null,
        bool missingBarcodeOnly = false,
        bool includeInactive = false,
        CancellationToken ct = default) =>
        _products.SearchAllForPickerAsync(searchText, missingBarcodeOnly, includeInactive, ct);

    public Task<int> BulkImportProductsAsync(
        IReadOnlyList<Product> products,
        IReadOnlyList<string>? newCategoryNames = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(products);
        return _products.BulkImportProductsAsync(products, newCategoryNames, ct);
    }

    public async Task<long> CreateCategoryAsync(string name, string? description = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ValidationException("Category name is required.");

        return await _categories.CreateAsync(new Category
        {
            Name = name.Trim(),
            Description = description?.Trim(),
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        }, ct).ConfigureAwait(false);
    }

    public async Task<long> CreateProductAsync(
        Product product,
        IReadOnlyList<string>? additionalBarcodes = null,
        CancellationToken ct = default)
    {
        await ValidateProductAsync(product, excludeProductId: null, ct).ConfigureAwait(false);

        product.ProductName = product.ProductName.Trim();
        product.Sku = product.Sku.Trim();
        product.PrimaryBarcode = string.IsNullOrWhiteSpace(product.PrimaryBarcode) ? null : product.PrimaryBarcode.Trim();

        if (!string.IsNullOrWhiteSpace(product.PrimaryBarcode)
            && await _products.BarcodeExistsAsync(product.PrimaryBarcode, null, ct).ConfigureAwait(false))
        {
            throw new DuplicateKeyException($"Barcode '{product.PrimaryBarcode}' is already assigned to another product.");
        }

        var extras = (additionalBarcodes ?? Array.Empty<string>())
            .Where(b => !string.IsNullOrWhiteSpace(b))
            .Select(b => b.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var code in extras)
        {
            if (await _products.BarcodeExistsAsync(code, null, ct).ConfigureAwait(false))
                throw new DuplicateKeyException($"Barcode '{code}' is already assigned to another product.");
        }

        return await _products.CreateAsync(product, extras, ct).ConfigureAwait(false);
    }

    public async Task UpdateProductAsync(Product product, CancellationToken ct = default)
    {
        if (product.ProductId <= 0)
            throw new ValidationException("Invalid product ID.");

        await ValidateProductAsync(product, product.ProductId, ct).ConfigureAwait(false);

        product.ProductName = product.ProductName.Trim();
        product.Sku = product.Sku.Trim();
        product.PrimaryBarcode = string.IsNullOrWhiteSpace(product.PrimaryBarcode) ? null : product.PrimaryBarcode.Trim();

        if (!string.IsNullOrWhiteSpace(product.PrimaryBarcode)
            && await _products.BarcodeExistsAsync(product.PrimaryBarcode, product.ProductId, ct).ConfigureAwait(false))
        {
            throw new DuplicateKeyException($"Barcode '{product.PrimaryBarcode}' is already assigned to another product.");
        }

        await _products.UpdateAsync(product, ct).ConfigureAwait(false);
    }

    public Task AddBarcodeAsync(long productId, string barcode, bool isPrimary = false, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(barcode))
            throw new ValidationException("Barcode cannot be empty.");
        return _products.AddBarcodeAsync(productId, barcode.Trim(), isPrimary, ct);
    }

    /// <summary>
    /// Generates a valid GS1 in-store EAN-13 barcode guaranteed not to collide with any existing
    /// barcode in ProductBarcodes.
    /// </summary>
    public async Task<string> GenerateUniqueInternalBarcodeAsync(string prefix = "200", CancellationToken ct = default)
    {
        for (var attempt = 0; attempt < 25; attempt++)
        {
            var candidate = Core.ValueObjects.InternalBarcodeGenerator.GenerateUniqueEan13(prefix);
            if (!await _products.BarcodeExistsAsync(candidate, null, ct).ConfigureAwait(false))
                return candidate;
        }
        throw new DomainException("Unable to generate a unique internal barcode after 25 attempts.");
    }

    /// <summary>
    /// Safely attaches a barcode as primary for a product: if already owned by the same product it
    /// promotes it to primary; if owned by another product it throws a clear DuplicateKeyException.
    /// </summary>
    public async Task SetPrimaryBarcodeSafeAsync(long productId, string barcode, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(barcode))
            throw new ValidationException("Barcode cannot be empty.");

        var clean = barcode.Trim();
        if (await _products.BarcodeExistsAsync(clean, productId, ct).ConfigureAwait(false))
            throw new DuplicateKeyException($"Barcode '{clean}' is already assigned to another product.");

        var existing = await _products.GetBarcodesAsync(productId, ct).ConfigureAwait(false);
        var match = existing.FirstOrDefault(b => string.Equals(b.Barcode, clean, StringComparison.OrdinalIgnoreCase));
        if (match is not null)
        {
            if (match.IsPrimary) return;
            await _products.RemoveBarcodeAsync(match.BarcodeId, ct).ConfigureAwait(false);
        }

        await _products.AddBarcodeAsync(productId, clean, isPrimary: true, ct).ConfigureAwait(false);
    }

    public Task SoftDeleteAsync(long productId, CancellationToken ct = default) =>
        _products.SetActiveAsync(productId, false, ct);

    private async Task ValidateProductAsync(Product product, long? excludeProductId, CancellationToken ct)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(product.ProductName))
            errors.Add("Product name is required.");
        if (string.IsNullOrWhiteSpace(product.Sku))
            errors.Add("SKU is required.");
        if (product.CostPriceMinor < 0)
            errors.Add("Cost price cannot be negative.");
        if (product.SellingPriceMinor < 0)
            errors.Add("Selling price cannot be negative.");
        if (product.ReorderLevelMilli < 0)
            errors.Add("Reorder level cannot be negative.");

        if (errors.Count > 0)
            throw new ValidationException(errors);

        if (await _products.SkuExistsAsync(product.Sku.Trim(), excludeProductId, ct).ConfigureAwait(false))
            throw new DuplicateKeyException($"SKU '{product.Sku.Trim()}' is already in use.");

        _ = await _categories.GetByIdAsync(product.CategoryId, ct).ConfigureAwait(false)
            ?? throw new EntityNotFoundException("Category", product.CategoryId);

        _ = await _units.GetByIdAsync(product.UnitId, ct).ConfigureAwait(false)
            ?? throw new EntityNotFoundException("Unit", product.UnitId);
    }
}
