namespace RetailPOS.Core.Enums;

public enum BatchStatus
{
    Active = 1,
    Blocked = 2,
    Expired = 3,
    Depleted = 4
}

public enum ExpiryStatus
{
    NoExpiry = 0,
    Normal = 1,
    Upcoming = 2,   // Within 60 days
    Warning = 3,    // Within 30 days
    Critical = 4,   // Within 7 days
    Expired = 5     // Before today
}

public enum StockMovementType
{
    PurchaseReceipt = 1,
    Sale = 2,
    CustomerReturn = 3,
    SupplierReturn = 4,
    DamagedGoods = 5,
    ExpiredGoods = 6,
    ManualAdjustment = 7
}

public enum PaymentMethod
{
    Cash = 1,
    Card = 2,
    Split = 3,
    BankTransfer = 4,
    CustomerCredit = 5,
    StoreCredit = 6
}

public enum DiscountType
{
    None = 0,
    FixedAmount = 1,
    Percentage = 2
}

public enum ReturnType
{
    Customer = 1,
    Supplier = 2
}

public enum ItemInspectionStatus
{
    Acceptable = 1,
    Damaged = 2,
    Expired = 3
}

public enum SaleStatus
{
    Completed = 1,
    PartiallyReturned = 2,
    FullyReturned = 3,
    Voided = 4
}

public enum FinancialAccountType
{
    Cash = 1,
    Bank = 2
}

public enum CashSessionStatus
{
    Open = 1,
    Closed = 2,
    Reviewed = 3
}

public enum CashMovementType
{
    OpeningFloat = 1,
    CashSale = 2,
    CashRefund = 3,
    CashIn = 4,
    CashOut = 5,
    Expense = 6,
    CreditCollection = 7,
    SupplierPayment = 8
}

public enum CustomerLedgerEntryType
{
    CreditSale = 1,
    PaymentReceived = 2,
    StoreCreditIssued = 3,
    StoreCreditUsed = 4,
    Adjustment = 5
}

public enum PurchaseOrderStatus
{
    Draft = 1,
    Approved = 2,
    PartiallyReceived = 3,
    Received = 4,
    Cancelled = 5
}

public enum SupplierPaymentStatus
{
    Unpaid = 1,
    Partial = 2,
    Paid = 3
}

public enum StockCountStatus
{
    Open = 1,
    Reconciled = 2,
    Cancelled = 3
}

public enum BarcodeValueType
{
    Weight = 1,
    Price = 2
}

public enum PromotionConditionType
{
    Product = 1,
    Category = 2,
    MinQuantity = 3,
    MinAmount = 4,
    CustomerGroup = 5
}

public enum PromotionRewardType
{
    PercentageOff = 1,
    FixedOff = 2,
    BuyXGetY = 3,
    BundleFixedPrice = 4,
    SpecialUnitPrice = 5
}

public enum HardwareDeviceType
{
    BarcodeScanner = 1,
    ReceiptPrinter = 2,
    CashDrawer = 3,
    WeighingScale = 4,
    LabelPrinter = 5,
    CustomerDisplay = 6
}

public enum SecurityEventSeverity
{
    Low = 1,
    Medium = 2,
    High = 3
}

public enum SecurityReviewStatus
{
    New = 1,
    UnderReview = 2,
    Resolved = 3,
    Escalated = 4,
    Dismissed = 5
}

public enum CommercialEdition
{
    Essential = 1,
    Professional = 2,
    Enterprise = 3
}

public enum PaperWidth
{
    Mm58 = 58,
    Mm80 = 80
}

public enum StockStatusFilter
{
    All = 0,
    InStock = 1,
    LowStock = 2,
    OutOfStock = 3,
    NeedsAttention = 4
}

public enum ExpiryFilterOption
{
    All = 0,
    ExpiringOrExpired60 = 1,
    Expired = 2,
    Critical7 = 3,
    Warning30 = 4,
    Upcoming60 = 5,
    Normal = 6,
    NoExpiry = 7
}
