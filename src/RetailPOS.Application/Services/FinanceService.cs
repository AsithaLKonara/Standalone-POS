using RetailPOS.Application.Authorization;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.Exceptions;
using RetailPOS.Core.Interfaces;

namespace RetailPOS.Application.Services;

public sealed class FinanceService
{
    private readonly IFinanceRepository _finance;
    private readonly PermissionService? _permissions;

    public FinanceService(IFinanceRepository finance, PermissionService? permissions = null)
    {
        _finance = finance;
        _permissions = permissions;
    }

    public Task<IReadOnlyList<ExpenseCategory>> GetExpenseCategoriesAsync(CancellationToken ct = default) =>
        _finance.GetExpenseCategoriesAsync(ct);

    public Task<long> CreateExpenseCategoryAsync(string name, string? description = null, CancellationToken ct = default)
    {
        if (_permissions is not null)
            throw new AuthenticationException("Actor user ID is required to create an expense category.");
        return _finance.CreateExpenseCategoryAsync(name, description, ct);
    }

    public async Task<long> CreateExpenseCategoryAsync(string name, string? description, long actorUserId, CancellationToken ct = default)
    {
        if (_permissions is not null)
            await _permissions.EnsurePermissionAsync(actorUserId, PermissionKeys.FinanceExpenses, ct).ConfigureAwait(false);
        return await _finance.CreateExpenseCategoryAsync(name, description, ct).ConfigureAwait(false);
    }

    public async Task<long> RecordExpenseAsync(Expense expense, long? cashSessionId = null, CancellationToken ct = default)
    {
        if (_permissions is not null)
        {
            if (!expense.CreatedByUserId.HasValue)
                throw new AuthenticationException("Actor user ID is required to record an expense.");
            await _permissions.EnsurePermissionAsync(expense.CreatedByUserId.Value, PermissionKeys.FinanceExpenses, ct).ConfigureAwait(false);
        }
        if (expense.PaymentMethod is not (PaymentMethod.Cash or PaymentMethod.Card or PaymentMethod.BankTransfer))
            throw new ValidationException("Expense payment method must be Cash, Card, or Bank Transfer.");
        return await _finance.RecordExpenseAsync(expense, cashSessionId, ct).ConfigureAwait(false);
    }

    public Task<IReadOnlyList<Expense>> GetExpensesAsync(string fromDateLocal, string toDateLocal, long? categoryId = null, CancellationToken ct = default) =>
        _finance.GetExpensesAsync(fromDateLocal, toDateLocal, categoryId, ct);

    public Task<IReadOnlyList<CashbookEntry>> GetCashbookAsync(DateTime fromUtc, DateTime toUtc, long? accountId = null, int limit = 250, CancellationToken ct = default) =>
        _finance.GetCashbookAsync(fromUtc, toUtc, accountId, limit, ct);

    public Task<IReadOnlyList<CashSession>> GetCashSessionsAsync(int limit = 50, CancellationToken ct = default) =>
        _finance.GetCashSessionsAsync(limit, ct);

    public async Task ReviewCashSessionAsync(long cashSessionId, long reviewerUserId, string? notes = null, CancellationToken ct = default)
    {
        if (_permissions is not null)
            await _permissions.EnsurePermissionAsync(reviewerUserId, PermissionKeys.FinanceCashSession, ct).ConfigureAwait(false);
        await _finance.ReviewCashSessionAsync(cashSessionId, reviewerUserId, notes, ct).ConfigureAwait(false);
    }

    public Task<ProfitAndLossSummary> GetProfitAndLossAsync(string fromDateLocal, string toDateLocal, CancellationToken ct = default) =>
        _finance.GetProfitAndLossAsync(fromDateLocal, toDateLocal, ct);

    public Task<FinanceOverview> GetFinanceOverviewAsync(CancellationToken ct = default) =>
        _finance.GetFinanceOverviewAsync(ct);
}
