namespace RetailPOS.Core.Interfaces;

/// <summary>
/// Product metadata retrieved from a public barcode database (e.g. Open Food Facts, GS1).
/// Intentionally excludes images to keep the POS lightweight on HDD / 4 GB RAM machines.
/// Prices, stock quantities, batch numbers, and expiry dates are always entered manually.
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
    string Source)
{
    /// <summary>
    /// Builds a clean supermarket display name without duplicating brand or package size.
    /// </summary>
    public string GetSuggestedDisplayName()
    {
        var name = (ProductName ?? string.Empty).Trim();
        var brand = (Brand ?? string.Empty).Trim();
        var size = (PackageSize ?? string.Empty).Trim();

        if (!string.IsNullOrEmpty(brand) && !name.Contains(brand, StringComparison.OrdinalIgnoreCase))
            name = string.IsNullOrEmpty(name) ? brand : $"{brand} {name}";

        if (!string.IsNullOrEmpty(size) && !name.Contains(size, StringComparison.OrdinalIgnoreCase))
            name = string.IsNullOrEmpty(name) ? size : $"{name} {size}";

        return name.Trim();
    }
}

public interface IExternalBarcodeLookupService
{
    /// <summary>
    /// Attempts an optional online lookup for an unknown GTIN/barcode.
    /// Must return null (never throw) when offline, timed out, or not found.
    /// </summary>
    Task<ExternalProductInfo?> LookupAsync(string barcode, CancellationToken cancellationToken = default);
}
