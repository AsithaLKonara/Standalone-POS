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
        var clean = barcode.Trim();
        var compact = new string(clean.Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray());
        var gtin14 = (compact.Length is >= 8 and <= 14 && compact.All(char.IsAsciiDigit))
            ? compact.PadLeft(14, '0')
            : null;

        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var row = await conn.QuerySingleOrDefaultAsync<ProductRow>(
            $"""
            {ProductSelectSql}
            WHERE p.IsActive = 1 AND (
                EXISTS (SELECT 1 FROM Barcodes bc WHERE bc.ProductId = p.ProductId AND (bc.Barcode = @Barcode COLLATE NOCASE OR bc.Barcode = @Compact COLLATE NOCASE OR (@Gtin14 IS NOT NULL AND bc.NormalizedGtin14 = @Gtin14)))
                OR EXISTS (SELECT 1 FROM ProductUnitConversions uc WHERE uc.ProductId = p.ProductId AND uc.IsActive = 1 AND (uc.Barcode = @Barcode COLLATE NOCASE OR uc.Barcode = @Compact COLLATE NOCASE))
            )
            LIMIT 1;
            """,
            new { Barcode = clean, Compact = compact, Gtin14 = gtin14, TodayLocal = TodayLocalString() }).ConfigureAwait(false);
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

    public async Task RemoveBarcodeAsync(long barcodeId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await conn.ExecuteAsync("DELETE FROM Barcodes WHERE BarcodeId = @BarcodeId;", new { BarcodeId = barcodeId }).ConfigureAwait(false);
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
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var sql = excludeProductId.HasValue
            ? "SELECT COUNT(*) FROM Barcodes WHERE Barcode = @Barcode COLLATE NOCASE AND ProductId <> @ExcludeId;"
            : "SELECT COUNT(*) FROM Barcodes WHERE Barcode = @Barcode COLLATE NOCASE;";
        return await conn.ExecuteScalarAsync<long>(sql, new { Barcode = barcode.Trim(), ExcludeId = excludeProductId }).ConfigureAwait(false) > 0;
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
}
