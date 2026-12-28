using System.Globalization;
using Dapper;
using RetailPOS.Core.DTOs;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.Exceptions;
using RetailPOS.Core.Interfaces;
using RetailPOS.Infrastructure.Database;

namespace RetailPOS.Infrastructure.Repositories;

public sealed class CategoryRepository : ICategoryRepository
{
    private readonly ISqliteConnectionFactory _connectionFactory;

    public CategoryRepository(ISqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<IReadOnlyList<Category>> GetAllAsync(bool includeInactive = false, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var sql = includeInactive
            ? "SELECT * FROM Categories ORDER BY Name COLLATE NOCASE;"
            : "SELECT * FROM Categories WHERE IsActive = 1 ORDER BY Name COLLATE NOCASE;";
        var rows = await conn.QueryAsync<CategoryRow>(sql).ConfigureAwait(false);
        return rows.Select(r => r.ToEntity()).ToList();
    }

    public async Task<Category?> GetByIdAsync(long categoryId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var row = await conn.QuerySingleOrDefaultAsync<CategoryRow>(
            "SELECT * FROM Categories WHERE CategoryId = @CategoryId;",
            new { CategoryId = categoryId }).ConfigureAwait(false);
        return row?.ToEntity();
    }

    public async Task<long> CreateAsync(Category category, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await conn.ExecuteScalarAsync<long>(
            """
            INSERT INTO Categories (Name, Description, IsActive, CreatedAtUtc)
            VALUES (@Name, @Description, @IsActive, @CreatedAtUtc);
            SELECT last_insert_rowid();
            """,
            new
            {
                category.Name,
                category.Description,
                IsActive = category.IsActive ? 1 : 0,
                CreatedAtUtc = (category.CreatedAtUtc == default ? DateTime.UtcNow : category.CreatedAtUtc).ToUniversalTime().ToString("O")
            }).ConfigureAwait(false);
    }

    public async Task UpdateAsync(Category category, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await conn.ExecuteAsync(
            """
            UPDATE Categories
            SET Name = @Name, Description = @Description, IsActive = @IsActive
            WHERE CategoryId = @CategoryId;
            """,
            new
            {
                category.CategoryId,
                category.Name,
                category.Description,
                IsActive = category.IsActive ? 1 : 0
            }).ConfigureAwait(false);
    }

    private sealed class CategoryRow
    {
        public long CategoryId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? Description { get; set; }
        public long IsActive { get; set; }
        public string CreatedAtUtc { get; set; } = string.Empty;

        public Category ToEntity() => new()
        {
            CategoryId = CategoryId,
            Name = Name,
            Description = Description,
            IsActive = IsActive != 0,
            CreatedAtUtc = DateTime.Parse(CreatedAtUtc, null, DateTimeStyles.RoundtripKind)
        };
    }
}

public sealed class UnitRepository : IUnitRepository
{
    private readonly ISqliteConnectionFactory _connectionFactory;

    public UnitRepository(ISqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<IReadOnlyList<Unit>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<Unit>("SELECT UnitId, Code, Name, AllowsDecimal FROM Units ORDER BY Code;").ConfigureAwait(false);
        return rows.ToList();
    }

    public async Task<Unit?> GetByIdAsync(long unitId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await conn.QuerySingleOrDefaultAsync<Unit>(
            "SELECT UnitId, Code, Name, AllowsDecimal FROM Units WHERE UnitId = @UnitId;",
            new { UnitId = unitId }).ConfigureAwait(false);
    }

    public async Task<long> CreateAsync(Unit unit, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await conn.ExecuteScalarAsync<long>(
            """
            INSERT INTO Units (Code, Name, AllowsDecimal)
            VALUES (@Code, @Name, @AllowsDecimal);
            SELECT last_insert_rowid();
            """,
            new { unit.Code, unit.Name, AllowsDecimal = unit.AllowsDecimal ? 1 : 0 }).ConfigureAwait(false);
    }
}

public sealed class ProductRepository : IProductRepository
{
    private const string ProductSelectSql = """
        SELECT p.ProductId, p.ProductName, p.Sku, p.PrimaryBarcode, p.CategoryId, p.UnitId,
               p.CostPriceMinor, p.SellingPriceMinor, p.ReorderLevelMilli, p.IsActive,
               p.CreatedAtUtc, p.UpdatedAtUtc,
               c.Name AS CategoryName,
               u.Code AS UnitCode,
               u.AllowsDecimal AS UnitAllowsDecimal,
               COALESCE((
                   SELECT SUM(b.RemainingQuantityMilli)
                   FROM StockBatches b
                   WHERE b.ProductId = p.ProductId
                     AND b.Status = 1
                     AND b.RemainingQuantityMilli > 0
                     AND (b.ExpiryDate IS NULL OR b.ExpiryDate >= @TodayLocal)
               ), 0) AS AvailableStockMilli
        FROM Products p
        INNER JOIN Categories c ON c.CategoryId = p.CategoryId
        INNER JOIN Units u ON u.UnitId = p.UnitId
        """;

    private readonly ISqliteConnectionFactory _connectionFactory;

    public ProductRepository(ISqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    private static string? NormalizeGtin14(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var compact = new string(raw.Trim().Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray());
        return (compact.Length is >= 8 and <= 14 && compact.All(char.IsAsciiDigit))
            ? compact.PadLeft(14, '0')
            : null;
    }

    private static string TodayLocalString() => DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public async Task<Product?> GetByIdAsync(long productId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var row = await conn.QuerySingleOrDefaultAsync<ProductRow>(
            $"{ProductSelectSql} WHERE p.ProductId = @ProductId;",
            new { ProductId = productId, TodayLocal = TodayLocalString() }).ConfigureAwait(false);
        return row?.ToEntity();
    }

    public async Task<Product?> GetBySkuAsync(string sku, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var row = await conn.QuerySingleOrDefaultAsync<ProductRow>(
            $"{ProductSelectSql} WHERE p.Sku = @Sku COLLATE NOCASE;",
            new { Sku = sku.Trim(), TodayLocal = TodayLocalString() }).ConfigureAwait(false);
        return row?.ToEntity();
    }

    public async Task<Product?> GetByBarcodeAsync(string barcode, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(barcode))
            return null;

        var clean = barcode.Trim();
        var compact = new string(clean.Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray());
        var hasDistinctCompact = !string.IsNullOrEmpty(compact) && !string.Equals(compact, clean, StringComparison.OrdinalIgnoreCase);
        var gtin14 = NormalizeGtin14(clean);

        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        // 1. Exact/case-insensitive match in Barcodes (O(log N) via idx_barcodes_code)
        var productId = await conn.ExecuteScalarAsync<long?>(
            """
            SELECT b.ProductId
            FROM Barcodes b
            INNER JOIN Products p ON p.ProductId = b.ProductId
            WHERE b.Barcode = @Barcode COLLATE NOCASE
              AND b.IsActive = 1
              AND p.IsActive = 1
            ORDER BY b.ProductId ASC
            LIMIT 1;
            """,
            new { Barcode = clean }).ConfigureAwait(false);

        if (!productId.HasValue && hasDistinctCompact)
        {
            productId = await conn.ExecuteScalarAsync<long?>(
                """
                SELECT b.ProductId
                FROM Barcodes b
                INNER JOIN Products p ON p.ProductId = b.ProductId
                WHERE b.Barcode = @Barcode COLLATE NOCASE
                  AND b.IsActive = 1
                  AND p.IsActive = 1
                ORDER BY b.ProductId ASC
                LIMIT 1;
                """,
                new { Barcode = compact }).ConfigureAwait(false);
        }

        // 2. Normalized GTIN-14 match in Barcodes (O(log N) via idx_barcodes_gtin14)
        if (!productId.HasValue && gtin14 is not null)
        {
            productId = await conn.ExecuteScalarAsync<long?>(
                """
                SELECT b.ProductId
                FROM Barcodes b
                INNER JOIN Products p ON p.ProductId = b.ProductId
                WHERE b.NormalizedGtin14 = @Gtin14
                  AND b.IsActive = 1
                  AND p.IsActive = 1
                ORDER BY b.ProductId ASC
                LIMIT 1;
                """,
                new { Gtin14 = gtin14 }).ConfigureAwait(false);
        }

        // 3. Multi-unit pack/case barcode in ProductUnitConversions (O(log N) via idx_unitconv_barcode)
        if (!productId.HasValue)
        {
            productId = await conn.ExecuteScalarAsync<long?>(
                """
                SELECT puc.ProductId
                FROM ProductUnitConversions puc
                INNER JOIN Products p ON p.ProductId = puc.ProductId
                WHERE puc.Barcode = @Barcode COLLATE NOCASE
                  AND puc.IsActive = 1
                  AND p.IsActive = 1
                ORDER BY puc.ProductId ASC
                LIMIT 1;
                """,
                new { Barcode = clean }).ConfigureAwait(false);

            if (!productId.HasValue && hasDistinctCompact)
            {
                productId = await conn.ExecuteScalarAsync<long?>(
                    """
                    SELECT puc.ProductId
                    FROM ProductUnitConversions puc
                    INNER JOIN Products p ON p.ProductId = puc.ProductId
                    WHERE puc.Barcode = @Barcode COLLATE NOCASE
                      AND puc.IsActive = 1
                      AND p.IsActive = 1
                    ORDER BY puc.ProductId ASC
                    LIMIT 1;
                    """,
                    new { Barcode = compact }).ConfigureAwait(false);
            }
        }

        // 4. Fallback: legacy Products.PrimaryBarcode without a Barcodes row
        if (!productId.HasValue)
        {
            productId = await conn.ExecuteScalarAsync<long?>(
                """
                SELECT p.ProductId
                FROM Products p
                WHERE p.PrimaryBarcode = @Barcode COLLATE NOCASE
                  AND p.IsActive = 1
                ORDER BY p.ProductId ASC
                LIMIT 1;
                """,
                new { Barcode = clean }).ConfigureAwait(false);

            if (!productId.HasValue && hasDistinctCompact)
            {
                productId = await conn.ExecuteScalarAsync<long?>(
                    """
                    SELECT p.ProductId
                    FROM Products p
                    WHERE p.PrimaryBarcode = @Barcode COLLATE NOCASE
                      AND p.IsActive = 1
                    ORDER BY p.ProductId ASC
                    LIMIT 1;
                    """,
                    new { Barcode = compact }).ConfigureAwait(false);
            }
        }

        if (!productId.HasValue)
            return null;

        var row = await conn.QuerySingleOrDefaultAsync<ProductRow>(
            $"{ProductSelectSql} WHERE p.ProductId = @ProductId AND p.IsActive = 1;",
            new { ProductId = productId.Value, TodayLocal = TodayLocalString() }).ConfigureAwait(false);
        return row?.ToEntity();
    }

    public async Task<PagedResult<Product>> SearchAsync(ProductSearchQuery query, CancellationToken cancellationToken = default)
    {
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 200);
        var offset = (page - 1) * pageSize;

        var where = new List<string>();
        var parameters = new DynamicParameters();
        parameters.Add("TodayLocal", TodayLocalString());
        parameters.Add("Limit", pageSize);
        parameters.Add("Offset", offset);

        if (!query.IncludeInactive)
            where.Add("p.IsActive = 1");

        if (query.CategoryId.HasValue)
        {
            where.Add("p.CategoryId = @CategoryId");
            parameters.Add("CategoryId", query.CategoryId.Value);
        }

        if (!string.IsNullOrWhiteSpace(query.SearchText))
        {
            var rawTerm = query.SearchText.Trim();
            var compact = new string(rawTerm.Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray());
            var gtin14 = (compact.Length is >= 8 and <= 14 && compact.All(char.IsAsciiDigit))
                ? compact.PadLeft(14, '0')
                : null;
            parameters.Add("Term", $"%{rawTerm}%");
            parameters.Add("CompactTerm", $"%{compact}%");
            parameters.Add("Gtin14", gtin14);
            where.Add("""
                (p.ProductName LIKE @Term COLLATE NOCASE
                 OR p.Sku LIKE @Term COLLATE NOCASE
                 OR p.PrimaryBarcode LIKE @Term COLLATE NOCASE
                 OR p.PrimaryBarcode LIKE @CompactTerm COLLATE NOCASE
                 OR EXISTS (
                     SELECT 1 FROM Barcodes bc
                     WHERE bc.ProductId = p.ProductId
                       AND (bc.Barcode LIKE @Term COLLATE NOCASE
                            OR bc.Barcode LIKE @CompactTerm COLLATE NOCASE
                            OR (@Gtin14 IS NOT NULL AND bc.NormalizedGtin14 = @Gtin14))
                 )
                 OR EXISTS (
                     SELECT 1 FROM ProductUnitConversions uc
                     WHERE uc.ProductId = p.ProductId
                       AND uc.IsActive = 1
                       AND (uc.Barcode LIKE @Term COLLATE NOCASE OR uc.Barcode LIKE @CompactTerm COLLATE NOCASE)
                 ))
                """);
        }

        const string availExpr = """
            COALESCE((
                SELECT SUM(b.RemainingQuantityMilli)
                FROM StockBatches b
                WHERE b.ProductId = p.ProductId
                  AND b.Status = 1
                  AND b.RemainingQuantityMilli > 0
                  AND (b.ExpiryDate IS NULL OR b.ExpiryDate >= @TodayLocal)
            ), 0)
            """;

        switch (query.StockFilter)
        {
            case StockStatusFilter.OutOfStock:
                where.Add($"{availExpr} <= 0");
                break;
            case StockStatusFilter.LowStock:
                where.Add($"{availExpr} > 0 AND p.ReorderLevelMilli > 0 AND {availExpr} <= p.ReorderLevelMilli");
                break;
            case StockStatusFilter.NeedsAttention:
                where.Add($"({availExpr} <= 0 OR (p.ReorderLevelMilli > 0 AND {availExpr} <= p.ReorderLevelMilli))");
                break;
            case StockStatusFilter.InStock:
                where.Add($"{availExpr} > 0 AND (p.ReorderLevelMilli <= 0 OR {availExpr} > p.ReorderLevelMilli)");
                break;
        }

        var whereSql = where.Count > 0 ? "WHERE " + string.Join(" AND ", where) : string.Empty;

        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var total = await conn.ExecuteScalarAsync<int>(
            $"SELECT COUNT(*) FROM Products p {whereSql};",
            parameters).ConfigureAwait(false);

        var rows = await conn.QueryAsync<ProductRow>(
            $"{ProductSelectSql} {whereSql} ORDER BY p.ProductName COLLATE NOCASE LIMIT @Limit OFFSET @Offset;",
            parameters).ConfigureAwait(false);

        return new PagedResult<Product>(rows.Select(r => r.ToEntity()).ToList(), total, page, pageSize);
    }

    public async Task<IReadOnlyList<Product>> GetAllForExportAsync(bool includeInactive = false, CancellationToken cancellationToken = default)
    {
        var whereSql = includeInactive ? string.Empty : "WHERE p.IsActive = 1";
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<ProductRow>(
            $"{ProductSelectSql} {whereSql} ORDER BY p.ProductName COLLATE NOCASE;",
            new { TodayLocal = TodayLocalString() }).ConfigureAwait(false);
        return rows.Select(r => r.ToEntity()).ToList();
    }

    public async Task<IReadOnlyList<Product>> SearchAllForPickerAsync(
        string? searchText = null,
        bool missingBarcodeOnly = false,
        bool includeInactive = false,
        CancellationToken cancellationToken = default)
    {
        var where = new List<string>();
        var parameters = new DynamicParameters();
        parameters.Add("TodayLocal", TodayLocalString());

        if (!includeInactive)
            where.Add("p.IsActive = 1");

        if (missingBarcodeOnly)
        {
            where.Add("""
                ((p.PrimaryBarcode IS NULL OR TRIM(p.PrimaryBarcode) = '')
                 AND NOT EXISTS (
                     SELECT 1 FROM Barcodes bc
                     WHERE bc.ProductId = p.ProductId
                       AND bc.IsActive = 1
                       AND TRIM(bc.Barcode) <> ''
                 ))
                """);
        }

        if (!string.IsNullOrWhiteSpace(searchText))
        {
            var rawTerm = searchText.Trim();
            var compact = new string(rawTerm.Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray());
            var gtin14 = NormalizeGtin14(rawTerm);
            parameters.Add("Term", $"%{rawTerm}%");
            parameters.Add("CompactTerm", $"%{compact}%");
            parameters.Add("Gtin14", gtin14);
            where.Add("""
                (p.ProductName LIKE @Term COLLATE NOCASE
                 OR p.Sku LIKE @Term COLLATE NOCASE
                 OR p.PrimaryBarcode LIKE @Term COLLATE NOCASE
                 OR p.PrimaryBarcode LIKE @CompactTerm COLLATE NOCASE
                 OR EXISTS (
                     SELECT 1 FROM Barcodes bc
                     WHERE bc.ProductId = p.ProductId
                       AND bc.IsActive = 1
                       AND (bc.Barcode LIKE @Term COLLATE NOCASE
                            OR bc.Barcode LIKE @CompactTerm COLLATE NOCASE
                            OR (@Gtin14 IS NOT NULL AND bc.NormalizedGtin14 = @Gtin14))
                 )
                 OR EXISTS (
                     SELECT 1 FROM ProductUnitConversions uc
                     WHERE uc.ProductId = p.ProductId
                       AND uc.IsActive = 1
                       AND (uc.Barcode LIKE @Term COLLATE NOCASE OR uc.Barcode LIKE @CompactTerm COLLATE NOCASE)
                 ))
                """);
        }

        var whereSql = where.Count > 0 ? "WHERE " + string.Join(" AND ", where) : string.Empty;

        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<ProductRow>(
            $"{ProductSelectSql} {whereSql} ORDER BY p.ProductName COLLATE NOCASE;",
            parameters).ConfigureAwait(false);
        return rows.Select(r => r.ToEntity()).ToList();
    }

    public async Task<int> BulkImportProductsAsync(
        IReadOnlyList<Product> products,
        IReadOnlyList<string>? newCategoryNames = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(products);
        var hasNewCategories = newCategoryNames is { Count: > 0 };
        if (products.Count == 0 && !hasNewCategories)
            return 0;

        var now = DateTime.UtcNow.ToString("O");
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var tx = conn.BeginTransaction(deferred: false);

        try
        {
            // 1. Load existing categories and create any missing categories from newCategoryNames
            var existingCategories = (await conn.QueryAsync<(long CategoryId, string Name)>(
                "SELECT CategoryId, Name FROM Categories;",
                transaction: tx).ConfigureAwait(false)).ToList();

            var categoriesByName = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            var validCategoryIds = new HashSet<long>();
            foreach (var (catId, catName) in existingCategories)
            {
                categoriesByName.TryAdd(catName.Trim(), catId);
                validCategoryIds.Add(catId);
            }

            if (newCategoryNames is not null)
            {
                foreach (var rawCat in newCategoryNames)
                {
                    if (string.IsNullOrWhiteSpace(rawCat)) continue;
                    var cleanCat = rawCat.Trim();
                    if (categoriesByName.ContainsKey(cleanCat)) continue;

                    var newCatId = await conn.ExecuteScalarAsync<long>(
                        """
                        INSERT INTO Categories (Name, Description, IsActive, CreatedAtUtc)
                        VALUES (@Name, NULL, 1, @Now);
                        SELECT last_insert_rowid();
                        """,
                        new { Name = cleanCat, Now = now },
                        transaction: tx).ConfigureAwait(false);

                    categoriesByName[cleanCat] = newCatId;
                    validCategoryIds.Add(newCatId);
                }
            }

            if (products.Count == 0)
            {
                await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
                return 0;
            }

            // 2. Load existing units for ID / Code resolution
            var existingUnits = (await conn.QueryAsync<(long UnitId, string Code)>(
                "SELECT UnitId, Code FROM Units;",
                transaction: tx).ConfigureAwait(false)).ToList();
            var validUnitIds = new HashSet<long>(existingUnits.Select(u => u.UnitId));
            var unitsByCode = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            foreach (var (unitId, code) in existingUnits)
            {
                unitsByCode.TryAdd(code.Trim(), unitId);
            }

            // 3. Validate all products and detect intra-batch duplicate SKUs and barcodes
            var errors = new List<string>();
            var batchSkus = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var batchBarcodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var batchGtin14s = new HashSet<string>(StringComparer.Ordinal);

            var normalized = new List<(Product Source, string Name, string Sku, string? Barcode, string? Gtin14, long CategoryId, long UnitId)>(products.Count);

            for (var i = 0; i < products.Count; i++)
            {
                var p = products[i];
                var rowNum = i + 1;

                var name = p.ProductName?.Trim() ?? string.Empty;
                var sku = p.Sku?.Trim() ?? string.Empty;
                var rawBarcode = string.IsNullOrWhiteSpace(p.PrimaryBarcode) ? null : p.PrimaryBarcode.Trim();
                var compactBarcode = rawBarcode is null ? null : new string(rawBarcode.Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray());
                var gtin14 = NormalizeGtin14(rawBarcode);

                if (string.IsNullOrEmpty(name))
                    errors.Add($"Row {rowNum}: Product name is required.");
                if (string.IsNullOrEmpty(sku))
                    errors.Add($"Row {rowNum}: SKU is required.");
                if (p.CostPriceMinor < 0)
                    errors.Add($"Row {rowNum} ({sku}): Cost price cannot be negative.");
                if (p.SellingPriceMinor < 0)
                    errors.Add($"Row {rowNum} ({sku}): Selling price cannot be negative.");
                if (p.ReorderLevelMilli < 0)
                    errors.Add($"Row {rowNum} ({sku}): Reorder level cannot be negative.");

                if (!string.IsNullOrEmpty(sku) && !batchSkus.Add(sku))
                    errors.Add($"Row {rowNum}: Duplicate SKU '{sku}' within import batch.");

                if (rawBarcode is not null)
                {
                    if (!batchBarcodes.Add(rawBarcode))
                    {
                        errors.Add($"Row {rowNum}: Duplicate barcode '{rawBarcode}' within import batch.");
                    }
                    else if (!string.IsNullOrEmpty(compactBarcode)
                             && !string.Equals(compactBarcode, rawBarcode, StringComparison.OrdinalIgnoreCase)
                             && !batchBarcodes.Add(compactBarcode))
                    {
                        errors.Add($"Row {rowNum}: Duplicate barcode '{rawBarcode}' within import batch.");
                    }

                    if (gtin14 is not null && !batchGtin14s.Add(gtin14))
                        errors.Add($"Row {rowNum}: Duplicate GTIN-14 barcode '{rawBarcode}' within import batch.");
                }

                long resolvedCategoryId = 0;
                if (p.CategoryId > 0)
                {
                    if (validCategoryIds.Contains(p.CategoryId))
                        resolvedCategoryId = p.CategoryId;
                    else
                        errors.Add($"Row {rowNum} ({sku}): CategoryId '{p.CategoryId}' does not exist.");
                }
                else if (!string.IsNullOrWhiteSpace(p.CategoryName))
                {
                    var catName = p.CategoryName.Trim();
                    if (categoriesByName.TryGetValue(catName, out var foundCatId))
                        resolvedCategoryId = foundCatId;
                    else
                        errors.Add($"Row {rowNum} ({sku}): Category '{catName}' does not exist.");
                }
                else
                {
                    errors.Add($"Row {rowNum} ({sku}): Category is required.");
                }

                long resolvedUnitId = 0;
                if (p.UnitId > 0)
                {
                    if (validUnitIds.Contains(p.UnitId))
                        resolvedUnitId = p.UnitId;
                    else
                        errors.Add($"Row {rowNum} ({sku}): UnitId '{p.UnitId}' does not exist.");
                }
                else if (!string.IsNullOrWhiteSpace(p.UnitCode))
                {
                    var unitCode = p.UnitCode.Trim();
                    if (unitsByCode.TryGetValue(unitCode, out var foundUnitId))
                        resolvedUnitId = foundUnitId;
                    else
                        errors.Add($"Row {rowNum} ({sku}): Unit '{unitCode}' does not exist.");
                }
                else
                {
                    errors.Add($"Row {rowNum} ({sku}): Unit is required.");
                }

                normalized.Add((p, name, sku, rawBarcode, gtin14, resolvedCategoryId, resolvedUnitId));
            }

            // 4. Validate all SKUs and barcodes against existing database inside the IMMEDIATE transaction
            const int chunkSize = 500;
            foreach (var skuChunk in batchSkus.Chunk(chunkSize))
            {
                var dupSkus = await conn.QueryAsync<string>(
                    "SELECT Sku FROM Products WHERE Sku IN @Skus;",
                    new { Skus = skuChunk },
                    transaction: tx).ConfigureAwait(false);
                foreach (var dupSku in dupSkus)
                    errors.Add($"SKU '{dupSku}' already exists in the database.");
            }

            foreach (var barcodeChunk in batchBarcodes.Chunk(chunkSize))
            {
                var dupBarcodes = await conn.QueryAsync<string>(
                    "SELECT Barcode FROM Barcodes WHERE Barcode IN @Codes;",
                    new { Codes = barcodeChunk },
                    transaction: tx).ConfigureAwait(false);
                foreach (var dupCode in dupBarcodes)
                    errors.Add($"Barcode '{dupCode}' already exists in the database.");

                var dupUnitBarcodes = await conn.QueryAsync<string>(
                    "SELECT Barcode FROM ProductUnitConversions WHERE IsActive = 1 AND Barcode IN @Codes;",
                    new { Codes = barcodeChunk },
                    transaction: tx).ConfigureAwait(false);
                foreach (var dupCode in dupUnitBarcodes)
                    errors.Add($"Barcode '{dupCode}' is already assigned to a unit conversion in the database.");

                var dupPrimaryBarcodes = await conn.QueryAsync<string>(
                    "SELECT PrimaryBarcode FROM Products WHERE PrimaryBarcode IS NOT NULL AND PrimaryBarcode COLLATE NOCASE IN @Codes;",
                    new { Codes = barcodeChunk },
                    transaction: tx).ConfigureAwait(false);
                foreach (var dupCode in dupPrimaryBarcodes)
                    errors.Add($"Barcode '{dupCode}' already exists on a product in the database.");
            }

            foreach (var gtinChunk in batchGtin14s.Chunk(chunkSize))
            {
                var dupGtins = await conn.QueryAsync<string>(
                    "SELECT NormalizedGtin14 FROM Barcodes WHERE NormalizedGtin14 IN @Gtin14s;",
                    new { Gtin14s = gtinChunk },
                    transaction: tx).ConfigureAwait(false);
                foreach (var dupGtin in dupGtins)
                    errors.Add($"Barcode matching GTIN-14 '{dupGtin}' already exists in the database.");
            }

            if (errors.Count > 0)
                throw new ValidationException(errors.Distinct(StringComparer.Ordinal));

            // 5. Insert all products + primary barcode rows atomically
            var imported = 0;
            foreach (var item in normalized)
            {
                var productId = await conn.ExecuteScalarAsync<long>(
                    """
                    INSERT INTO Products (
                        ProductName, Sku, PrimaryBarcode, CategoryId, UnitId,
                        CostPriceMinor, SellingPriceMinor, ReorderLevelMilli, IsActive,
                        CreatedAtUtc, UpdatedAtUtc
                    ) VALUES (
                        @ProductName, @Sku, @PrimaryBarcode, @CategoryId, @UnitId,
                        @CostPriceMinor, @SellingPriceMinor, @ReorderLevelMilli, @IsActive,
                        @Now, @Now
                    );
                    SELECT last_insert_rowid();
                    """,
                    new
                    {
                        ProductName = item.Name,
                        Sku = item.Sku,
                        PrimaryBarcode = item.Barcode,
                        CategoryId = item.CategoryId,
                        UnitId = item.UnitId,
                        item.Source.CostPriceMinor,
                        item.Source.SellingPriceMinor,
                        item.Source.ReorderLevelMilli,
                        IsActive = item.Source.IsActive ? 1 : 0,
                        Now = now
                    },
                    transaction: tx).ConfigureAwait(false);

                if (item.Barcode is not null)
                {
                    await conn.ExecuteAsync(
                        "INSERT INTO Barcodes (ProductId, Barcode, NormalizedGtin14, IsPrimary, CreatedAtUtc) VALUES (@ProductId, @Barcode, @Gtin14, 1, @Now);",
                        new
                        {
                            ProductId = productId,
                            Barcode = item.Barcode,
                            Gtin14 = item.Gtin14,
                            Now = now
                        },
                        transaction: tx).ConfigureAwait(false);
                }

                item.Source.ProductId = productId;
                item.Source.CategoryId = item.CategoryId;
                item.Source.UnitId = item.UnitId;
                imported++;
            }

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            return imported;
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex) when (ex.SqliteErrorCode == 19)
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw new ValidationException($"Bulk import failed due to a duplicate SKU or barcode ({ex.Message}).");
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    public async Task<IReadOnlyList<ProductBarcode>> GetBarcodesAsync(long productId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<BarcodeRow>(
            "SELECT * FROM Barcodes WHERE ProductId = @ProductId ORDER BY IsPrimary DESC, BarcodeId ASC;",
            new { ProductId = productId }).ConfigureAwait(false);
        return rows.Select(r => r.ToEntity()).ToList();
    }

    public async Task<long> CreateAsync(Product product, IReadOnlyList<string> additionalBarcodes, CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow.ToString("O");
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            var productId = await conn.ExecuteScalarAsync<long>(
                """
                INSERT INTO Products (
                    ProductName, Sku, PrimaryBarcode, CategoryId, UnitId,
                    CostPriceMinor, SellingPriceMinor, ReorderLevelMilli, IsActive,
                    CreatedAtUtc, UpdatedAtUtc
                ) VALUES (
                    @ProductName, @Sku, @PrimaryBarcode, @CategoryId, @UnitId,
                    @CostPriceMinor, @SellingPriceMinor, @ReorderLevelMilli, @IsActive,
                    @Now, @Now
                );
                SELECT last_insert_rowid();
                """,
                new
                {
                    product.ProductName,
                    product.Sku,
                    product.PrimaryBarcode,
                    product.CategoryId,
                    product.UnitId,
                    product.CostPriceMinor,
                    product.SellingPriceMinor,
                    product.ReorderLevelMilli,
                    IsActive = product.IsActive ? 1 : 0,
                    Now = now
                },
                transaction: tx).ConfigureAwait(false);

            var allBarcodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrWhiteSpace(product.PrimaryBarcode))
            {
                var primary = product.PrimaryBarcode.Trim();
                allBarcodes.Add(primary);
                await conn.ExecuteAsync(
                    "INSERT INTO Barcodes (ProductId, Barcode, NormalizedGtin14, IsPrimary, CreatedAtUtc) VALUES (@ProductId, @Barcode, @Gtin14, 1, @Now);",
                    new { ProductId = productId, Barcode = primary, Gtin14 = NormalizeGtin14(primary), Now = now },
                    transaction: tx).ConfigureAwait(false);
            }

            foreach (var raw in additionalBarcodes)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                var code = raw.Trim();
                if (!allBarcodes.Add(code)) continue;
                await conn.ExecuteAsync(
                    "INSERT INTO Barcodes (ProductId, Barcode, NormalizedGtin14, IsPrimary, CreatedAtUtc) VALUES (@ProductId, @Barcode, @Gtin14, 0, @Now);",
                    new { ProductId = productId, Barcode = code, Gtin14 = NormalizeGtin14(code), Now = now },
                    transaction: tx).ConfigureAwait(false);
            }

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            return productId;
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex) when (ex.SqliteErrorCode == 19)
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw new DuplicateKeyException($"A product with the same SKU or barcode already exists ({ex.Message}).", ex);
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    public async Task UpdateAsync(Product product, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = DateTime.UtcNow.ToString("O");
            await conn.ExecuteAsync(
                """
                UPDATE Products
                SET ProductName = @ProductName,
                    Sku = @Sku,
                    PrimaryBarcode = @PrimaryBarcode,
                    CategoryId = @CategoryId,
                    UnitId = @UnitId,
                    CostPriceMinor = @CostPriceMinor,
                    SellingPriceMinor = @SellingPriceMinor,
                    ReorderLevelMilli = @ReorderLevelMilli,
                    IsActive = @IsActive,
                    UpdatedAtUtc = @Now
                WHERE ProductId = @ProductId;
                """,
                new
                {
                    product.ProductId,
                    product.ProductName,
                    product.Sku,
                    product.PrimaryBarcode,
                    product.CategoryId,
                    product.UnitId,
                    product.CostPriceMinor,
                    product.SellingPriceMinor,
                    product.ReorderLevelMilli,
                    IsActive = product.IsActive ? 1 : 0,
                    Now = now
                },
                transaction: tx).ConfigureAwait(false);

            await conn.ExecuteAsync(
                "UPDATE Barcodes SET IsPrimary = 0 WHERE ProductId = @ProductId;",
                new { product.ProductId },
                transaction: tx).ConfigureAwait(false);

            if (!string.IsNullOrWhiteSpace(product.PrimaryBarcode))
            {
                var exists = await conn.ExecuteScalarAsync<long>(
                    "SELECT COUNT(*) FROM Barcodes WHERE ProductId = @ProductId AND Barcode = @Barcode COLLATE NOCASE;",
                    new { product.ProductId, Barcode = product.PrimaryBarcode.Trim() },
                    transaction: tx).ConfigureAwait(false);

                if (exists > 0)
                {
                    await conn.ExecuteAsync(
                        "UPDATE Barcodes SET IsPrimary = 1, NormalizedGtin14 = @Gtin14 WHERE ProductId = @ProductId AND Barcode = @Barcode COLLATE NOCASE;",
                        new { product.ProductId, Barcode = product.PrimaryBarcode.Trim(), Gtin14 = NormalizeGtin14(product.PrimaryBarcode.Trim()) },
                        transaction: tx).ConfigureAwait(false);
                }
                else
                {
                    await conn.ExecuteAsync(
                        "INSERT INTO Barcodes (ProductId, Barcode, NormalizedGtin14, IsPrimary, CreatedAtUtc) VALUES (@ProductId, @Barcode, @Gtin14, 1, @Now);",
                        new { product.ProductId, Barcode = product.PrimaryBarcode.Trim(), Gtin14 = NormalizeGtin14(product.PrimaryBarcode.Trim()), Now = now },
                        transaction: tx).ConfigureAwait(false);
                }
            }

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex) when (ex.SqliteErrorCode == 19)
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw new DuplicateKeyException($"SKU or barcode already exists ({ex.Message}).", ex);
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    public async Task AddBarcodeAsync(long productId, string barcode, bool isPrimary = false, CancellationToken cancellationToken = default)
    {
        var code = barcode.Trim();
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (isPrimary)
            {
                await conn.ExecuteAsync(
                    "UPDATE Barcodes SET IsPrimary = 0 WHERE ProductId = @ProductId;",
                    new { ProductId = productId },
                    transaction: tx).ConfigureAwait(false);
                await conn.ExecuteAsync(
                    "UPDATE Products SET PrimaryBarcode = @Barcode, UpdatedAtUtc = @Now WHERE ProductId = @ProductId;",
                    new { ProductId = productId, Barcode = code, Now = DateTime.UtcNow.ToString("O") },
                    transaction: tx).ConfigureAwait(false);
            }

            await conn.ExecuteAsync(
                "INSERT INTO Barcodes (ProductId, Barcode, NormalizedGtin14, IsPrimary, CreatedAtUtc) VALUES (@ProductId, @Barcode, @Gtin14, @IsPrimary, @Now);",
                new { ProductId = productId, Barcode = code, Gtin14 = NormalizeGtin14(code), IsPrimary = isPrimary ? 1 : 0, Now = DateTime.UtcNow.ToString("O") },
                transaction: tx).ConfigureAwait(false);

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex) when (ex.SqliteErrorCode == 19)
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw new DuplicateKeyException($"Barcode '{code}' is already registered.", ex);
        }
    }

    public async Task SetPrimaryBarcodeAsync(long productId, string barcode, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(barcode))
            throw new ValidationException("Barcode cannot be empty.");

        var clean = barcode.Trim();
        var compact = new string(clean.Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray());
        var hasDistinctCompact = !string.IsNullOrEmpty(compact) && !string.Equals(compact, clean, StringComparison.OrdinalIgnoreCase);
        var gtin14 = NormalizeGtin14(clean);
        var now = DateTime.UtcNow.ToString("O");

        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = conn.BeginTransaction(deferred: false);
        try
        {
            var productExists = await conn.ExecuteScalarAsync<long>(
                "SELECT EXISTS (SELECT 1 FROM Products WHERE ProductId = @ProductId);",
                new { ProductId = productId },
                transaction: tx).ConfigureAwait(false);
            if (productExists == 0)
                throw new EntityNotFoundException("Product", productId);

            var p = new { ProductId = productId, Barcode = clean, Compact = compact, Gtin14 = gtin14 };

            var barcodeSql = hasDistinctCompact
                ? "SELECT EXISTS (SELECT 1 FROM Barcodes WHERE (Barcode = @Barcode COLLATE NOCASE OR Barcode = @Compact COLLATE NOCASE) AND ProductId <> @ProductId);"
                : "SELECT EXISTS (SELECT 1 FROM Barcodes WHERE Barcode = @Barcode COLLATE NOCASE AND ProductId <> @ProductId);";
            if (await conn.ExecuteScalarAsync<long>(barcodeSql, p, transaction: tx).ConfigureAwait(false) > 0)
                throw new DuplicateKeyException($"Barcode '{clean}' is already assigned to another product.");

            if (gtin14 is not null)
            {
                var gtinExists = await conn.ExecuteScalarAsync<long>(
                    "SELECT EXISTS (SELECT 1 FROM Barcodes WHERE NormalizedGtin14 = @Gtin14 AND ProductId <> @ProductId);",
                    p,
                    transaction: tx).ConfigureAwait(false);
                if (gtinExists > 0)
                    throw new DuplicateKeyException($"Barcode '{clean}' is already assigned to another product.");
            }

            var ucSql = hasDistinctCompact
                ? "SELECT EXISTS (SELECT 1 FROM ProductUnitConversions WHERE IsActive = 1 AND (Barcode = @Barcode COLLATE NOCASE OR Barcode = @Compact COLLATE NOCASE) AND ProductId <> @ProductId);"
                : "SELECT EXISTS (SELECT 1 FROM ProductUnitConversions WHERE IsActive = 1 AND Barcode = @Barcode COLLATE NOCASE AND ProductId <> @ProductId);";
            if (await conn.ExecuteScalarAsync<long>(ucSql, p, transaction: tx).ConfigureAwait(false) > 0)
                throw new DuplicateKeyException($"Barcode '{clean}' is already assigned to another product.");

            var primarySql = hasDistinctCompact
                ? "SELECT EXISTS (SELECT 1 FROM Products WHERE (PrimaryBarcode = @Barcode COLLATE NOCASE OR PrimaryBarcode = @Compact COLLATE NOCASE) AND ProductId <> @ProductId);"
                : "SELECT EXISTS (SELECT 1 FROM Products WHERE PrimaryBarcode = @Barcode COLLATE NOCASE AND ProductId <> @ProductId);";
            if (await conn.ExecuteScalarAsync<long>(primarySql, p, transaction: tx).ConfigureAwait(false) > 0)
                throw new DuplicateKeyException($"Barcode '{clean}' is already assigned to another product.");

            var existingBarcodeId = await conn.ExecuteScalarAsync<long?>(
                "SELECT BarcodeId FROM Barcodes WHERE ProductId = @ProductId AND Barcode = @Barcode COLLATE NOCASE LIMIT 1;",
                new { ProductId = productId, Barcode = clean },
                transaction: tx).ConfigureAwait(false);

            await conn.ExecuteAsync(
                "UPDATE Barcodes SET IsPrimary = 0 WHERE ProductId = @ProductId;",
                new { ProductId = productId },
                transaction: tx).ConfigureAwait(false);

            if (existingBarcodeId.HasValue)
            {
                await conn.ExecuteAsync(
                    "UPDATE Barcodes SET Barcode = @Barcode, NormalizedGtin14 = @Gtin14, IsPrimary = 1, IsActive = 1 WHERE BarcodeId = @BarcodeId;",
                    new { BarcodeId = existingBarcodeId.Value, Barcode = clean, Gtin14 = gtin14 },
                    transaction: tx).ConfigureAwait(false);
            }
            else
            {
                await conn.ExecuteAsync(
                    "INSERT INTO Barcodes (ProductId, Barcode, NormalizedGtin14, IsPrimary, CreatedAtUtc) VALUES (@ProductId, @Barcode, @Gtin14, 1, @Now);",
                    new { ProductId = productId, Barcode = clean, Gtin14 = gtin14, Now = now },
                    transaction: tx).ConfigureAwait(false);
            }

            await conn.ExecuteAsync(
                "UPDATE Products SET PrimaryBarcode = @Barcode, UpdatedAtUtc = @Now WHERE ProductId = @ProductId;",
                new { ProductId = productId, Barcode = clean, Now = now },
                transaction: tx).ConfigureAwait(false);

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex) when (ex.SqliteErrorCode == 19)
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw new DuplicateKeyException($"Barcode '{clean}' is already assigned to another product.", ex);
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    public async Task RemoveBarcodeAsync(long barcodeId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = conn.BeginTransaction(deferred: false);
        try
        {
            var row = await conn.QuerySingleOrDefaultAsync<RemoveBarcodeRow>(
                """
                SELECT b.BarcodeId, b.ProductId, b.Barcode, b.IsPrimary, p.PrimaryBarcode
                FROM Barcodes b
                INNER JOIN Products p ON p.ProductId = b.ProductId
                WHERE b.BarcodeId = @BarcodeId;
                """,
                new { BarcodeId = barcodeId },
                transaction: tx).ConfigureAwait(false);

            if (row is null)
            {
                await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
                return;
            }

            var wasPrimary = row.IsPrimary != 0
                || (!string.IsNullOrWhiteSpace(row.PrimaryBarcode)
                    && string.Equals(row.PrimaryBarcode.Trim(), row.Barcode.Trim(), StringComparison.OrdinalIgnoreCase));

            await conn.ExecuteAsync(
                "DELETE FROM Barcodes WHERE BarcodeId = @BarcodeId;",
                new { BarcodeId = barcodeId },
                transaction: tx).ConfigureAwait(false);

            if (wasPrimary)
            {
                var now = DateTime.UtcNow.ToString("O");
                var next = await conn.QuerySingleOrDefaultAsync<NextBarcodeRow>(
                    """
                    SELECT BarcodeId, Barcode
                    FROM Barcodes
                    WHERE ProductId = @ProductId AND IsActive = 1
                    ORDER BY BarcodeId ASC
                    LIMIT 1;
                    """,
                    new { row.ProductId },
                    transaction: tx).ConfigureAwait(false);

                await conn.ExecuteAsync(
                    "UPDATE Barcodes SET IsPrimary = 0 WHERE ProductId = @ProductId;",
                    new { row.ProductId },
                    transaction: tx).ConfigureAwait(false);

                if (next is not null)
                {
                    await conn.ExecuteAsync(
                        "UPDATE Barcodes SET IsPrimary = 1 WHERE BarcodeId = @NextId;",
                        new { NextId = next.BarcodeId },
                        transaction: tx).ConfigureAwait(false);
                    await conn.ExecuteAsync(
                        "UPDATE Products SET PrimaryBarcode = @NextBarcode, UpdatedAtUtc = @Now WHERE ProductId = @ProductId;",
                        new { row.ProductId, NextBarcode = next.Barcode, Now = now },
                        transaction: tx).ConfigureAwait(false);
                }
                else
                {
                    await conn.ExecuteAsync(
                        "UPDATE Products SET PrimaryBarcode = NULL, UpdatedAtUtc = @Now WHERE ProductId = @ProductId;",
                        new { row.ProductId, Now = now },
                        transaction: tx).ConfigureAwait(false);
                }
            }

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    public async Task SetActiveAsync(long productId, bool isActive, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await conn.ExecuteAsync(
            "UPDATE Products SET IsActive = @IsActive, UpdatedAtUtc = @Now WHERE ProductId = @ProductId;",
            new { ProductId = productId, IsActive = isActive ? 1 : 0, Now = DateTime.UtcNow.ToString("O") }).ConfigureAwait(false);
    }

    public async Task<bool> SkuExistsAsync(string sku, long? excludeProductId = null, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var sql = excludeProductId.HasValue
            ? "SELECT COUNT(*) FROM Products WHERE Sku = @Sku COLLATE NOCASE AND ProductId <> @ExcludeId;"
            : "SELECT COUNT(*) FROM Products WHERE Sku = @Sku COLLATE NOCASE;";
        return await conn.ExecuteScalarAsync<long>(sql, new { Sku = sku.Trim(), ExcludeId = excludeProductId }).ConfigureAwait(false) > 0;
    }

    public async Task<bool> BarcodeExistsAsync(string barcode, long? excludeProductId = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(barcode))
            return false;

        var clean = barcode.Trim();
        var compact = new string(clean.Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray());
        var hasDistinctCompact = !string.IsNullOrEmpty(compact) && !string.Equals(compact, clean, StringComparison.OrdinalIgnoreCase);
        var gtin14 = NormalizeGtin14(clean);

        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var p = new { Barcode = clean, Compact = compact, Gtin14 = gtin14, ExcludeId = excludeProductId };

        // 1. Barcodes.Barcode (indexed via idx_barcodes_code)
        var barcodeSql = excludeProductId.HasValue
            ? (hasDistinctCompact
                ? "SELECT EXISTS (SELECT 1 FROM Barcodes WHERE (Barcode = @Barcode COLLATE NOCASE OR Barcode = @Compact COLLATE NOCASE) AND ProductId <> @ExcludeId);"
                : "SELECT EXISTS (SELECT 1 FROM Barcodes WHERE Barcode = @Barcode COLLATE NOCASE AND ProductId <> @ExcludeId);")
            : (hasDistinctCompact
                ? "SELECT EXISTS (SELECT 1 FROM Barcodes WHERE Barcode = @Barcode COLLATE NOCASE OR Barcode = @Compact COLLATE NOCASE);"
                : "SELECT EXISTS (SELECT 1 FROM Barcodes WHERE Barcode = @Barcode COLLATE NOCASE);");

        if (await conn.ExecuteScalarAsync<long>(barcodeSql, p).ConfigureAwait(false) > 0)
            return true;

        // 2. Barcodes.NormalizedGtin14 (indexed via idx_barcodes_gtin14)
        if (gtin14 is not null)
        {
            var gtinSql = excludeProductId.HasValue
                ? "SELECT EXISTS (SELECT 1 FROM Barcodes WHERE NormalizedGtin14 = @Gtin14 AND ProductId <> @ExcludeId);"
                : "SELECT EXISTS (SELECT 1 FROM Barcodes WHERE NormalizedGtin14 = @Gtin14);";

            if (await conn.ExecuteScalarAsync<long>(gtinSql, p).ConfigureAwait(false) > 0)
                return true;
        }

        // 3. ProductUnitConversions.Barcode (IsActive = 1, indexed via idx_unitconv_barcode)
        var ucSql = excludeProductId.HasValue
            ? (hasDistinctCompact
                ? "SELECT EXISTS (SELECT 1 FROM ProductUnitConversions WHERE IsActive = 1 AND (Barcode = @Barcode COLLATE NOCASE OR Barcode = @Compact COLLATE NOCASE) AND ProductId <> @ExcludeId);"
                : "SELECT EXISTS (SELECT 1 FROM ProductUnitConversions WHERE IsActive = 1 AND Barcode = @Barcode COLLATE NOCASE AND ProductId <> @ExcludeId);")
            : (hasDistinctCompact
                ? "SELECT EXISTS (SELECT 1 FROM ProductUnitConversions WHERE IsActive = 1 AND (Barcode = @Barcode COLLATE NOCASE OR Barcode = @Compact COLLATE NOCASE));"
                : "SELECT EXISTS (SELECT 1 FROM ProductUnitConversions WHERE IsActive = 1 AND Barcode = @Barcode COLLATE NOCASE);");

        if (await conn.ExecuteScalarAsync<long>(ucSql, p).ConfigureAwait(false) > 0)
            return true;

        // 4. Fallback: Products.PrimaryBarcode (legacy products without a Barcodes row)
        var primarySql = excludeProductId.HasValue
            ? (hasDistinctCompact
                ? "SELECT EXISTS (SELECT 1 FROM Products WHERE (PrimaryBarcode = @Barcode COLLATE NOCASE OR PrimaryBarcode = @Compact COLLATE NOCASE) AND ProductId <> @ExcludeId);"
                : "SELECT EXISTS (SELECT 1 FROM Products WHERE PrimaryBarcode = @Barcode COLLATE NOCASE AND ProductId <> @ExcludeId);")
            : (hasDistinctCompact
                ? "SELECT EXISTS (SELECT 1 FROM Products WHERE PrimaryBarcode = @Barcode COLLATE NOCASE OR PrimaryBarcode = @Compact COLLATE NOCASE);"
                : "SELECT EXISTS (SELECT 1 FROM Products WHERE PrimaryBarcode = @Barcode COLLATE NOCASE);");

        return await conn.ExecuteScalarAsync<long>(primarySql, p).ConfigureAwait(false) > 0;
    }

    private sealed class ProductRow
    {
        public long ProductId { get; set; }
        public string ProductName { get; set; } = string.Empty;
        public string Sku { get; set; } = string.Empty;
        public string? PrimaryBarcode { get; set; }
        public long CategoryId { get; set; }
        public long UnitId { get; set; }
        public long CostPriceMinor { get; set; }
        public long SellingPriceMinor { get; set; }
        public long ReorderLevelMilli { get; set; }
        public long IsActive { get; set; }
        public string CreatedAtUtc { get; set; } = string.Empty;
        public string UpdatedAtUtc { get; set; } = string.Empty;
        public string? CategoryName { get; set; }
        public string? UnitCode { get; set; }
        public long UnitAllowsDecimal { get; set; }
        public long AvailableStockMilli { get; set; }

        public Product ToEntity() => new()
        {
            ProductId = ProductId,
            ProductName = ProductName,
            Sku = Sku,
            PrimaryBarcode = PrimaryBarcode,
            CategoryId = CategoryId,
            UnitId = UnitId,
            CostPriceMinor = CostPriceMinor,
            SellingPriceMinor = SellingPriceMinor,
            ReorderLevelMilli = ReorderLevelMilli,
            IsActive = IsActive != 0,
            CreatedAtUtc = DateTime.Parse(CreatedAtUtc, null, DateTimeStyles.RoundtripKind),
            UpdatedAtUtc = DateTime.Parse(UpdatedAtUtc, null, DateTimeStyles.RoundtripKind),
            CategoryName = CategoryName,
            UnitCode = UnitCode,
            UnitAllowsDecimal = UnitAllowsDecimal != 0,
            AvailableStockMilli = AvailableStockMilli
        };
    }

    private sealed class BarcodeRow
    {
        public long BarcodeId { get; set; }
        public long ProductId { get; set; }
        public string Barcode { get; set; } = string.Empty;
        public long IsPrimary { get; set; }
        public string CreatedAtUtc { get; set; } = string.Empty;

        public ProductBarcode ToEntity() => new()
        {
            BarcodeId = BarcodeId,
            ProductId = ProductId,
            Barcode = Barcode,
            IsPrimary = IsPrimary != 0,
            CreatedAtUtc = DateTime.Parse(CreatedAtUtc, null, DateTimeStyles.RoundtripKind)
        };
    }

    private sealed class RemoveBarcodeRow
    {
        public long BarcodeId { get; set; }
        public long ProductId { get; set; }
        public string Barcode { get; set; } = string.Empty;
        public long IsPrimary { get; set; }
        public string? PrimaryBarcode { get; set; }
    }

    private sealed class NextBarcodeRow
    {
        public long BarcodeId { get; set; }
        public string Barcode { get; set; } = string.Empty;
    }
}
