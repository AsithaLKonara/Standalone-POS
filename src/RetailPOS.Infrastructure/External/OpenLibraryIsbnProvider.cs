using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using RetailPOS.Core.Interfaces;

namespace RetailPOS.Infrastructure.External;

/// <summary>
/// Free, unlimited Open Library ISBN-13 provider for books (978 / 979 prefixes only).
/// </summary>
public sealed class OpenLibraryIsbnProvider : IBarcodeLookupProvider, IDisposable
{
    public const string EndpointBase = "https://openlibrary.org/api/books";

    private readonly HttpClient _http;
    private readonly bool _ownsClient;

    public string Name => "Open Library";
    public int Priority { get; }
    public string AttributionText => "Book metadata provided by Open Library (openlibrary.org).";
    public bool IsEnabled { get; set; }

    public OpenLibraryIsbnProvider(
        bool isEnabled = true,
        int priority = 8,
        HttpClient? httpClient = null,
        TimeSpan? timeout = null)
    {
        IsEnabled = isEnabled;
        Priority = priority;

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

    public bool CanHandle(BarcodeAnalysis analysis) =>
        IsEnabled
        && analysis.IsExternalLookupEligible
        && IsIsbn13(analysis.LookupBarcode);

    public static bool IsIsbn13(string? barcode) =>
        !string.IsNullOrWhiteSpace(barcode)
        && barcode.Length == 13
        && barcode.All(char.IsAsciiDigit)
        && (barcode.StartsWith("978", StringComparison.Ordinal) || barcode.StartsWith("979", StringComparison.Ordinal));

    public async Task<ExternalProductInfo?> LookupAsync(string barcode, CancellationToken cancellationToken = default)
    {
        var clean = barcode.Trim();
        var url = $"{EndpointBase}?bibkeys=ISBN:{Uri.EscapeDataString(clean)}&format=json&jscmd=data";

        using var response = await _http.GetAsync(url, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;

        if (response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500)
            throw new HttpRequestException($"Transient HTTP {(int)response.StatusCode} from {Name}.");

        if (!response.IsSuccessStatusCode)
            return null;

        var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return ParseResponse(clean, json, Name, AttributionText);
    }

    public static ExternalProductInfo? ParseResponse(
        string isbn,
        string json,
        string sourceName = "Open Library",
        string attribution = "Book metadata provided by Open Library (openlibrary.org).")
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        try
        {
            using var doc = JsonDocument.Parse(json);
            var key = $"ISBN:{isbn.Trim()}";
            if (!doc.RootElement.TryGetProperty(key, out var book) || book.ValueKind != JsonValueKind.Object)
                return null;

            var title = GetString(book, "title");
            var subtitle = GetString(book, "subtitle");
            var fullTitle = !string.IsNullOrWhiteSpace(title) && !string.IsNullOrWhiteSpace(subtitle)
                ? $"{title}: {subtitle}"
                : title;

            if (string.IsNullOrWhiteSpace(fullTitle))
                return null;

            string? author = null;
            if (book.TryGetProperty("authors", out var authors) && authors.ValueKind == JsonValueKind.Array && authors.GetArrayLength() > 0)
                author = GetString(authors[0], "name");

            string? publisher = null;
            if (book.TryGetProperty("publishers", out var pubs) && pubs.ValueKind == JsonValueKind.Array && pubs.GetArrayLength() > 0)
                publisher = GetString(pubs[0], "name");

            string? size = null;
            if (book.TryGetProperty("number_of_pages", out var pages) && pages.ValueKind == JsonValueKind.Number)
                size = $"{pages.GetInt32()} pages";

            string? imageUrl = null;
            if (book.TryGetProperty("cover", out var cover) && cover.ValueKind == JsonValueKind.Object)
                imageUrl = GetString(cover, "medium") ?? GetString(cover, "small") ?? GetString(cover, "large");

            var prov = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["ProductName"] = sourceName,
                ["Category"] = sourceName
            };
            if (!string.IsNullOrWhiteSpace(author)) prov["Brand"] = sourceName;
            if (!string.IsNullOrWhiteSpace(publisher)) prov["Manufacturer"] = sourceName;
            if (!string.IsNullOrWhiteSpace(size)) prov["PackageSize"] = sourceName;
            if (!string.IsNullOrWhiteSpace(imageUrl)) prov["ImageUrl"] = sourceName;

            return new ExternalProductInfo(
                Barcode: isbn.Trim(),
                ProductName: fullTitle,
                Brand: author,
                Category: "Books",
                PackageSize: size,
                Manufacturer: publisher,
                CountryOfOrigin: null,
                Ingredients: null,
                Allergens: null,
                Source: sourceName,
                ProviderProductId: key,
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

    public void Dispose()
    {
        if (_ownsClient) _http.Dispose();
    }
}
