using RetailPOS.Core.Enums;

namespace RetailPOS.Core.Entities;

public sealed class Supplier
{
    public long SupplierId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? ContactName { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Address { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class Purchase
{
    public long PurchaseId { get; set; }
    public string ReferenceNumber { get; set; } = string.Empty;
    public long? SupplierId { get; set; }
    public DateTime PurchaseDateUtc { get; set; }
    public long TotalCostMinor { get; set; }
    public string? Notes { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class PurchaseItem
{
    public long PurchaseItemId { get; set; }
    public long PurchaseId { get; set; }
    public long ProductId { get; set; }
    public long QuantityMilli { get; set; }
    public long UnitCostMinor { get; set; }
    public long TotalCostMinor { get; set; }
    public string? BatchNumber { get; set; }
    public DateTime? ManufacturingDate { get; set; }
    public DateTime? ExpiryDate { get; set; }
}

public sealed class StockBatch
{
    public long BatchId { get; set; }
    public string BatchNumber { get; set; } = string.Empty;
    public long ProductId { get; set; }
    public long? SupplierId { get; set; }
    public long? PurchaseId { get; set; }
    public string? PurchaseReference { get; set; }
    public long ReceivedQuantityMilli { get; set; }
    public long RemainingQuantityMilli { get; set; }
    public long UnitCostMinor { get; set; }
    public DateTime? ManufacturingDate { get; set; }
    public DateTime? ExpiryDate { get; set; }
    public DateTime ReceivedAtUtc { get; set; }
    public BatchStatus Status { get; set; } = BatchStatus.Active;

    // Optional display fields
    public string? ProductName { get; set; }
    public string? Sku { get; set; }
    public string? SupplierName { get; set; }

    public ExpiryStatus GetExpiryStatus(DateTime todayLocal)
    {
        if (!ExpiryDate.HasValue) return ExpiryStatus.NoExpiry;
        var days = (ExpiryDate.Value.Date - todayLocal.Date).Days;
        if (days < 0) return ExpiryStatus.Expired;
        if (days <= 7) return ExpiryStatus.Critical;
        if (days <= 30) return ExpiryStatus.Warning;
        if (days <= 60) return ExpiryStatus.Upcoming;
        return ExpiryStatus.Normal;
    }

    public bool IsSellable(DateTime todayLocal) =>
        Status == BatchStatus.Active
        && RemainingQuantityMilli > 0
        && (!ExpiryDate.HasValue || ExpiryDate.Value.Date >= todayLocal.Date);
}

public sealed class StockMovement
{
    public long MovementId { get; set; }
    public long ProductId { get; set; }
    public long? BatchId { get; set; }
    public StockMovementType MovementType { get; set; }
    /// <summary>Positive for stock in, negative for stock out.</summary>
    public long QuantityChangeMilli { get; set; }
    public long UnitCostMinor { get; set; }
    public string? ReferenceType { get; set; }
    public string? ReferenceId { get; set; }
    public string? Reason { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public long? CreatedByUserId { get; set; }
}
