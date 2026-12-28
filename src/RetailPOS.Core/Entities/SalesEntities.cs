using RetailPOS.Core.Enums;

namespace RetailPOS.Core.Entities;

public sealed class Sale
{
    public long SaleId { get; set; }
    public string TransactionId { get; set; } = string.Empty;
    public string ReceiptNumber { get; set; } = string.Empty;
    public string StoreId { get; set; } = "STORE-01";
    public string TerminalId { get; set; } = "TERM-01";
    public string IdempotencyKey { get; set; } = string.Empty;
    public string SaleDateLocal { get; set; } = string.Empty; // YYYY-MM-DD in local time for business reporting
    public DateTime CreatedAtUtc { get; set; }
    public long CashierUserId { get; set; }
    public long SubtotalMinor { get; set; }
    public long ItemDiscountTotalMinor { get; set; }
    public DiscountType BillDiscountType { get; set; } = DiscountType.None;
    public decimal BillDiscountValue { get; set; }
    public long BillDiscountMinor { get; set; }
    public long CardSurchargeMinor { get; set; }
    public long TotalMinor { get; set; }
    public long TotalCogsMinor { get; set; }
    public long PaidTotalMinor { get; set; }
    public long ChangeMinor { get; set; }
    public SaleStatus Status { get; set; } = SaleStatus.Completed;
    public string? Notes { get; set; }
    public long? CashSessionId { get; set; }
    public long? CustomerId { get; set; }
    public long TaxTotalMinor { get; set; }
    public DateTime? VoidedAtUtc { get; set; }
    public long? VoidedByUserId { get; set; }
    public string? VoidReason { get; set; }

    public List<SaleItem> Items { get; set; } = new();
    public List<Payment> Payments { get; set; } = new();
}

public sealed class SaleItem
{
    public long SaleItemId { get; set; }
    public long SaleId { get; set; }
    public long ProductId { get; set; }
    // Snapshot fields so historical receipts remain accurate after product edits
    public string ProductName { get; set; } = string.Empty;
    public string Sku { get; set; } = string.Empty;
    public string UnitCode { get; set; } = "PCS";
    public long QuantityMilli { get; set; }
    public long UnitPriceMinor { get; set; }
    public DiscountType DiscountType { get; set; } = DiscountType.None;
    public decimal DiscountValue { get; set; }
    public long DiscountMinor { get; set; }
    public long LineTotalMinor { get; set; }
    public long CogsMinor { get; set; }

    public List<SaleBatchAllocation> BatchAllocations { get; set; } = new();
}

public sealed class SaleBatchAllocation
{
    public long AllocationId { get; set; }
    public long SaleItemId { get; set; }
    public long BatchId { get; set; }
    public long QuantityMilli { get; set; }
    public long UnitCostMinor { get; set; }
    public long TotalCostMinor { get; set; }
}

public sealed class Payment
{
    public long PaymentId { get; set; }
    public long SaleId { get; set; }
    public PaymentMethod Method { get; set; }
    public long AmountMinor { get; set; }
    public long? TenderedAmountMinor { get; set; }
    public long? AccountId { get; set; }
    public string? Reference { get; set; }
    public DateTime PaidAtUtc { get; set; }
}

public sealed class ReturnRecord
{
    public long ReturnId { get; set; }
    public string ReturnNumber { get; set; } = string.Empty;
    public ReturnType ReturnType { get; set; }
    public long? SaleId { get; set; }
    public long? SupplierId { get; set; }
    public string ReturnDateLocal { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; }
    public long CreatedByUserId { get; set; }
    public long TotalRefundMinor { get; set; }
    public PaymentMethod RefundMethod { get; set; } = PaymentMethod.Cash;
    public long? CashSessionId { get; set; }
    public string? Reason { get; set; }

    public List<ReturnItem> Items { get; set; } = new();
}

public sealed class ReturnItem
{
    public long ReturnItemId { get; set; }
    public long ReturnId { get; set; }
    public long ProductId { get; set; }
    public long? SaleItemId { get; set; }
    public long? BatchId { get; set; }
    public long QuantityMilli { get; set; }
    public long UnitAmountMinor { get; set; }
    public long LineTotalMinor { get; set; }
    public ItemInspectionStatus InspectionStatus { get; set; } = ItemInspectionStatus.Acceptable;
    public bool Restocked { get; set; }
    public string? Reason { get; set; }
}

public sealed class HeldCart
{
    public long HeldCartId { get; set; }
    public string Label { get; set; } = string.Empty;
    public string CartJson { get; set; } = string.Empty;
    public long CashierUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}
