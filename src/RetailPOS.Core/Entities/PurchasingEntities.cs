using RetailPOS.Core.Enums;

namespace RetailPOS.Core.Entities;

public sealed class PurchaseOrder
{
    public long PurchaseId { get; set; }
    public string ReferenceNumber { get; set; } = string.Empty;
    public long? SupplierId { get; set; }
    public string? SupplierName { get; set; }
    public DateTime PurchaseDateUtc { get; set; }
    public long TotalCostMinor { get; set; }
    public string? Notes { get; set; }
    public PurchaseOrderStatus Status { get; set; } = PurchaseOrderStatus.Draft;
    public long? ApprovedByUserId { get; set; }
    public DateTime? ApprovedAtUtc { get; set; }
    public string? SupplierInvoiceNumber { get; set; }
    public DateTime? DueDate { get; set; }
    public long PaidAmountMinor { get; set; }
    public SupplierPaymentStatus PaymentStatus { get; set; } = SupplierPaymentStatus.Unpaid;
    public DateTime CreatedAtUtc { get; set; }

    public List<PurchaseOrderItem> Items { get; set; } = new();
}

public sealed class PurchaseOrderItem
{
    public long PurchaseItemId { get; set; }
    public long PurchaseId { get; set; }
    public long ProductId { get; set; }
    public string? ProductName { get; set; }
    public string? Sku { get; set; }
    public long QuantityMilli { get; set; }
    public long ReceivedQuantityMilli { get; set; }
    public long RemainingQuantityMilli => Math.Max(0L, QuantityMilli - ReceivedQuantityMilli);
    public long UnitCostMinor { get; set; }
    public long TotalCostMinor { get; set; }
    public string? BatchNumber { get; set; }
    public DateTime? ExpiryDate { get; set; }
}

public sealed record GoodsReceiptItemInput(
    long PurchaseItemId,
    long ProductId,
    long ReceivedQuantityMilli,
    long UnitCostMinor,
    string? BatchNumber,
    DateTime? ExpiryDate);

public sealed class GoodsReceipt
{
    public long GoodsReceiptId { get; set; }
    public string GrnNumber { get; set; } = string.Empty;
    public long PurchaseId { get; set; }
    public long? SupplierId { get; set; }
    public string? SupplierInvoiceNumber { get; set; }
    public DateTime ReceivedDateUtc { get; set; }
    public long TotalCostMinor { get; set; }
    public long? ReceivedByUserId { get; set; }
    public string? Notes { get; set; }
}

public sealed class SupplierInvoice
{
    public long InvoiceId { get; set; }
    public string InvoiceNumber { get; set; } = string.Empty;
    public long? SupplierId { get; set; }
    public string? SupplierName { get; set; }
    public long? PurchaseId { get; set; }
    public long? GoodsReceiptId { get; set; }
    public string InvoiceDate { get; set; } = string.Empty;
    public string? DueDate { get; set; }
    public long TotalAmountMinor { get; set; }
    public long PaidAmountMinor { get; set; }
    public long BalanceDueMinor => Math.Max(0L, TotalAmountMinor - PaidAmountMinor);
    public SupplierPaymentStatus Status { get; set; } = SupplierPaymentStatus.Unpaid;
    public DateTime CreatedAtUtc { get; set; }
}

public sealed record ReorderSuggestion(
    long ProductId,
    string Sku,
    string ProductName,
    string UnitCode,
    long AvailableStockMilli,
    long ReorderLevelMilli,
    long SuggestedOrderMilli,
    long UnitCostMinor);

public sealed class StockLocation
{
    public long LocationId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class StockCount
{
    public long StockCountId { get; set; }
    public string CountNumber { get; set; } = string.Empty;
    public long LocationId { get; set; }
    public string? LocationName { get; set; }
    public StockCountStatus Status { get; set; } = StockCountStatus.Open;
    public string? Notes { get; set; }
    public long? CreatedByUserId { get; set; }
    public long? ReconciledByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? ReconciledAtUtc { get; set; }
    public List<StockCountItem> Items { get; set; } = new();
}

public sealed class StockCountItem
{
    public long StockCountItemId { get; set; }
    public long StockCountId { get; set; }
    public long ProductId { get; set; }
    public string? ProductName { get; set; }
    public long BatchId { get; set; }
    public string? BatchNumber { get; set; }
    public long SystemQuantityMilli { get; set; }
    public long CountedQuantityMilli { get; set; }
    public long VarianceQuantityMilli { get; set; }
    public string? Reason { get; set; }
}
