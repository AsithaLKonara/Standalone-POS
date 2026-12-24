using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;

namespace RetailPOS.Core.Interfaces;

public interface IFinanceRepository
{
    Task<IReadOnlyList<ExpenseCategory>> GetExpenseCategoriesAsync(CancellationToken cancellationToken = default);
    Task<long> CreateExpenseCategoryAsync(string name, string? description = null, CancellationToken cancellationToken = default);
    Task<long> RecordExpenseAsync(Expense expense, long? cashSessionId = null, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Expense>> GetExpensesAsync(string fromDateLocal, string toDateLocal, long? categoryId = null, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<CashbookEntry>> GetCashbookAsync(DateTime fromUtc, DateTime toUtc, long? accountId = null, int limit = 250, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<CashSession>> GetCashSessionsAsync(int limit = 50, CancellationToken cancellationToken = default);
    Task ReviewCashSessionAsync(long cashSessionId, long reviewerUserId, string? notes = null, CancellationToken cancellationToken = default);
    Task<ProfitAndLossSummary> GetProfitAndLossAsync(string fromDateLocal, string toDateLocal, CancellationToken cancellationToken = default);
    Task<FinanceOverview> GetFinanceOverviewAsync(CancellationToken cancellationToken = default);
}
