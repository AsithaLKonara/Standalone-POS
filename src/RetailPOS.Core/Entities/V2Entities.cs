using RetailPOS.Core.Enums;

namespace RetailPOS.Core.Entities;

public sealed class Role
{
    public long RoleId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsSystem { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class Permission
{
    public long PermissionId { get; set; }
    public string Key { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
}

public sealed class FinancialAccount
{
    public long AccountId { get; set; }
    public string Name { get; set; } = string.Empty;
    public FinancialAccountType AccountType { get; set; }
    public long OpeningBalanceMinor { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class CashSession
{
    public long CashSessionId { get; set; }
    public string TerminalId { get; set; } = "TERM-01";
    public long CashierUserId { get; set; }
    public long OpeningCashMinor { get; set; }
    public long ExpectedCashMinor { get; set; }
    public long? ActualCashMinor { get; set; }
    public long? VarianceMinor { get; set; }
    public DateTime OpenedAtUtc { get; set; }
    public DateTime? ClosedAtUtc { get; set; }
    public CashSessionStatus Status { get; set; } = CashSessionStatus.Open;
    public string? Notes { get; set; }
    public long? ReviewedByUserId { get; set; }

    public string? CashierName { get; set; }
}

public sealed class CashMovement
{
    public long CashMovementId { get; set; }
    public long? CashSessionId { get; set; }
    public long AccountId { get; set; }
    public CashMovementType MovementType { get; set; }
    public long AmountMinor { get; set; }
    public string? ReferenceType { get; set; }
    public string? ReferenceId { get; set; }
    public string? Reason { get; set; }
    public long? CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class CustomerGroup
{
    public long CustomerGroupId { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal DefaultDiscountPercent { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class Customer
{
    public long CustomerId { get; set; }
    public string CustomerCode { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Address { get; set; }
    public long? CustomerGroupId { get; set; }
    public string? TinNumber { get; set; }
    public bool IsVatRegistered { get; set; }
    public long CreditLimitMinor { get; set; }
    public long StoreCreditBalanceMinor { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }

    // Joined display / account fields
    public string? GroupName { get; set; }
    public long OutstandingBalanceMinor { get; set; }
    public long AvailableCreditMinor => Math.Max(0L, CreditLimitMinor - OutstandingBalanceMinor);
}

public sealed class CustomerLedgerEntry
{
    public long LedgerEntryId { get; set; }
    public long CustomerId { get; set; }
    public CustomerLedgerEntryType EntryType { get; set; }
    public long AmountMinor { get; set; }
    public long BalanceAfterMinor { get; set; }
    public string? ReferenceType { get; set; }
    public string? ReferenceId { get; set; }
    public string? Notes { get; set; }
    public long? CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}
