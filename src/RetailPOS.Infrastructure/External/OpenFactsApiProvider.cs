using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using RetailPOS.Core.Interfaces;

namespace RetailPOS.Infrastructure.External;

/// <summary>
/// Shared Open* Facts API v3 provider (Open Food Facts, Open Products Facts,
/// Open Beauty Facts, Open Pet Food Facts). Requests lightweight text fields only
/// (stores ImageUrl without downloading images).
/// </summary>
public class OpenFactsApiProvider : IBarcodeLookupProvider, IDisposable
{
    public const string OdblAttribution = "Data © Open* Facts contributors, licensed under the Open Database License (ODbL).";

    private const string RequestedFields =
        "code,product_name,generic_name,brands,brand_owner,categories,quantity," +
        "packaging,manufacturing_places,origins,countries,ingredients_text," +
        "allergens,nutriments,conservation_conditions,image_front_small_url,image_url";

    private readonly string _baseUrl;
    private readonly HttpClient _http;
    private readonly bool _ownsClient;

    public string Name { get; }
    public int Priority { get; }
    public string AttributionText { get; }
    public bool IsEnabled { get; set; } = true;

    public OpenFactsApiProvider(
        string name,
        string baseUrl,
        int priority,
        HttpClient? httpClient = null,
        TimeSpan? timeout = null)
    {
        Name = name;
        _baseUrl = baseUrl.EndsWith('/') ? baseUrl : baseUrl + "/";
        Priority = priority;
        AttributionText = $"Data provided by {name} under the Open Database License (ODbL).";

        if (httpClient is not null)
        {
            _http = httpClient;
            _ownsClient = false;
        }
        else
        {
            _http = new HttpClient { Timeout = timeout ?? TimeSpan.FromSeconds(4) };
            _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("XONIT-RetailPOS", "5.1"));
            _ownsClient = true;
        }
    }

    public virtual bool CanHandle(BarcodeAnalysis analysis) =>
        IsEnabled && analysis.IsExternalLookupEligible;

    public async Task<ExternalProductInfo?> LookupAsync(string barcode, CancellationToken cancellationToken = default)
    {
        var clean = barcode.Trim();
        var url = $"{_baseUrl}{clean}.json?fields={RequestedFields}";

        using var response = await _http.GetAsync(url, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;

        if (response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500)
            throw new HttpRequestException($"Transient server error {(int)response.StatusCode} from {Name}.");

        if (!response.IsSuccessStatusCode)
            return null;

        var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return ParseExpandedV3Response(clean, json, Name, AttributionText);
    }

    public static ExternalProductInfo? ParseExpandedV3Response(
        string barcode,
        string json,
        string sourceName,
        string attribution)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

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

            var name = GetString(p, "product_name");
            var genericName = GetString(p, "generic_name");
            var brand = FirstToken(GetString(p, "brands"));
            var brandOwner = GetString(p, "brand_owner");
            var category = FirstCategory(GetString(p, "categories"));
            var quantity = GetString(p, "quantity");
            var packaging = GetString(p, "packaging");
            var manufacturer = GetString(p, "manufacturing_places");
            var origin = GetString(p, "origins");
            var countries = GetString(p, "countries");
            var ingredients = GetString(p, "ingredients_text");
            var allergens = GetString(p, "allergens");
            var storage = GetString(p, "conservation_conditions");
            var imageUrl = GetString(p, "image_front_small_url") ?? GetString(p, "image_url");
            var providerId = GetString(p, "code") ?? barcode;

            string? nutritionJson = null;
            if (p.TryGetProperty("nutriments", out var nutr) && nutr.ValueKind == JsonValueKind.Object)
                nutritionJson = nutr.GetRawText();

            if (string.IsNullOrWhiteSpace(name) && string.IsNullOrWhiteSpace(genericName) && string.IsNullOrWhiteSpace(brand))
                return null;

            var provenance = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            void Mark(string field, string? value)
            {
                if (!string.IsNullOrWhiteSpace(value))
                    provenance[field] = sourceName;
            }

            Mark("ProductName", name);
            Mark("GenericName", genericName);
            Mark("Brand", brand);
            Mark("BrandOwner", brandOwner);
            Mark("Category", category);
            Mark("PackageSize", quantity);
            Mark("PackagingType", packaging);
            Mark("Manufacturer", manufacturer);
            Mark("CountryOfOrigin", origin);
            Mark("CountriesSold", countries);
            Mark("Ingredients", ingredients);
            Mark("Allergens", allergens);
            Mark("NutritionJson", nutritionJson);
            Mark("StorageInstructions", storage);
            Mark("ImageUrl", imageUrl);

            return new ExternalProductInfo(
                Barcode: barcode.Trim(),
                ProductName: name,
                Brand: brand,
                Category: category,
                PackageSize: quantity,
                Manufacturer: manufacturer,
                CountryOfOrigin: origin,
                Ingredients: ingredients,
                Allergens: allergens,
                Source: sourceName,
                ProviderProductId: providerId,
                GenericName: genericName,
                BrandOwner: brandOwner,
                PackagingType: packaging,
                CountriesSold: countries,
                NutritionJson: nutritionJson,
                StorageInstructions: storage,
                ImageUrl: imageUrl,
                AttributionText: attribution,
                FieldProvenance: provenance,
                RawMetadataJson: json);
        }
        catch
        {
            return null;
        }
    }

    private static string? GetString(JsonElement obj, string prop)
    {
        if (!obj.TryGetProperty(prop, out var val) || val.ValueKind != JsonValueKind.String)
            return null;
        var s = val.GetString()?.Trim();
        return string.IsNullOrWhiteSpace(s) ? null : s;
    }

    private static string? FirstToken(string? csv)
    {
        if (string.IsNullOrWhiteSpace(csv)) return null;
        return csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
    }

    private static string? FirstCategory(string? csv)
    {
        if (string.IsNullOrWhiteSpace(csv)) return null;
        return csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => s.StartsWith("en:", StringComparison.OrdinalIgnoreCase) ? s[3..] : s)
            .FirstOrDefault(s => !string.IsNullOrWhiteSpace(s));
    }

    public void Dispose()
    {
        if (_ownsClient) _http.Dispose();
    }
}

public static class OpenFactsProviders
{
    public static OpenFactsApiProvider OpenFoodFacts(HttpClient? client = null, int priority = 10) =>
        new("Open Food Facts", "https://world.openfoodfacts.org/api/v3/product/", priority, client);

    public static OpenFactsApiProvider OpenProductsFacts(HttpClient? client = null, int priority = 20) =>
        new("Open Products Facts", "https://world.openproductsfacts.org/api/v3/product/", priority, client);

    public static OpenFactsApiProvider OpenBeautyFacts(HttpClient? client = null, int priority = 30) =>
        new("Open Beauty Facts", "https://world.openbeautyfacts.org/api/v3/product/", priority, client);

    public static OpenFactsApiProvider OpenPetFoodFacts(HttpClient? client = null, int priority = 40) =>
        new("Open Pet Food Facts", "https://world.openpetfoodfacts.org/api/v3/product/", priority, client);
}
