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
    Split = 3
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
    FullyReturned = 3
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
