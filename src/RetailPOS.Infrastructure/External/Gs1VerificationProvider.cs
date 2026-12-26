using System.Net.Http.Headers;
using System.Text.Json;
using RetailPOS.Core.Interfaces;

namespace RetailPOS.Infrastructure.External;

/// <summary>
/// Pluggable Verified by GS1 API provider. Remains disabled until an official GS1 endpoint
/// and API key are configured (so stores without GS1 credentials still work seamlessly).
/// </summary>
public sealed class Gs1VerificationProvider : IBarcodeLookupProvider, IDisposable
{
    private readonly string? _endpointBaseUrl;
    private readonly string? _apiKey;
    private readonly HttpClient _http;
    private readonly bool _ownsClient;

    public string Name => "Verified by GS1";
    public int Priority { get; }
    public string AttributionText => "GTIN verification data © GS1 Verified by GS1.";
    public bool IsEnabled => !string.IsNullOrWhiteSpace(_endpointBaseUrl) && !string.IsNullOrWhiteSpace(_apiKey);

    public Gs1VerificationProvider(string? endpointBaseUrl = null, string? apiKey = null, int priority = 5, HttpClient? httpClient = null)
    {
        _endpointBaseUrl = endpointBaseUrl?.TrimEnd('/');
        _apiKey = apiKey;
        Priority = priority;

        if (httpClient is not null)
        {
            _http = httpClient;
            _ownsClient = false;
        }
        else
        {
            _http = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
            _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("XONIT-RetailPOS", "5.1"));
            _ownsClient = true;
        }
    }

    public bool CanHandle(BarcodeAnalysis analysis) =>
        IsEnabled && analysis.IsExternalLookupEligible && !string.IsNullOrEmpty(analysis.NormalizedGtin14);

    public async Task<ExternalProductInfo?> LookupAsync(string barcode, CancellationToken cancellationToken = default)
    {
        if (!IsEnabled) return null;

        var gtin14 = barcode.PadLeft(14, '0');
        using var req = new HttpRequestMessage(HttpMethod.Get, $"{_endpointBaseUrl}/{gtin14}");
        req.Headers.Add("APIKey", _apiKey);

        using var response = await _http.GetAsync(req.RequestUri, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) return null;

        var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var desc = root.TryGetProperty("productDescription", out var d) ? d.GetString() : null;
        var brand = root.TryGetProperty("brandName", out var b) ? b.GetString() : null;
        var company = root.TryGetProperty("licenseeName", out var c) ? c.GetString() : null;
        var imageUrl = root.TryGetProperty("productImageUrl", out var i) ? i.GetString() : null;

        if (string.IsNullOrWhiteSpace(desc) && string.IsNullOrWhiteSpace(brand) && string.IsNullOrWhiteSpace(company))
            return null;

        var prov = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(desc)) prov["ProductName"] = Name;
        if (!string.IsNullOrWhiteSpace(brand)) prov["Brand"] = Name;
        if (!string.IsNullOrWhiteSpace(company)) prov["BrandOwner"] = Name;
        if (!string.IsNullOrWhiteSpace(imageUrl)) prov["ImageUrl"] = Name;

        return new ExternalProductInfo(
            Barcode: barcode,
            ProductName: desc,
            Brand: brand,
            Category: null,
            PackageSize: null,
            Manufacturer: company,
            CountryOfOrigin: null,
            Ingredients: null,
            Allergens: null,
            Source: Name,
            ProviderProductId: gtin14,
            BrandOwner: company,
            Gtin14: gtin14,
            Description: desc,
            ImageUrl: imageUrl,
            AttributionText: AttributionText,
            FieldProvenance: prov,
            RawMetadataJson: json);
    }

    public void Dispose()
    {
        if (_ownsClient) _http.Dispose();
    }
}
