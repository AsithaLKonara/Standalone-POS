using RetailPOS.Core.Enums;

namespace RetailPOS.Core.Interfaces;

/// <summary>
/// Result of analyzing a raw barcode string before hitting local DB or external providers.
/// Note: GS1 prefixes are NEVER interpreted as manufacturing country.
/// </summary>
public sealed record BarcodeAnalysis(
    string RawInput,
    string LookupBarcode,
    string? NormalizedGtin14,
    BarcodeFormat Format,
    BarcodeKind Kind,
    bool? IsCheckDigitValid,
    bool IsExternalLookupEligible,
    string? BatchOrLot,
    DateTime? ExpiryDate,
    string? SerialNumber,
    decimal? EncodedWeightKg,
    decimal? EncodedPrice,
    string Summary);

/// <summary>
/// Expanded product metadata retrieved from one or more public barcode databases.
/// All metadata fields except Barcode/Source are optional/nullable.
/// </summary>
public sealed record ExternalProductInfo(
    string Barcode,
    string? ProductName,
    string? Brand,
    string? Category,
    string? PackageSize,
    string? Manufacturer,
    string? CountryOfOrigin,
    string? Ingredients,
    string? Allergens,
    string Source,
    string? ProviderProductId = null,
    string? GenericName = null,
    string? BrandOwner = null,
    string? Gtin14 = null,
    string? Variant = null,
    string? PackagingType = null,
    string? CountriesSold = null,
    string? Description = null,
    string? NutritionJson = null,
    string? StorageInstructions = null,
    string? ImageUrl = null,
    string? AttributionText = null,
    IReadOnlyDictionary<string, string>? FieldProvenance = null,
    string? RawMetadataJson = null)
{
    /// <summary>
    /// Builds a clean supermarket display name without duplicating brand or package size.
    /// </summary>
    public string GetSuggestedDisplayName()
    {
        var name = (ProductName ?? GenericName ?? string.Empty).Trim();
        var brand = (Brand ?? string.Empty).Trim();
        var size = (PackageSize ?? string.Empty).Trim();

        if (!string.IsNullOrEmpty(brand) && !name.Contains(brand, StringComparison.OrdinalIgnoreCase))
            name = string.IsNullOrEmpty(name) ? brand : $"{brand} {name}";

        if (!string.IsNullOrEmpty(size) && !name.Contains(size, StringComparison.OrdinalIgnoreCase))
            name = string.IsNullOrEmpty(name) ? size : $"{name} {size}";

        return name.Trim();
    }
}

public sealed record BarcodeLookupResult(
    BarcodeAnalysis Analysis,
    ExternalProductInfo? Product,
    bool FromCache,
    string? StatusMessage,
    IReadOnlyList<string> ProvidersQueried,
    IReadOnlyList<string> Attributions);

/// <summary>
/// Contract for a single external barcode metadata provider (Open Food Facts, Open Products Facts,
/// Open Beauty Facts, Open Pet Food Facts, Verified by GS1, or future XONIT Cloud Catalog).
/// </summary>
public interface IBarcodeLookupProvider
{
    string Name { get; }
    int Priority { get; }
    string AttributionText { get; }
    bool IsEnabled { get; }
    bool CanHandle(BarcodeAnalysis analysis);
    Task<ExternalProductInfo?> LookupAsync(string barcode, CancellationToken cancellationToken = default);
}

public interface IExternalBarcodeLookupService
{
    /// <summary>
    /// Attempts an optional online lookup for an unknown GTIN/barcode.
    /// Must return null (never throw) when offline, timed out, or not found.
    /// </summary>
    Task<ExternalProductInfo?> LookupAsync(string barcode, CancellationToken cancellationToken = default);
}

public sealed record CachedBarcodeLookup(
    string Barcode,
    string? NormalizedGtin14,
    string Provider,
    BarcodeLookupCacheStatus Status,
    string? ResponseJson,
    DateTime RetrievedAtUtc,
    DateTime ExpiresAtUtc);

public sealed class ProductExternalMetadataRecord
{
    public long MetadataId { get; set; }
    public long ProductId { get; set; }
    public string Provider { get; set; } = string.Empty;
    public string? ProviderProductId { get; set; }
    public string? GenericName { get; set; }
    public string? Brand { get; set; }
    public string? BrandOwner { get; set; }
    public string? Variant { get; set; }
    public string? PackagingType { get; set; }
    public string? NetContent { get; set; }
    public string? CountryOfOrigin { get; set; }
    public string? CountriesSold { get; set; }
    public string? Description { get; set; }
    public string? Ingredients { get; set; }
    public string? Allergens { get; set; }
    public string? NutritionJson { get; set; }
    public string? StorageInstructions { get; set; }
    public string? ImageUrl { get; set; }
    public string? Manufacturer { get; set; }
    public string? FieldProvenanceJson { get; set; }
    public string? RawMetadataJson { get; set; }
    public string? AttributionText { get; set; }
    public bool IsManuallyLocked { get; set; }
    public DateTime RetrievedAtUtc { get; set; }
    public DateTime? LastVerifiedAtUtc { get; set; }
}

public interface IBarcodeIntelligenceRepository
{
    Task<CachedBarcodeLookup?> GetCacheAsync(string barcode, DateTime utcNow, CancellationToken cancellationToken = default);
    Task SaveCacheAsync(CachedBarcodeLookup entry, CancellationToken cancellationToken = default);
    Task<int> ClearExpiredCacheAsync(DateTime utcNow, CancellationToken cancellationToken = default);
    Task SaveExternalMetadataAsync(ProductExternalMetadataRecord record, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ProductExternalMetadataRecord>> GetExternalMetadataForProductAsync(long productId, CancellationToken cancellationToken = default);
    Task SetManualLockAsync(long productId, bool isLocked, CancellationToken cancellationToken = default);
}
