namespace RetailPOS.Core.Entities;

public sealed class Category
{
    public long CategoryId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class Unit
{
    public long UnitId { get; set; }
    public string Code { get; set; } = string.Empty;       // e.g. PCS, KG, L
    public string Name { get; set; } = string.Empty;       // e.g. Piece, Kilogram, Litre
    public bool AllowsDecimal { get; set; }
}

public sealed class Product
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
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }

    // Optional joined display fields for list queries
    public string? CategoryName { get; set; }
    public string? UnitCode { get; set; }
    public bool UnitAllowsDecimal { get; set; }
    public long AvailableStockMilli { get; set; }
}

public sealed class ProductBarcode
{
    public long BarcodeId { get; set; }
    public long ProductId { get; set; }
    public string Barcode { get; set; } = string.Empty;
    public bool IsPrimary { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}
