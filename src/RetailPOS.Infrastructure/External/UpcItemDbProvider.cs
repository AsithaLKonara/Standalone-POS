using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using RetailPOS.Core.Interfaces;

namespace RetailPOS.Infrastructure.External;

/// <summary>
/// Non-food general retail barcode provider backed by UPCitemdb.
/// Supports both the free trial endpoint (~100 lookups/day, no key required)
/// and paid v1 endpoints when a user_key is configured in Settings.
/// </summary>
public sealed class UpcItemDbProvider : IBarcodeLookupProvider, IDisposable
{
    public const string TrialEndpointBase = "https://api.upcitemdb.com/prod/trial/lookup";
    public const string PaidEndpointBase = "https://api.upcitemdb.com/prod/v1/lookup";

    private readonly string? _userKey;
    private readonly HttpClient _http;
    private readonly bool _ownsClient;

    public string Name => "UPCitemdb";
    public int Priority { get; }
    public string AttributionText => "Product data provided by UPCitemdb.";
    public bool IsEnabled { get; set; }

    public UpcItemDbProvider(
        bool isEnabled = true,
        string? userKey = null,
        int priority = 50,
        HttpClient? httpClient = null,
        TimeSpan? timeout = null)
    {
        IsEnabled = isEnabled;
        _userKey = string.IsNullOrWhiteSpace(userKey) ? null : userKey.Trim();
        Priority = priority;

        if (httpClient is not null)
        {
            _http = httpClient;
            _ownsClient = false;
        }
        else
        {
            _http = new HttpClient { Timeout = timeout ?? TimeSpan.FromSeconds(5) };
            _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("XONIT-RetailPOS", "5.1"));
            _ownsClient = true;
        }
    }

    public bool CanHandle(BarcodeAnalysis analysis) =>
        IsEnabled && analysis.IsExternalLookupEligible;

    public async Task<ExternalProductInfo?> LookupAsync(string barcode, CancellationToken cancellationToken = default)
    {
        var clean = barcode.Trim();
        var baseUrl = _userKey is null ? TrialEndpointBase : PaidEndpointBase;
        var url = $"{baseUrl}?upc={Uri.EscapeDataString(clean)}";

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (_userKey is not null)
        {
            request.Headers.Add("user_key", _userKey);
            request.Headers.Add("key_type", "3scale");
        }

        using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;

        // Treat rate limit (429) and server errors as transient so valid barcodes are NOT negative-cached!
        if (response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500)
            throw new HttpRequestException($"Transient HTTP {(int)response.StatusCode} from {Name}.");

        if (!response.IsSuccessStatusCode)
            return null;

        var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return ParseResponse(clean, json, Name, AttributionText);
    }

    public static ExternalProductInfo? ParseResponse(
        string barcode,
        string json,
        string sourceName = "UPCitemdb",
        string attribution = "Product data provided by UPCitemdb.")
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (!root.TryGetProperty("items", out var items)
                || items.ValueKind != JsonValueKind.Array
                || items.GetArrayLength() == 0)
            {
                return null;
            }

            var item = items[0];
            var title = GetString(item, "title");
            var brand = GetString(item, "brand");
            var category = NormalizeCategory(GetString(item, "category"));
            var size = GetString(item, "size") ?? GetString(item, "weight");
            var description = GetString(item, "description");
            var ean = GetString(item, "ean") ?? GetString(item, "upc") ?? barcode;
            var model = GetString(item, "model");

            string? imageUrl = null;
            if (item.TryGetProperty("images", out var imgs) && imgs.ValueKind == JsonValueKind.Array)
            {
                foreach (var img in imgs.EnumerateArray())
                {
                    if (img.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(img.GetString()))
                    {
                        imageUrl = img.GetString()!.Trim();
                        break;
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(brand))
                return null;

            var prov = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            void Mark(string field, string? val)
            {
                if (!string.IsNullOrWhiteSpace(val)) prov[field] = sourceName;
            }
            Mark("ProductName", title);
            Mark("Brand", brand);
            Mark("Category", category);
            Mark("PackageSize", size);
            Mark("Description", description);
            Mark("Variant", model);
            Mark("ImageUrl", imageUrl);

            return new ExternalProductInfo(
                Barcode: barcode.Trim(),
                ProductName: title,
                Brand: brand,
                Category: category,
                PackageSize: size,
                Manufacturer: null,
                CountryOfOrigin: null,
                Ingredients: null,
                Allergens: null,
                Source: sourceName,
                ProviderProductId: ean,
                Variant: model,
                Description: description,
                ImageUrl: imageUrl,
                AttributionText: attribution,
                FieldProvenance: prov,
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

    private static string? NormalizeCategory(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        // UPCitemdb uses taxonomy paths like "Home & Garden > Household Supplies > Cleaning"
        var parts = raw.Split('>', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length > 0 ? parts[^1] : raw.Trim();
    }

    public void Dispose()
    {
        if (_ownsClient) _http.Dispose();
    }
}
