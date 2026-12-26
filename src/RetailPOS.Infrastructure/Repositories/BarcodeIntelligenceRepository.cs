using System.Globalization;
using Dapper;
using RetailPOS.Core.Enums;
using RetailPOS.Core.Interfaces;
using RetailPOS.Infrastructure.Database;

namespace RetailPOS.Infrastructure.Repositories;

public sealed class BarcodeIntelligenceRepository : IBarcodeIntelligenceRepository
{
    private readonly ISqliteConnectionFactory _connectionFactory;

    public BarcodeIntelligenceRepository(ISqliteConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<CachedBarcodeLookup?> GetCacheAsync(string barcode, DateTime utcNow, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var row = await conn.QuerySingleOrDefaultAsync<CacheRow>(
            """
            SELECT Barcode, NormalizedGtin14, Provider, LookupStatus, ResponseJson, RetrievedAtUtc, ExpiresAtUtc
            FROM BarcodeLookupCache
            WHERE Barcode = @Barcode COLLATE NOCASE;
            """,
            new { Barcode = barcode.Trim() }).ConfigureAwait(false);

        if (row is null) return null;

        var expires = DateTime.Parse(row.ExpiresAtUtc, null, DateTimeStyles.RoundtripKind);
        if (expires <= utcNow)
            return null;

        var status = Enum.TryParse<BarcodeLookupCacheStatus>(row.LookupStatus, ignoreCase: true, out var s)
            ? s
            : BarcodeLookupCacheStatus.Error;

        return new CachedBarcodeLookup(
            row.Barcode,
            row.NormalizedGtin14,
            row.Provider,
            status,
            row.ResponseJson,
            DateTime.Parse(row.RetrievedAtUtc, null, DateTimeStyles.RoundtripKind),
            expires);
    }

    public async Task SaveCacheAsync(CachedBarcodeLookup entry, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await conn.ExecuteAsync(
            """
            INSERT INTO BarcodeLookupCache (
                Barcode, NormalizedGtin14, Provider, LookupStatus, ResponseJson, RetrievedAtUtc, ExpiresAtUtc
            ) VALUES (
                @Barcode, @NormalizedGtin14, @Provider, @LookupStatus, @ResponseJson, @RetrievedAtUtc, @ExpiresAtUtc
            )
            ON CONFLICT(Barcode) DO UPDATE SET
                NormalizedGtin14 = excluded.NormalizedGtin14,
                Provider = excluded.Provider,
                LookupStatus = excluded.LookupStatus,
                ResponseJson = excluded.ResponseJson,
                RetrievedAtUtc = excluded.RetrievedAtUtc,
                ExpiresAtUtc = excluded.ExpiresAtUtc;
            """,
            new
            {
                entry.Barcode,
                entry.NormalizedGtin14,
                entry.Provider,
                LookupStatus = entry.Status.ToString(),
                entry.ResponseJson,
                RetrievedAtUtc = entry.RetrievedAtUtc.ToUniversalTime().ToString("O"),
                ExpiresAtUtc = entry.ExpiresAtUtc.ToUniversalTime().ToString("O")
            }).ConfigureAwait(false);
    }

    public async Task<int> ClearExpiredCacheAsync(DateTime utcNow, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await conn.ExecuteAsync(
            "DELETE FROM BarcodeLookupCache WHERE ExpiresAtUtc <= @Now;",
            new { Now = utcNow.ToUniversalTime().ToString("O") }).ConfigureAwait(false);
    }

    public async Task SaveExternalMetadataAsync(ProductExternalMetadataRecord record, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        // Rule: Never overwrite manually verified/locked metadata automatically
        var existingLocked = await conn.ExecuteScalarAsync<long?>(
            "SELECT IsManuallyLocked FROM ProductExternalMetadata WHERE ProductId = @ProductId AND Provider = @Provider;",
            new { record.ProductId, record.Provider }).ConfigureAwait(false);

        if (existingLocked == 1 && !record.IsManuallyLocked)
            return;

        await conn.ExecuteAsync(
            """
            INSERT INTO ProductExternalMetadata (
                ProductId, Provider, ProviderProductId, GenericName, Brand, BrandOwner,
                Variant, PackagingType, NetContent, CountryOfOrigin, CountriesSold,
                Description, Ingredients, Allergens, NutritionJson, StorageInstructions,
                ImageUrl, Manufacturer, FieldProvenanceJson, RawMetadataJson, AttributionText,
                IsManuallyLocked, RetrievedAtUtc, LastVerifiedAtUtc
            ) VALUES (
                @ProductId, @Provider, @ProviderProductId, @GenericName, @Brand, @BrandOwner,
                @Variant, @PackagingType, @NetContent, @CountryOfOrigin, @CountriesSold,
                @Description, @Ingredients, @Allergens, @NutritionJson, @StorageInstructions,
                @ImageUrl, @Manufacturer, @FieldProvenanceJson, @RawMetadataJson, @AttributionText,
                @IsManuallyLocked, @RetrievedAtUtc, @LastVerifiedAtUtc
            )
            ON CONFLICT(ProductId, Provider) DO UPDATE SET
                ProviderProductId = COALESCE(excluded.ProviderProductId, ProductExternalMetadata.ProviderProductId),
                GenericName = COALESCE(excluded.GenericName, ProductExternalMetadata.GenericName),
                Brand = COALESCE(excluded.Brand, ProductExternalMetadata.Brand),
                BrandOwner = COALESCE(excluded.BrandOwner, ProductExternalMetadata.BrandOwner),
                Variant = COALESCE(excluded.Variant, ProductExternalMetadata.Variant),
                PackagingType = COALESCE(excluded.PackagingType, ProductExternalMetadata.PackagingType),
                NetContent = COALESCE(excluded.NetContent, ProductExternalMetadata.NetContent),
                CountryOfOrigin = COALESCE(excluded.CountryOfOrigin, ProductExternalMetadata.CountryOfOrigin),
                CountriesSold = COALESCE(excluded.CountriesSold, ProductExternalMetadata.CountriesSold),
                Description = COALESCE(excluded.Description, ProductExternalMetadata.Description),
                Ingredients = COALESCE(excluded.Ingredients, ProductExternalMetadata.Ingredients),
                Allergens = COALESCE(excluded.Allergens, ProductExternalMetadata.Allergens),
                NutritionJson = COALESCE(excluded.NutritionJson, ProductExternalMetadata.NutritionJson),
                StorageInstructions = COALESCE(excluded.StorageInstructions, ProductExternalMetadata.StorageInstructions),
                ImageUrl = COALESCE(excluded.ImageUrl, ProductExternalMetadata.ImageUrl),
                Manufacturer = COALESCE(excluded.Manufacturer, ProductExternalMetadata.Manufacturer),
                FieldProvenanceJson = COALESCE(excluded.FieldProvenanceJson, ProductExternalMetadata.FieldProvenanceJson),
                RawMetadataJson = COALESCE(excluded.RawMetadataJson, ProductExternalMetadata.RawMetadataJson),
                AttributionText = COALESCE(excluded.AttributionText, ProductExternalMetadata.AttributionText),
                IsManuallyLocked = excluded.IsManuallyLocked,
                RetrievedAtUtc = excluded.RetrievedAtUtc,
                LastVerifiedAtUtc = excluded.LastVerifiedAtUtc;
            """,
            new
            {
                record.ProductId,
                record.Provider,
                record.ProviderProductId,
                record.GenericName,
                record.Brand,
                record.BrandOwner,
                record.Variant,
                record.PackagingType,
                record.NetContent,
                record.CountryOfOrigin,
                record.CountriesSold,
                record.Description,
                record.Ingredients,
                record.Allergens,
                record.NutritionJson,
                record.StorageInstructions,
                record.ImageUrl,
                record.Manufacturer,
                record.FieldProvenanceJson,
                record.RawMetadataJson,
                record.AttributionText,
                IsManuallyLocked = record.IsManuallyLocked ? 1 : 0,
                RetrievedAtUtc = (record.RetrievedAtUtc == default ? DateTime.UtcNow : record.RetrievedAtUtc).ToUniversalTime().ToString("O"),
                LastVerifiedAtUtc = record.LastVerifiedAtUtc?.ToUniversalTime().ToString("O")
            }).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ProductExternalMetadataRecord>> GetExternalMetadataForProductAsync(long productId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<MetadataRow>(
            "SELECT * FROM ProductExternalMetadata WHERE ProductId = @ProductId ORDER BY MetadataId DESC;",
            new { ProductId = productId }).ConfigureAwait(false);
        return rows.Select(r => r.ToEntity()).ToList();
    }

    public async Task SetManualLockAsync(long productId, bool isLocked, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await conn.ExecuteAsync(
            "UPDATE ProductExternalMetadata SET IsManuallyLocked = @Locked WHERE ProductId = @ProductId;",
            new { ProductId = productId, Locked = isLocked ? 1 : 0 }).ConfigureAwait(false);
    }

    private sealed class CacheRow
    {
        public string Barcode { get; set; } = string.Empty;
        public string? NormalizedGtin14 { get; set; }
        public string Provider { get; set; } = string.Empty;
        public string LookupStatus { get; set; } = string.Empty;
        public string? ResponseJson { get; set; }
        public string RetrievedAtUtc { get; set; } = string.Empty;
        public string ExpiresAtUtc { get; set; } = string.Empty;
    }

    private sealed class MetadataRow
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
        public long IsManuallyLocked { get; set; }
        public string RetrievedAtUtc { get; set; } = string.Empty;
        public string? LastVerifiedAtUtc { get; set; }

        public ProductExternalMetadataRecord ToEntity() => new()
        {
            MetadataId = MetadataId,
            ProductId = ProductId,
            Provider = Provider,
            ProviderProductId = ProviderProductId,
            GenericName = GenericName,
            Brand = Brand,
            BrandOwner = BrandOwner,
            Variant = Variant,
            PackagingType = PackagingType,
            NetContent = NetContent,
            CountryOfOrigin = CountryOfOrigin,
            CountriesSold = CountriesSold,
            Description = Description,
            Ingredients = Ingredients,
            Allergens = Allergens,
            NutritionJson = NutritionJson,
            StorageInstructions = StorageInstructions,
            ImageUrl = ImageUrl,
            Manufacturer = Manufacturer,
            FieldProvenanceJson = FieldProvenanceJson,
            RawMetadataJson = RawMetadataJson,
            AttributionText = AttributionText,
            IsManuallyLocked = IsManuallyLocked != 0,
            RetrievedAtUtc = DateTime.Parse(RetrievedAtUtc, null, DateTimeStyles.RoundtripKind),
            LastVerifiedAtUtc = string.IsNullOrEmpty(LastVerifiedAtUtc) ? null : DateTime.Parse(LastVerifiedAtUtc, null, DateTimeStyles.RoundtripKind)
        };
    }
}
