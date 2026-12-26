using System.Net.Http.Headers;
using System.Text.Json;
using RetailPOS.Core.Interfaces;

namespace RetailPOS.Infrastructure.External;

/// <summary>
/// Offline-safe Open Food Facts API v3 barcode lookup service.
/// Fetches only lightweight text fields (no images) with a short timeout so offline stores never hang.
/// </summary>
public sealed class OpenFoodFactsBarcodeLookupService : IExternalBarcodeLookupService, IDisposable
{
    public const string DefaultBaseUrl = "https://world.openfoodfacts.org/api/v3/product/";
    private const string RequestedFields = "product_name,brands,categories,quantity,manufacturing_places,origins,ingredients_text,allergens";

    private readonly HttpClient _http;
    private readonly bool _ownsClient;

    public OpenFoodFactsBarcodeLookupService(HttpClient? httpClient = null, TimeSpan? timeout = null)
    {
        if (httpClient is not null)
        {
            _http = httpClient;
            _ownsClient = false;
        }
        else
        {
            _http = new HttpClient
            {
                Timeout = timeout ?? TimeSpan.FromSeconds(4)
            };
            _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("XONIT-RetailPOS", "5.0"));
            _ownsClient = true;
        }
    }

    public static bool IsValidGtin(string? barcode)
    {
        if (string.IsNullOrWhiteSpace(barcode)) return false;
        var clean = barcode.Trim();
        return clean.Length is >= 8 and <= 14 && clean.All(char.IsAsciiDigit);
    }

    public async Task<ExternalProductInfo?> LookupAsync(string barcode, CancellationToken cancellationToken = default)
    {
        if (!IsValidGtin(barcode))
            return null;

        var cleanBarcode = barcode.Trim();
        var url = $"{DefaultBaseUrl}{cleanBarcode}.json?fields={RequestedFields}";

        try
        {
            using var response = await _http.GetAsync(url, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return null;

            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return ParseV3Response(cleanBarcode, json);
        }
        catch
        {
            // Offline, DNS failure, timeout, or API error -> degrade gracefully to manual entry
            return null;
        }
    }

    public static ExternalProductInfo? ParseV3Response(string barcode, string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            // Open Food Facts v3 returns status: "success" (or numeric 1 in legacy responses)
            if (root.TryGetProperty("status", out var statusProp))
            {
                var ok = statusProp.ValueKind switch
                {
                    JsonValueKind.String => string.Equals(statusProp.GetString(), "success", StringComparison.OrdinalIgnoreCase),
                    JsonValueKind.Number => statusProp.TryGetInt32(out var s) && s == 1,
                    _ => false
                };
                if (!ok) return null;
            }

            if (!root.TryGetProperty("product", out var p) || p.ValueKind != JsonValueKind.Object)
                return null;

            var name = GetTrimmed(p, "product_name");
            var brand = FirstToken(GetTrimmed(p, "brands"));
            var category = LastOrBestCategory(GetTrimmed(p, "categories"));
            var quantity = GetTrimmed(p, "quantity");
            var manufacturer = GetTrimmed(p, "manufacturing_places");
            var origin = GetTrimmed(p, "origins");
            var ingredients = GetTrimmed(p, "ingredients_text");
            var allergens = GetTrimmed(p, "allergens");

            if (string.IsNullOrWhiteSpace(name) && string.IsNullOrWhiteSpace(brand))
                return null;

            return new ExternalProductInfo(
                barcode.Trim(),
                name,
                brand,
                category,
                quantity,
                manufacturer,
                origin,
                ingredients,
                allergens,
                "Open Food Facts");
        }
        catch
        {
            return null;
        }
    }

    private static string? GetTrimmed(JsonElement obj, string property)
    {
        if (!obj.TryGetProperty(property, out var val) || val.ValueKind != JsonValueKind.String)
            return null;
        var s = val.GetString()?.Trim();
        return string.IsNullOrWhiteSpace(s) ? null : s;
    }

    private static string? FirstToken(string? commaSeparated)
    {
        if (string.IsNullOrWhiteSpace(commaSeparated)) return null;
        var first = commaSeparated.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        return string.IsNullOrWhiteSpace(first) ? null : first;
    }

    private static string? LastOrBestCategory(string? commaSeparated)
    {
        if (string.IsNullOrWhiteSpace(commaSeparated)) return null;
        var parts = commaSeparated.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => s.StartsWith("en:", StringComparison.OrdinalIgnoreCase) ? s[3..] : s)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .ToList();
        return parts.FirstOrDefault();
    }

    public void Dispose()
    {
        if (_ownsClient)
            _http.Dispose();
    }
}
