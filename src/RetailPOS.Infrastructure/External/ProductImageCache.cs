namespace RetailPOS.Infrastructure.External;

/// <summary>
/// Lazy, opt-in product image cache. Images are NEVER downloaded automatically
/// during barcode lookup or POS billing so 4 GB RAM / HDD machines stay fast.
/// </summary>
public sealed class ProductImageCache
{
    public const int MaxImageBytes = 2 * 1024 * 1024; // 2 MB cap per product image
    private readonly string _cacheDirectory;
    private readonly HttpClient _http;

    public ProductImageCache(string cacheDirectory, HttpClient? httpClient = null)
    {
        _cacheDirectory = cacheDirectory;
        Directory.CreateDirectory(_cacheDirectory);
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
    }

    public string GetCachedPath(string barcode)
    {
        var safe = new string(barcode.Where(char.IsLetterOrDigit).ToArray());
        return Path.Combine(_cacheDirectory, $"{safe}.img");
    }

    public bool IsCached(string barcode) => File.Exists(GetCachedPath(barcode));

    public async Task<string?> DownloadOnDemandAsync(string barcode, string imageUrl, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(barcode) || string.IsNullOrWhiteSpace(imageUrl))
            return null;

        var dest = GetCachedPath(barcode);
        if (File.Exists(dest))
            return dest;

        try
        {
            using var response = await _http.GetAsync(imageUrl, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;

            var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            if (bytes.Length == 0 || bytes.Length > MaxImageBytes)
                return null;

            await File.WriteAllBytesAsync(dest, bytes, cancellationToken).ConfigureAwait(false);
            return dest;
        }
        catch
        {
            return null;
        }
    }
}
