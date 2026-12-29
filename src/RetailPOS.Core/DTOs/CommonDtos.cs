using RetailPOS.Core.Enums;

namespace RetailPOS.Core.DTOs;

public sealed record PagedResult<T>(
    IReadOnlyList<T> Items,
    int TotalCount,
    int Page,
    int PageSize)
{
    public int TotalPages => PageSize <= 0 ? 0 : (int)Math.Ceiling((double)TotalCount / PageSize);
}

public sealed class ProductSearchQuery
{
    public string? SearchText { get; set; }
    public long? CategoryId { get; set; }
    public StockStatusFilter StockFilter { get; set; } = StockStatusFilter.All;
    public bool IncludeInactive { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 50;
}

public sealed class BatchFilterQuery
{
    public string? SearchText { get; set; }
    public ExpiryFilterOption ExpiryFilter { get; set; } = ExpiryFilterOption.All;
    public BatchStatus? Status { get; set; }
    public long? SupplierId { get; set; }
    public bool IncludeDepleted { get; set; }
}

public sealed record StockExpiryAlertSummary(
    int OutOfStockCount,
    int LowStockCount,
    int ExpiredBatchCount,
    int CriticalExpiryCount,
    int WarningExpiryCount,
    int UpcomingExpiryCount,
    int BlockedBatchCount,
    long ExpiredStockValueMinor)
{
    public int StockAlertCount => OutOfStockCount + LowStockCount;
    public int UrgentExpiryCount => ExpiredBatchCount + CriticalExpiryCount;
    public int TotalAlertCount => StockAlertCount + ExpiredBatchCount + CriticalExpiryCount + WarningExpiryCount;
    public bool HasCriticalAlerts => ExpiredBatchCount > 0 || OutOfStockCount > 0 || CriticalExpiryCount > 0;
}

public sealed class Receipt
{
    public string StoreName { get; set; } = "XONIT Retail Store";
    public string? StoreTagline { get; set; }
    public string? StoreAddress { get; set; }
    public string? StorePhone { get; set; }
    public string? StoreEmail { get; set; }
    public string? StoreWebsite { get; set; }
    public string? StoreRegistrationNo { get; set; }
    public string? StoreTin { get; set; }
    public string? LogoPath { get; set; }
    public bool IsTaxInvoice { get; set; }
    public string? TaxInvoiceSerial { get; set; }
    public string ReceiptNumber { get; set; } = string.Empty;
    public string TerminalId { get; set; } = "TERM-01";
    public string CashierName { get; set; } = string.Empty;
    public string? CustomerName { get; set; }
    public string? CustomerPhone { get; set; }
    public string? CustomerTin { get; set; }
    public DateTime SaleTimeLocal { get; set; }
    public PaperWidth PaperWidth { get; set; } = PaperWidth.Mm80;
    public List<ReceiptLineItem> Lines { get; set; } = new();
    public long SubtotalMinor { get; set; }
    public long TotalDiscountMinor { get; set; }
    public long TaxTotalMinor { get; set; }
    public long CardSurchargeMinor { get; set; }
    public long TotalMinor { get; set; }
    public long PaidMinor { get; set; }
    public long ChangeMinor { get; set; }

    public string DiscountDisplayLabel => SubtotalMinor > 0 && TotalDiscountMinor > 0
        ? $"Discounts ({Math.Round((decimal)TotalDiscountMinor * 100m / SubtotalMinor, 1):0.#}%)"
        : "Discounts";
    public List<ReceiptPaymentLine> Payments { get; set; } = new();
    public string FooterMessage { get; set; } = "Thank you for shopping with us!";
    public string? ReturnPolicy { get; set; } = "Exchange within 7 days with original receipt.";
    public bool IsReprint { get; set; }
}

public sealed record ReceiptLineItem(
    string ProductName,
    long QuantityMilli,
    string UnitCode,
    long UnitPriceMinor,
    long DiscountMinor,
    long LineTotalMinor,
    string? Sku = null);

public sealed record ReceiptPaymentLine(PaymentMethod Method, long AmountMinor, string? Reference);

public sealed record DashboardKpis(
    string BusinessDateLocal,
    long RevenueMinor,
    int TransactionCount,
    long GrossProfitMinor,
    long TotalDiscountsMinor,
    long ReturnsMinor,
    int LowStockCount,
    int ExpiredBatchCount,
    int CriticalExpiryCount,
    int WarningExpiryCount);
