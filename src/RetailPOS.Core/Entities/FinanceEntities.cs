using RetailPOS.Core.Enums;

namespace RetailPOS.Core.Entities;

public sealed class ExpenseCategory
{
    public long ExpenseCategoryId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class Expense
{
    public long ExpenseId { get; set; }
    public long? CategoryId { get; set; }
    public string Category { get; set; } = string.Empty;
    public string? Description { get; set; }
    public long AmountMinor { get; set; }
    public string ExpenseDateLocal { get; set; } = string.Empty;
    public long? AccountId { get; set; }
    public PaymentMethod PaymentMethod { get; set; } = PaymentMethod.Cash;
    public string? ReferenceNumber { get; set; }
    public bool IsRecurring { get; set; }
    public int Status { get; set; } = 1;
    public long? CreatedByUserId { get; set; }
    public long? ApprovedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public sealed record CashbookEntry(
    long CashMovementId,
    long? CashSessionId,
    long AccountId,
    string AccountName,
    CashMovementType MovementType,
    long AmountMinor,
    string? ReferenceType,
    string? ReferenceId,
    string? Reason,
    DateTime CreatedAtUtc);

public sealed record ProfitAndLossSummary(
    string FromDateLocal,
    string ToDateLocal,
    long GrossSalesMinor,
    long DiscountsMinor,
    long ReturnsMinor,
    long NetSalesMinor,
    long CogsMinor,
    long GrossProfitMinor,
    long OperatingExpensesMinor,
    long NetOperatingProfitMinor);

public sealed record FinanceOverview(
    long CashBalanceMinor,
    long BankBalanceMinor,
    long TotalReceivablesMinor,
    long TotalPayablesMinor);
