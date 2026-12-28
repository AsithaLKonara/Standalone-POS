using System.Diagnostics;
using System.Text.Json;
using RetailPOS.Application.Services;
using RetailPOS.Core.Enums;
using RetailPOS.Core.Interfaces;

namespace RetailPOS.Infrastructure.External;

public sealed record BarcodeProviderSettings(
    string? Gs1Endpoint = null,
    string? Gs1ApiKey = null,
    bool UpcItemDbEnabled = true,
    string? UpcItemDbUserKey = null,
    bool OpenLibraryEnabled = true);

/// <summary>
/// Orchestrates GTIN validation, local positive/negative caching, priority-ordered
/// multi-provider querying with retry, metadata merging, and field-level provenance.
/// </summary>
public sealed class BarcodeLookupOrchestrator : IExternalBarcodeLookupService
{
    private readonly IReadOnlyList<IBarcodeLookupProvider> _providers;
    private readonly IBarcodeIntelligenceRepository? _repository;
    private readonly TimeSpan _foundCacheTtl;
    private readonly TimeSpan _notFoundCacheTtl;
    private readonly int _maxRetries;
    private readonly Func<DateTime> _utcNow;
    private readonly Serilog.ILogger? _logger;
    private readonly int _retryDelayMs;

    public BarcodeLookupOrchestrator(
        IEnumerable<IBarcodeLookupProvider> providers,
        IBarcodeIntelligenceRepository? repository = null,
        TimeSpan? foundCacheTtl = null,
        TimeSpan? notFoundCacheTtl = null,
        int maxRetries = 1,
        Func<DateTime>? utcNow = null,
        Serilog.ILogger? logger = null,
        int retryDelayMs = 250)
    {
        _providers = providers.OrderBy(p => p.Priority).ToList();
        _repository = repository;
        _foundCacheTtl = foundCacheTtl ?? TimeSpan.FromDays(30);
        _notFoundCacheTtl = notFoundCacheTtl ?? TimeSpan.FromDays(7);
        _maxRetries = Math.Clamp(maxRetries, 0, 3);
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
        _logger = logger;
        _retryDelayMs = Math.Clamp(retryDelayMs, 0, 10_000);
    }

    public static BarcodeLookupOrchestrator CreateDefault(
        IBarcodeIntelligenceRepository? repository = null,
        BarcodeProviderSettings? settings = null,
        Serilog.ILogger? logger = null)
    {
        var cfg = settings ?? new BarcodeProviderSettings();
        return new(
            new IBarcodeLookupProvider[]
            {
                new Gs1VerificationProvider(cfg.Gs1Endpoint, cfg.Gs1ApiKey, priority: 5),
                new OpenLibraryIsbnProvider(cfg.OpenLibraryEnabled, priority: 8),
                OpenFactsProviders.OpenFoodFacts(priority: 10),
                OpenFactsProviders.OpenProductsFacts(priority: 20),
                OpenFactsProviders.OpenBeautyFacts(priority: 30),
                OpenFactsProviders.OpenPetFoodFacts(priority: 40),
                new UpcItemDbProvider(cfg.UpcItemDbEnabled, cfg.UpcItemDbUserKey, priority: 50)
            },
            repository,
            logger: logger);
    }

    async Task<ExternalProductInfo?> IExternalBarcodeLookupService.LookupAsync(string barcode, CancellationToken cancellationToken)
    {
        var result = await LookupDetailedAsync(barcode, forceRefresh: false, cancellationToken).ConfigureAwait(false);
        return result.Product;
    }

    public async Task<BarcodeLookupResult> LookupDetailedAsync(
        string rawBarcode,
        bool forceRefresh = false,
        CancellationToken cancellationToken = default)
    {
        var analysis = BarcodeIntelligenceEngine.Analyze(rawBarcode);
        var queried = new List<string>();
        var attributions = new List<string>();

        if (!analysis.IsExternalLookupEligible)
        {
            return new BarcodeLookupResult(
                analysis, null, FromCache: false,
                StatusMessage: $"{analysis.Summary} — skipped external lookup.",
                ProvidersQueried: queried,
                Attributions: attributions);
        }

        var now = _utcNow();

        // 1. Check local cache (both positive & negative caching)
        if (!forceRefresh && _repository is not null)
        {
            var cached = await _repository.GetCacheAsync(analysis.LookupBarcode, now, cancellationToken).ConfigureAwait(false);
            if (cached is not null)
            {
                if (cached.Status == BarcodeLookupCacheStatus.NotFound)
                {
                    return new BarcodeLookupResult(
                        analysis, null, FromCache: true,
                        StatusMessage: "Not found (cached negative lookup). Click Refresh to retry online.",
                        ProvidersQueried: queried,
                        Attributions: attributions);
                }

                if (cached.Status == BarcodeLookupCacheStatus.Found && !string.IsNullOrWhiteSpace(cached.ResponseJson))
                {
                    ExternalProductInfo? cachedInfo = null;
                    try
                    {
                        cachedInfo = JsonSerializer.Deserialize<ExternalProductInfo>(cached.ResponseJson);
                    }
                    catch (Exception ex) when (ex is JsonException or NotSupportedException)
                    {
                        var warning =
                            $"Corrupt barcode lookup cache entry for '{analysis.LookupBarcode}' (provider: '{cached.Provider}'); treating as cache miss. Error: {ex.Message}";
                        Trace.TraceWarning("{0}", warning);
                        _logger?.Warning(
                            ex,
                            "Corrupt barcode lookup cache entry for {Barcode} (provider: {Provider}); treating as cache miss.",
                            analysis.LookupBarcode,
                            cached.Provider);
                    }

                    if (cachedInfo is not null)
                    {
                        if (!string.IsNullOrWhiteSpace(cachedInfo.AttributionText))
                            attributions.Add(cachedInfo.AttributionText);

                        return new BarcodeLookupResult(
                            analysis, cachedInfo, FromCache: true,
                            StatusMessage: $"Found in local lookup cache ({cachedInfo.Source}).",
                            ProvidersQueried: new[] { cached.Provider },
                            Attributions: attributions);
                    }
                }
            }
        }

        // 2. Query providers in priority order with retry on transient network failures
        ExternalProductInfo? merged = null;
        var transientFailure = false;

        foreach (var provider in _providers)
        {
            if (!provider.CanHandle(analysis)) continue;
            queried.Add(provider.Name);

            ExternalProductInfo? found = null;
            for (var attempt = 0; attempt <= _maxRetries; attempt++)
            {
                try
                {
                    found = await provider.LookupAsync(analysis.LookupBarcode, cancellationToken).ConfigureAwait(false);
                    break;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    var warning =
                        $"Barcode lookup attempt {attempt + 1}/{_maxRetries + 1} failed for provider '{provider.Name}' ({analysis.LookupBarcode}): {ex.Message}";
                    Trace.TraceWarning("{0}", warning);
                    _logger?.Warning(
                        ex,
                        "Barcode lookup attempt {Attempt}/{MaxAttempts} failed for provider {Provider} ({Barcode}).",
                        attempt + 1,
                        _maxRetries + 1,
                        provider.Name,
                        analysis.LookupBarcode);

                    if (attempt == _maxRetries)
                    {
                        transientFailure = true;
                    }
                    else if (_retryDelayMs > 0)
                    {
                        await Task.Delay(_retryDelayMs, cancellationToken).ConfigureAwait(false);
                    }
                }
            }

            if (found is null) continue;

            if (!string.IsNullOrWhiteSpace(provider.AttributionText) && !attributions.Contains(provider.AttributionText))
                attributions.Add(provider.AttributionText);

            merged = merged is null ? EnsureGtin14(found, analysis.NormalizedGtin14) : MergeProductInfo(merged, EnsureGtin14(found, analysis.NormalizedGtin14));

            // Stop early once we have core identity fields + brand + size
            if (!string.IsNullOrWhiteSpace(merged.ProductName)
                && !string.IsNullOrWhiteSpace(merged.Brand)
                && !string.IsNullOrWhiteSpace(merged.PackageSize))
                break;
        }

        // 3. Persist lookup cache (never negative-cache on transient network errors!)
        if (_repository is not null)
        {
            if (merged is not null)
            {
                await _repository.SaveCacheAsync(new CachedBarcodeLookup(
                    analysis.LookupBarcode,
                    analysis.NormalizedGtin14,
                    merged.Source,
                    BarcodeLookupCacheStatus.Found,
                    JsonSerializer.Serialize(merged),
                    now,
                    now.Add(_foundCacheTtl)), cancellationToken).ConfigureAwait(false);
            }
            else if (!transientFailure && queried.Count > 0)
            {
                await _repository.SaveCacheAsync(new CachedBarcodeLookup(
                    analysis.LookupBarcode,
                    analysis.NormalizedGtin14,
                    string.Join(",", queried),
                    BarcodeLookupCacheStatus.NotFound,
                    null,
                    now,
                    now.Add(_notFoundCacheTtl)), cancellationToken).ConfigureAwait(false);
            }
        }

        var message = merged is not null
            ? $"Found via {merged.Source}"
            : transientFailure
                ? "Offline or provider timeout. Enter product details manually."
                : "Not found in public barcode databases. Enter details manually.";

        return new BarcodeLookupResult(analysis, merged, FromCache: false, message, queried, attributions);
    }

    private static ExternalProductInfo EnsureGtin14(ExternalProductInfo info, string? gtin14) =>
        string.IsNullOrWhiteSpace(info.Gtin14) && !string.IsNullOrWhiteSpace(gtin14)
            ? info with { Gtin14 = gtin14 }
            : info;

    /// <summary>
    /// Priority-ordered metadata merger: keeps non-null fields from higher-priority primary,
    /// fills missing fields from secondary, and preserves field-level provenance.
    /// </summary>
    public static ExternalProductInfo MergeProductInfo(ExternalProductInfo primary, ExternalProductInfo secondary)
    {
        var prov = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (primary.FieldProvenance is not null)
            foreach (var kv in primary.FieldProvenance) prov[kv.Key] = kv.Value;

        string? Pick(string field, string? pVal, string? sVal)
        {
            if (!string.IsNullOrWhiteSpace(pVal))
            {
                prov.TryAdd(field, primary.Source);
                return pVal;
            }
            if (!string.IsNullOrWhiteSpace(sVal))
            {
                prov[field] = secondary.FieldProvenance?.GetValueOrDefault(field) ?? secondary.Source;
                return sVal;
            }
            return null;
        }

        var sources = primary.Source.Contains(secondary.Source, StringComparison.OrdinalIgnoreCase)
            ? primary.Source
            : $"{primary.Source} + {secondary.Source}";

        return new ExternalProductInfo(
            Barcode: primary.Barcode,
            ProductName: Pick("ProductName", primary.ProductName, secondary.ProductName),
            Brand: Pick("Brand", primary.Brand, secondary.Brand),
            Category: Pick("Category", primary.Category, secondary.Category),
            PackageSize: Pick("PackageSize", primary.PackageSize, secondary.PackageSize),
            Manufacturer: Pick("Manufacturer", primary.Manufacturer, secondary.Manufacturer),
            CountryOfOrigin: Pick("CountryOfOrigin", primary.CountryOfOrigin, secondary.CountryOfOrigin),
            Ingredients: Pick("Ingredients", primary.Ingredients, secondary.Ingredients),
            Allergens: Pick("Allergens", primary.Allergens, secondary.Allergens),
            Source: sources,
            ProviderProductId: primary.ProviderProductId ?? secondary.ProviderProductId,
            GenericName: Pick("GenericName", primary.GenericName, secondary.GenericName),
            BrandOwner: Pick("BrandOwner", primary.BrandOwner, secondary.BrandOwner),
            Gtin14: primary.Gtin14 ?? secondary.Gtin14,
            Variant: Pick("Variant", primary.Variant, secondary.Variant),
            PackagingType: Pick("PackagingType", primary.PackagingType, secondary.PackagingType),
            CountriesSold: Pick("CountriesSold", primary.CountriesSold, secondary.CountriesSold),
            Description: Pick("Description", primary.Description, secondary.Description),
            NutritionJson: Pick("NutritionJson", primary.NutritionJson, secondary.NutritionJson),
            StorageInstructions: Pick("StorageInstructions", primary.StorageInstructions, secondary.StorageInstructions),
            ImageUrl: Pick("ImageUrl", primary.ImageUrl, secondary.ImageUrl),
            AttributionText: string.Join(" | ", new[] { primary.AttributionText, secondary.AttributionText }.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct()),
            FieldProvenance: prov,
            RawMetadataJson: primary.RawMetadataJson ?? secondary.RawMetadataJson);
    }
}
