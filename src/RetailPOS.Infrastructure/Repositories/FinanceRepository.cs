using System.Globalization;
using Dapper;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.Exceptions;
using RetailPOS.Core.Interfaces;
using RetailPOS.Infrastructure.Database;

namespace RetailPOS.Infrastructure.Repositories;

public sealed class FinanceRepository : IFinanceRepository
{
    private readonly ISqliteConnectionFactory _connectionFactory;

    public FinanceRepository(ISqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<IReadOnlyList<ExpenseCategory>> GetExpenseCategoriesAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<dynamic>("SELECT * FROM ExpenseCategories WHERE IsActive = 1 ORDER BY Name COLLATE NOCASE;").ConfigureAwait(false);
        return rows.Select(r => new ExpenseCategory
        {
            ExpenseCategoryId = (long)r.ExpenseCategoryId,
            Name = (string)r.Name,
            Description = (string?)r.Description,
            IsActive = (long)r.IsActive != 0
        }).ToList();
    }

    public async Task<long> CreateExpenseCategoryAsync(string name, string? description = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ValidationException("Expense category name is required.");
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await conn.ExecuteScalarAsync<long>(
            """
            INSERT INTO ExpenseCategories (Name, Description, IsActive, CreatedAtUtc)
            VALUES (@Name, @Desc, 1, @Now);
            SELECT last_insert_rowid();
            """,
            new { Name = name.Trim(), Desc = description?.Trim(), Now = DateTime.UtcNow.ToString("O") }).ConfigureAwait(false);
    }

    public async Task<long> RecordExpenseAsync(Expense expense, long? cashSessionId = null, CancellationToken cancellationToken = default)
    {
        if (expense.AmountMinor <= 0)
            throw new ValidationException("Expense amount must be greater than zero.");
        if (string.IsNullOrWhiteSpace(expense.Category))
            throw new ValidationException("Expense category is required.");

        var now = DateTime.UtcNow.ToString("O");
        var dateLocal = string.IsNullOrWhiteSpace(expense.ExpenseDateLocal)
            ? DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : expense.ExpenseDateLocal;

        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var tx = conn.BeginTransaction(deferred: false);
        try
        {
            var acctType = expense.PaymentMethod == PaymentMethod.Cash ? 1 : 2;
            var accountId = expense.AccountId ?? await conn.ExecuteScalarAsync<long?>(
                "SELECT AccountId FROM FinancialAccounts WHERE AccountType = @Type AND IsActive = 1 ORDER BY AccountId LIMIT 1;",
                new { Type = acctType },
                transaction: tx).ConfigureAwait(false);

            var expId = await conn.ExecuteScalarAsync<long>(
                """
                INSERT INTO Expenses (
                    Category, CategoryId, Description, AmountMinor, ExpenseDate,
                    AccountId, PaymentMethod, ReferenceNumber, IsRecurring, Status,
                    CreatedByUserId, CreatedAtUtc, UpdatedAtUtc
                ) VALUES (
                    @Category, @CategoryId, @Description, @AmountMinor, @ExpenseDate,
                    @AccountId, @Method, @RefNo, @IsRecurring, 1,
                    @UserId, @Now, @Now
                );
                SELECT last_insert_rowid();
                """,
                new
                {
                    Category = expense.Category.Trim(),
                    expense.CategoryId,
                    expense.Description,
                    expense.AmountMinor,
                    ExpenseDate = dateLocal,
                    AccountId = accountId,
                    Method = (int)expense.PaymentMethod,
                    RefNo = expense.ReferenceNumber,
                    IsRecurring = expense.IsRecurring ? 1 : 0,
                    UserId = expense.CreatedByUserId,
                    Now = now
                },
                transaction: tx).ConfigureAwait(false);

            if (accountId.HasValue)
            {
                await conn.ExecuteAsync(
                    """
                    INSERT INTO CashMovements (
                        CashSessionId, AccountId, MovementType, AmountMinor,
                        ReferenceType, ReferenceId, Reason, CreatedByUserId, CreatedAtUtc
                    ) VALUES (
                        @SessionId, @AccountId, @MoveType, @Amount,
                        'Expense', @RefId, @Reason, @UserId, @Now
                    );
                    """,
                    new
                    {
                        SessionId = expense.PaymentMethod == PaymentMethod.Cash ? cashSessionId : null,
                        AccountId = accountId.Value,
                        MoveType = (int)CashMovementType.Expense,
                        Amount = -expense.AmountMinor,
                        RefId = $"EXP-{expId}",
                        Reason = string.IsNullOrWhiteSpace(expense.Description) ? expense.Category : $"{expense.Category}: {expense.Description}",
                        UserId = expense.CreatedByUserId,
                        Now = now
                    },
                    transaction: tx).ConfigureAwait(false);
            }

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            expense.ExpenseId = expId;
            return expId;
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    public async Task<IReadOnlyList<Expense>> GetExpensesAsync(string fromDateLocal, string toDateLocal, long? categoryId = null, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<dynamic>(
            """
            SELECT * FROM Expenses
            WHERE ExpenseDate >= @From AND ExpenseDate <= @To
              AND (@CatId IS NULL OR CategoryId = @CatId)
            ORDER BY ExpenseDate DESC, ExpenseId DESC;
            """,
            new { From = fromDateLocal, To = toDateLocal, CatId = categoryId }).ConfigureAwait(false);

        return rows.Select(r => new Expense
        {
            ExpenseId = (long)r.ExpenseId,
            CategoryId = (long?)r.CategoryId,
            Category = (string)r.Category,
            Description = (string?)r.Description,
            AmountMinor = (long)r.AmountMinor,
            ExpenseDateLocal = (string)r.ExpenseDate,
            AccountId = (long?)r.AccountId,
            PaymentMethod = (PaymentMethod)(long)r.PaymentMethod,
            ReferenceNumber = (string?)r.ReferenceNumber,
            IsRecurring = (long)r.IsRecurring != 0,
            Status = (int)(long)r.Status,
            CreatedByUserId = (long?)r.CreatedByUserId,
            ApprovedByUserId = (long?)r.ApprovedByUserId,
            CreatedAtUtc = DateTime.Parse((string)r.CreatedAtUtc, null, DateTimeStyles.RoundtripKind)
        }).ToList();
    }

    public async Task<IReadOnlyList<CashbookEntry>> GetCashbookAsync(DateTime fromUtc, DateTime toUtc, long? accountId = null, int limit = 250, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<dynamic>(
            """
            SELECT m.*, a.Name AS AccountName
            FROM CashMovements m
            INNER JOIN FinancialAccounts a ON a.AccountId = m.AccountId
            WHERE m.CreatedAtUtc >= @FromUtc AND m.CreatedAtUtc <= @ToUtc
              AND (@AcctId IS NULL OR m.AccountId = @AcctId)
            ORDER BY m.CashMovementId DESC
            LIMIT @Limit;
            """,
            new { FromUtc = fromUtc.ToUniversalTime().ToString("O"), ToUtc = toUtc.ToUniversalTime().ToString("O"), AcctId = accountId, Limit = limit }).ConfigureAwait(false);

        return rows.Select(r => new CashbookEntry(
            (long)r.CashMovementId,
            (long?)r.CashSessionId,
            (long)r.AccountId,
            (string)r.AccountName,
            (CashMovementType)(long)r.MovementType,
            (long)r.AmountMinor,
            (string?)r.ReferenceType,
            (string?)r.ReferenceId,
            (string?)r.Reason,
            DateTime.Parse((string)r.CreatedAtUtc, null, DateTimeStyles.RoundtripKind))).ToList();
    }

    public async Task<IReadOnlyList<CashSession>> GetCashSessionsAsync(int limit = 50, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<dynamic>(
            """
            SELECT cs.*, u.DisplayName AS CashierName
            FROM CashSessions cs
            INNER JOIN Users u ON u.UserId = cs.CashierUserId
            ORDER BY cs.CashSessionId DESC
            LIMIT @Limit;
            """,
            new { Limit = limit }).ConfigureAwait(false);

        return rows.Select(r => new CashSession
        {
            CashSessionId = (long)r.CashSessionId,
            TerminalId = (string)r.TerminalId,
            CashierUserId = (long)r.CashierUserId,
            OpeningCashMinor = (long)r.OpeningCashMinor,
            ExpectedCashMinor = (long)r.ExpectedCashMinor,
            ActualCashMinor = (long?)r.ActualCashMinor,
            VarianceMinor = (long?)r.VarianceMinor,
            OpenedAtUtc = DateTime.Parse((string)r.OpenedAtUtc, null, DateTimeStyles.RoundtripKind),
            ClosedAtUtc = string.IsNullOrEmpty((string?)r.ClosedAtUtc) ? null : DateTime.Parse((string)r.ClosedAtUtc, null, DateTimeStyles.RoundtripKind),
            Status = (CashSessionStatus)(long)r.Status,
            Notes = (string?)r.Notes,
            ReviewedByUserId = (long?)r.ReviewedByUserId,
            CashierName = (string?)r.CashierName
        }).ToList();
    }

    public async Task ReviewCashSessionAsync(long cashSessionId, long reviewerUserId, string? notes = null, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var updated = await conn.ExecuteAsync(
            """
            UPDATE CashSessions
            SET Status = 3, ReviewedByUserId = @Reviewer, Notes = COALESCE(@Notes, Notes)
            WHERE CashSessionId = @Id AND Status = 2;
            """,
            new { Id = cashSessionId, Reviewer = reviewerUserId, Notes = notes }).ConfigureAwait(false);
        if (updated == 0)
            throw new DomainException("Only Closed cash sessions can be marked as Reviewed.");
    }

    public async Task<ProfitAndLossSummary> GetProfitAndLossAsync(string fromDateLocal, string toDateLocal, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        var sales = await conn.QuerySingleAsync<(long Gross, long Discounts, long Total, long Cogs)>(
            """
            SELECT COALESCE(SUM(SubtotalMinor), 0) AS Gross,
                   COALESCE(SUM(ItemDiscountTotalMinor + BillDiscountMinor), 0) AS Discounts,
                   COALESCE(SUM(TotalMinor), 0) AS Total,
                   COALESCE(SUM(TotalCogsMinor), 0) AS Cogs
            FROM Sales
            WHERE SaleDate >= @From AND SaleDate <= @To AND Status <> 4;
            """,
            new { From = fromDateLocal, To = toDateLocal }).ConfigureAwait(false);

        var returnsMinor = await conn.ExecuteScalarAsync<long>(
            """
            SELECT COALESCE(SUM(TotalRefundMinor), 0)
            FROM Returns
            WHERE ReturnType = 1 AND ReturnDate >= @From AND ReturnDate <= @To;
            """,
            new { From = fromDateLocal, To = toDateLocal }).ConfigureAwait(false);

        var returnedCogs = await conn.ExecuteScalarAsync<long>(
            """
            SELECT COALESCE(SUM(
                CASE WHEN ri.Restocked = 1 AND si.QuantityMilli > 0
                     THEN CAST(((ri.QuantityMilli * si.CogsMinor) + (si.QuantityMilli / 2)) / si.QuantityMilli AS INTEGER)
                     ELSE 0 END
            ), 0)
            FROM ReturnItems ri
            INNER JOIN Returns r ON r.ReturnId = ri.ReturnId
            LEFT JOIN SaleItems si ON si.SaleItemId = ri.SaleItemId
            WHERE r.ReturnType = 1 AND r.ReturnDate >= @From AND r.ReturnDate <= @To;
            """,
            new { From = fromDateLocal, To = toDateLocal }).ConfigureAwait(false);

        var expensesMinor = await conn.ExecuteScalarAsync<long>(
            """
            SELECT COALESCE(SUM(AmountMinor), 0)
            FROM Expenses
            WHERE Status = 1 AND ExpenseDate >= @From AND ExpenseDate <= @To;
            """,
            new { From = fromDateLocal, To = toDateLocal }).ConfigureAwait(false);

        var netSales = sales.Total - returnsMinor;
        var netCogs = Math.Max(0L, sales.Cogs - returnedCogs);
        var grossProfit = netSales - netCogs;
        var netOperatingProfit = grossProfit - expensesMinor;

        return new ProfitAndLossSummary(
            fromDateLocal,
            toDateLocal,
            sales.Gross,
            sales.Discounts,
            returnsMinor,
            netSales,
            netCogs,
            grossProfit,
            expensesMinor,
            netOperatingProfit);
    }

    public async Task<FinanceOverview> GetFinanceOverviewAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        var cashBalance = await conn.ExecuteScalarAsync<long>(
            """
            SELECT COALESCE((SELECT SUM(OpeningBalanceMinor) FROM FinancialAccounts WHERE AccountType = 1 AND IsActive = 1), 0)
                 + COALESCE((SELECT SUM(m.AmountMinor) FROM CashMovements m INNER JOIN FinancialAccounts a ON a.AccountId = m.AccountId WHERE a.AccountType = 1), 0);
            """).ConfigureAwait(false);

        var bankBalance = await conn.ExecuteScalarAsync<long>(
            """
            SELECT COALESCE((SELECT SUM(OpeningBalanceMinor) FROM FinancialAccounts WHERE AccountType = 2 AND IsActive = 1), 0)
                 + COALESCE((SELECT SUM(m.AmountMinor) FROM CashMovements m INNER JOIN FinancialAccounts a ON a.AccountId = m.AccountId WHERE a.AccountType = 2), 0);
            """).ConfigureAwait(false);

        var receivables = await conn.ExecuteScalarAsync<long>(
            "SELECT COALESCE(SUM(MAX(0, OutstandingBalanceMinor)), 0) FROM CustomerAccounts;").ConfigureAwait(false);

        var payables = await conn.ExecuteScalarAsync<long>(
            "SELECT COALESCE(SUM(MAX(0, TotalAmountMinor - PaidAmountMinor)), 0) FROM SupplierInvoices;").ConfigureAwait(false);

        return new FinanceOverview(cashBalance, bankBalance, receivables, payables);
    }
}
