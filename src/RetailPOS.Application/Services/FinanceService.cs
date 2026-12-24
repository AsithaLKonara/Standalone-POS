using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.Exceptions;
using RetailPOS.Core.Interfaces;

namespace RetailPOS.Application.Services;

public sealed class FinanceService
{
    private readonly IFinanceRepository _finance;

    public FinanceService(IFinanceRepository finance) => _finance = finance;

    public Task<IReadOnlyList<ExpenseCategory>> GetExpenseCategoriesAsync(CancellationToken ct = default) =>
        _finance.GetExpenseCategoriesAsync(ct);

    public Task<long> CreateExpenseCategoryAsync(string name, string? description = null, CancellationToken ct = default) =>
        _finance.CreateExpenseCategoryAsync(name, description, ct);

    public Task<long> RecordExpenseAsync(Expense expense, long? cashSessionId = null, CancellationToken ct = default)
    {
        if (expense.PaymentMethod is not (PaymentMethod.Cash or PaymentMethod.Card or PaymentMethod.BankTransfer))
            throw new ValidationException("Expense payment method must be Cash, Card, or Bank Transfer.");
        return _finance.RecordExpenseAsync(expense, cashSessionId, ct);
    }

    public Task<IReadOnlyList<Expense>> GetExpensesAsync(string fromDateLocal, string toDateLocal, long? categoryId = null, CancellationToken ct = default) =>
        _finance.GetExpensesAsync(fromDateLocal, toDateLocal, categoryId, ct);

    public Task<IReadOnlyList<CashbookEntry>> GetCashbookAsync(DateTime fromUtc, DateTime toUtc, long? accountId = null, int limit = 250, CancellationToken ct = default) =>
        _finance.GetCashbookAsync(fromUtc, toUtc, accountId, limit, ct);

    public Task<IReadOnlyList<CashSession>> GetCashSessionsAsync(int limit = 50, CancellationToken ct = default) =>
        _finance.GetCashSessionsAsync(limit, ct);

    public Task ReviewCashSessionAsync(long cashSessionId, long reviewerUserId, string? notes = null, CancellationToken ct = default) =>
        _finance.ReviewCashSessionAsync(cashSessionId, reviewerUserId, notes, ct);

    public Task<ProfitAndLossSummary> GetProfitAndLossAsync(string fromDateLocal, string toDateLocal, CancellationToken ct = default) =>
        _finance.GetProfitAndLossAsync(fromDateLocal, toDateLocal, ct);

    public Task<FinanceOverview> GetFinanceOverviewAsync(CancellationToken ct = default) =>
        _finance.GetFinanceOverviewAsync(ct);
}
