using System.Globalization;
using Dapper;
using RetailPOS.Application.Services;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.Exceptions;
using RetailPOS.Core.Interfaces;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Infrastructure.Database;

namespace RetailPOS.Infrastructure.Repositories;

public sealed class SalesRepository : ISalesRepository
{
    private readonly ISqliteConnectionFactory _connectionFactory;

    public SalesRepository(ISqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<Sale?> GetByIdAsync(long saleId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var row = await conn.QuerySingleOrDefaultAsync<SaleRow>(
            "SELECT * FROM Sales WHERE SaleId = @SaleId;",
            new { SaleId = saleId }).ConfigureAwait(false);
        return row is null ? null : await HydrateSaleAsync(conn, row).ConfigureAwait(false);
    }

    public async Task<Sale?> GetByReceiptNumberAsync(string receiptNumber, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var row = await conn.QuerySingleOrDefaultAsync<SaleRow>(
            "SELECT * FROM Sales WHERE ReceiptNumber = @ReceiptNumber COLLATE NOCASE;",
            new { ReceiptNumber = receiptNumber.Trim() }).ConfigureAwait(false);
        return row is null ? null : await HydrateSaleAsync(conn, row).ConfigureAwait(false);
    }

    public async Task<Sale?> GetByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var row = await conn.QuerySingleOrDefaultAsync<SaleRow>(
            "SELECT * FROM Sales WHERE IdempotencyKey = @IdempotencyKey;",
            new { IdempotencyKey = idempotencyKey }).ConfigureAwait(false);
        return row is null ? null : await HydrateSaleAsync(conn, row).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<Sale>> GetByDateRangeAsync(string fromDateLocal, string toDateLocal, int limit = 500, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<SaleRow>(
            """
            SELECT * FROM Sales
            WHERE SaleDate >= @From AND SaleDate <= @To
            ORDER BY SaleId DESC
            LIMIT @Limit;
            """,
            new { From = fromDateLocal, To = toDateLocal, Limit = limit }).ConfigureAwait(false);
        return rows.Select(r => r.ToEntity()).ToList();
    }

    public async Task<string> GenerateNextReceiptNumberAsync(string terminalId, string dateLocal, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await GenerateNextReceiptNumberCoreAsync(conn, null, terminalId, dateLocal).ConfigureAwait(false);
    }

    private static async Task<string> GenerateNextReceiptNumberCoreAsync(
        Microsoft.Data.Sqlite.SqliteConnection conn,
        Microsoft.Data.Sqlite.SqliteTransaction? tx,
        string terminalId,
        string dateLocal)
    {
        var compactDate = dateLocal.Replace("-", string.Empty, StringComparison.Ordinal);
        var prefix = $"{terminalId}-{compactDate}-";
        var maxSeq = await conn.ExecuteScalarAsync<long>(
            """
            SELECT COALESCE(MAX(CAST(SUBSTR(ReceiptNumber, @PrefixLen + 1) AS INTEGER)), 0)
            FROM Sales
            WHERE ReceiptNumber LIKE @PrefixLike;
            """,
            new { PrefixLen = prefix.Length, PrefixLike = prefix + "%" },
            transaction: tx).ConfigureAwait(false);
        return $"{prefix}{maxSeq + 1:D5}";
    }

    public async Task<long> CommitSaleAtomicAsync(Sale sale, DateTime todayLocal, CancellationToken cancellationToken = default)
    {
        var todayStr = todayLocal.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var nowUtc = (sale.CreatedAtUtc == default ? DateTime.UtcNow : sale.CreatedAtUtc).ToUniversalTime().ToString("O");

        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        // Use IMMEDIATE write lock so concurrent cashiers serialize cleanly instead of racing on the last unit.
        using var tx = conn.BeginTransaction(deferred: false);

        try
        {
            // Idempotency guard against duplicate checkout submissions
            var existing = await conn.QuerySingleOrDefaultAsync<SaleRow>(
                "SELECT * FROM Sales WHERE IdempotencyKey = @IdempotencyKey;",
                new { sale.IdempotencyKey },
                transaction: tx).ConfigureAwait(false);

            if (existing is not null)
            {
                await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
                sale.SaleId = existing.SaleId;
                sale.TransactionId = existing.TransactionId;
                sale.ReceiptNumber = existing.ReceiptNumber;
                sale.SubtotalMinor = existing.SubtotalMinor;
                sale.ItemDiscountTotalMinor = existing.ItemDiscountTotalMinor;
                sale.BillDiscountMinor = existing.BillDiscountMinor;
                sale.CardSurchargeMinor = existing.CardSurchargeMinor;
                sale.TotalMinor = existing.TotalMinor;
                sale.TotalCogsMinor = existing.TotalCogsMinor;
                sale.PaidTotalMinor = existing.PaidTotalMinor;
                sale.ChangeMinor = existing.ChangeMinor;
                sale.Status = (SaleStatus)existing.Status;
                sale.CreatedAtUtc = DateTime.Parse(existing.CreatedAtUtc, null, DateTimeStyles.RoundtripKind);
                return existing.SaleId;
            }

            if (string.IsNullOrWhiteSpace(sale.ReceiptNumber))
            {
                sale.ReceiptNumber = await GenerateNextReceiptNumberCoreAsync(conn, tx, sale.TerminalId, sale.SaleDateLocal).ConfigureAwait(false);
            }

            // Insert sale header (TotalCogsMinor updated after FEFO allocation)
            var saleId = await conn.ExecuteScalarAsync<long>(
                """
                INSERT INTO Sales (
                    TransactionId, ReceiptNumber, StoreId, TerminalId, IdempotencyKey,
                    SaleDate, CreatedAtUtc, CashierUserId, CashSessionId, CustomerId, TaxTotalMinor,
                    SubtotalMinor, ItemDiscountTotalMinor,
                    BillDiscountType, BillDiscountValue, BillDiscountMinor, CardSurchargeMinor, TotalMinor, TotalCogsMinor,
                    PaidTotalMinor, ChangeMinor, Status, Notes
                ) VALUES (
                    @TransactionId, @ReceiptNumber, @StoreId, @TerminalId, @IdempotencyKey,
                    @SaleDate, @CreatedAtUtc, @CashierUserId, @CashSessionId, @CustomerId, @TaxTotalMinor,
                    @SubtotalMinor, @ItemDiscountTotalMinor,
                    @BillDiscountType, @BillDiscountValue, @BillDiscountMinor, @CardSurchargeMinor, @TotalMinor, 0,
                    @PaidTotalMinor, @ChangeMinor, @Status, @Notes
                );
                SELECT last_insert_rowid();
                """,
                new
                {
                    sale.TransactionId,
                    sale.ReceiptNumber,
                    sale.StoreId,
                    sale.TerminalId,
                    sale.IdempotencyKey,
                    SaleDate = sale.SaleDateLocal,
                    CreatedAtUtc = nowUtc,
                    sale.CashierUserId,
                    sale.CashSessionId,
                    sale.CustomerId,
                    sale.TaxTotalMinor,
                    sale.SubtotalMinor,
                    sale.ItemDiscountTotalMinor,
                    BillDiscountType = (int)sale.BillDiscountType,
                    BillDiscountValue = sale.BillDiscountValue.ToString(CultureInfo.InvariantCulture),
                    sale.BillDiscountMinor,
                    sale.CardSurchargeMinor,
                    sale.TotalMinor,
                    sale.PaidTotalMinor,
                    sale.ChangeMinor,
                    Status = (int)sale.Status,
                    sale.Notes
                },
                transaction: tx).ConfigureAwait(false);

            long totalSaleCogs = 0;

            foreach (var item in sale.Items)
            {
                // Query sellable batches inside the atomic transaction (FEFO order)
                var batches = (await conn.QueryAsync<BatchRow>(
                    """
                    SELECT BatchId, BatchNumber, ProductId, RemainingQuantityMilli, UnitCostMinor, ExpiryDate, ReceivedAtUtc, Status
                    FROM StockBatches
                    WHERE ProductId = @ProductId
                      AND Status = 1
                      AND RemainingQuantityMilli > 0
                      AND (ExpiryDate IS NULL OR ExpiryDate >= @TodayLocal)
                    ORDER BY CASE WHEN ExpiryDate IS NULL THEN 1 ELSE 0 END, ExpiryDate ASC, ReceivedAtUtc ASC;
                    """,
                    new { item.ProductId, TodayLocal = todayStr },
                    transaction: tx).ConfigureAwait(false))
                    .Select(b => new StockBatch
                    {
                        BatchId = b.BatchId,
                        BatchNumber = b.BatchNumber,
                        ProductId = b.ProductId,
                        RemainingQuantityMilli = b.RemainingQuantityMilli,
                        UnitCostMinor = b.UnitCostMinor,
                        Status = (BatchStatus)b.Status
                    }).ToList();

                var allocations = InventoryService.CalculateFefoAllocation(
                    item.ProductId, item.ProductName, item.QuantityMilli, batches);

                var itemCogs = allocations.Sum(a => a.TotalCostMinor);
                totalSaleCogs += itemCogs;
                item.CogsMinor = itemCogs;

                var saleItemId = await conn.ExecuteScalarAsync<long>(
                    """
                    INSERT INTO SaleItems (
                        SaleId, ProductId, ProductName, Sku, UnitCode, QuantityMilli,
                        UnitPriceMinor, DiscountType, DiscountValue, DiscountMinor, LineTotalMinor, CogsMinor
                    ) VALUES (
                        @SaleId, @ProductId, @ProductName, @Sku, @UnitCode, @QuantityMilli,
                        @UnitPriceMinor, @DiscountType, @DiscountValue, @DiscountMinor, @LineTotalMinor, @CogsMinor
                    );
                    SELECT last_insert_rowid();
                    """,
                    new
                    {
                        SaleId = saleId,
                        item.ProductId,
                        item.ProductName,
                        item.Sku,
                        item.UnitCode,
                        item.QuantityMilli,
                        item.UnitPriceMinor,
                        DiscountType = (int)item.DiscountType,
                        DiscountValue = item.DiscountValue.ToString(CultureInfo.InvariantCulture),
                        item.DiscountMinor,
                        item.LineTotalMinor,
                        CogsMinor = itemCogs
                    },
                    transaction: tx).ConfigureAwait(false);

                item.SaleItemId = saleItemId;
                item.SaleId = saleId;

                foreach (var alloc in allocations)
                {
                    await conn.ExecuteAsync(
                        """
                        INSERT INTO SaleBatchAllocations (SaleItemId, BatchId, QuantityMilli, UnitCostMinor, TotalCostMinor)
                        VALUES (@SaleItemId, @BatchId, @QuantityMilli, @UnitCostMinor, @TotalCostMinor);
                        """,
                        new
                        {
                            SaleItemId = saleItemId,
                            alloc.BatchId,
                            alloc.QuantityMilli,
                            alloc.UnitCostMinor,
                            alloc.TotalCostMinor
                        },
                        transaction: tx).ConfigureAwait(false);

                    await conn.ExecuteAsync(
                        """
                        UPDATE StockBatches
                        SET RemainingQuantityMilli = RemainingQuantityMilli - @Qty,
                            Status = CASE WHEN RemainingQuantityMilli - @Qty <= 0 THEN 4 ELSE Status END
                        WHERE BatchId = @BatchId;
                        """,
                        new { alloc.BatchId, Qty = alloc.QuantityMilli },
                        transaction: tx).ConfigureAwait(false);

                    await conn.ExecuteAsync(
                        """
                        INSERT INTO StockMovements (
                            ProductId, BatchId, MovementType, QuantityChangeMilli, UnitCostMinor,
                            ReferenceType, ReferenceId, Reason, CreatedAtUtc, CreatedByUserId
                        ) VALUES (
                            @ProductId, @BatchId, @MovementType, @QuantityChangeMilli, @UnitCostMinor,
                            'Sale', @ReferenceId, 'POS checkout', @CreatedAtUtc, @CreatedByUserId
                        );
                        """,
                        new
                        {
                            item.ProductId,
                            alloc.BatchId,
                            MovementType = (int)StockMovementType.Sale,
                            QuantityChangeMilli = -alloc.QuantityMilli,
                            alloc.UnitCostMinor,
                            ReferenceId = sale.ReceiptNumber,
                            CreatedAtUtc = nowUtc,
                            CreatedByUserId = sale.CashierUserId
                        },
                        transaction: tx).ConfigureAwait(false);
                }
            }

            await conn.ExecuteAsync(
                "UPDATE Sales SET TotalCogsMinor = @TotalCogsMinor WHERE SaleId = @SaleId;",
                new { SaleId = saleId, TotalCogsMinor = totalSaleCogs },
                transaction: tx).ConfigureAwait(false);

            var remainingChangeToDeductFromCash = sale.ChangeMinor;
            foreach (var payment in sale.Payments)
            {
                long? accountId = null;
                if (payment.Method == PaymentMethod.Cash)
                {
                    accountId = await conn.ExecuteScalarAsync<long?>(
                        "SELECT AccountId FROM FinancialAccounts WHERE AccountType = 1 AND IsActive = 1 ORDER BY AccountId LIMIT 1;",
                        transaction: tx).ConfigureAwait(false);
                }
                else if (payment.Method is PaymentMethod.Card or PaymentMethod.BankTransfer)
                {
                    accountId = await conn.ExecuteScalarAsync<long?>(
                        "SELECT AccountId FROM FinancialAccounts WHERE AccountType = 2 AND IsActive = 1 ORDER BY AccountId LIMIT 1;",
                        transaction: tx).ConfigureAwait(false);
                }

                await conn.ExecuteAsync(
                    """
                    INSERT INTO Payments (SaleId, Method, AmountMinor, TenderedAmountMinor, AccountId, Reference, PaidAtUtc)
                    VALUES (@SaleId, @Method, @AmountMinor, @TenderedAmountMinor, @AccountId, @Reference, @PaidAtUtc);
                    """,
                    new
                    {
                        SaleId = saleId,
                        Method = (int)payment.Method,
                        payment.AmountMinor,
                        TenderedAmountMinor = payment.TenderedAmountMinor ?? payment.AmountMinor,
                        AccountId = payment.AccountId ?? accountId,
                        payment.Reference,
                        PaidAtUtc = nowUtc
                    },
                    transaction: tx).ConfigureAwait(false);

                // Only physical Cash affects the cash drawer session (net of change).
                if (payment.Method == PaymentMethod.Cash && accountId.HasValue && sale.CashSessionId.HasValue)
                {
                    var deduct = Math.Min(payment.AmountMinor, remainingChangeToDeductFromCash);
                    remainingChangeToDeductFromCash -= deduct;
                    var netCashIn = payment.AmountMinor - deduct;
                    if (netCashIn > 0)
                    {
                        await conn.ExecuteAsync(
                            """
                            INSERT INTO CashMovements (
                                CashSessionId, AccountId, MovementType, AmountMinor,
                                ReferenceType, ReferenceId, Reason, CreatedByUserId, CreatedAtUtc
                            ) VALUES (
                                @SessionId, @AccountId, @MovementType, @AmountMinor,
                                'Sale', @RefId, 'POS cash sale', @UserId, @Now
                            );
                            """,
                            new
                            {
                                SessionId = sale.CashSessionId.Value,
                                AccountId = accountId.Value,
                                MovementType = (int)CashMovementType.CashSale,
                                AmountMinor = netCashIn,
                                RefId = sale.ReceiptNumber,
                                UserId = sale.CashierUserId,
                                Now = nowUtc
                            },
                            transaction: tx).ConfigureAwait(false);
                    }
                }
                else if (payment.Method == PaymentMethod.CustomerCredit)
                {
                    if (!sale.CustomerId.HasValue)
                        throw new ValidationException("Customer is required for credit sales.");

                    var limit = await conn.ExecuteScalarAsync<long?>(
                        "SELECT CreditLimitMinor FROM Customers WHERE CustomerId = @CustomerId AND IsActive = 1;",
                        new { CustomerId = sale.CustomerId.Value },
                        transaction: tx).ConfigureAwait(false)
                        ?? throw new EntityNotFoundException("Customer", sale.CustomerId.Value);

                    var currentBalance = await conn.ExecuteScalarAsync<long?>(
                        "SELECT OutstandingBalanceMinor FROM CustomerAccounts WHERE CustomerId = @CustomerId;",
                        new { CustomerId = sale.CustomerId.Value },
                        transaction: tx).ConfigureAwait(false) ?? 0L;

                    var newBalance = currentBalance + payment.AmountMinor;
                    if (newBalance > limit)
                        throw new DomainException($"Credit limit exceeded. Available credit: {Money.Format(Math.Max(0L, limit - currentBalance))}.");

                    await conn.ExecuteAsync(
                        """
                        INSERT INTO CustomerAccounts (CustomerId, OutstandingBalanceMinor, UpdatedAtUtc)
                        VALUES (@CustomerId, @NewBalance, @Now)
                        ON CONFLICT(CustomerId) DO UPDATE SET OutstandingBalanceMinor = @NewBalance, UpdatedAtUtc = @Now;
                        """,
                        new { CustomerId = sale.CustomerId.Value, NewBalance = newBalance, Now = nowUtc },
                        transaction: tx).ConfigureAwait(false);

                    await conn.ExecuteAsync(
                        """
                        INSERT INTO CustomerLedger (
                            CustomerId, EntryType, AmountMinor, BalanceAfterMinor,
                            ReferenceType, ReferenceId, Notes, CreatedByUserId, CreatedAtUtc
                        ) VALUES (
                            @CustomerId, @EntryType, @AmountMinor, @BalanceAfterMinor,
                            'Sale', @RefId, 'Credit sale', @UserId, @Now
                        );
                        """,
                        new
                        {
                            CustomerId = sale.CustomerId.Value,
                            EntryType = (int)CustomerLedgerEntryType.CreditSale,
                            payment.AmountMinor,
                            BalanceAfterMinor = newBalance,
                            RefId = sale.ReceiptNumber,
                            UserId = sale.CashierUserId,
                            Now = nowUtc
                        },
                        transaction: tx).ConfigureAwait(false);
                }
                else if (payment.Method == PaymentMethod.StoreCredit)
                {
                    if (!sale.CustomerId.HasValue)
                        throw new ValidationException("Customer is required for store credit payments.");

                    var storeCredit = await conn.ExecuteScalarAsync<long?>(
                        "SELECT StoreCreditBalanceMinor FROM Customers WHERE CustomerId = @CustomerId AND IsActive = 1;",
                        new { CustomerId = sale.CustomerId.Value },
                        transaction: tx).ConfigureAwait(false)
                        ?? throw new EntityNotFoundException("Customer", sale.CustomerId.Value);

                    if (payment.AmountMinor > storeCredit)
                        throw new DomainException($"Insufficient store credit. Available: {Money.Format(storeCredit)}.");

                    var newStoreCredit = storeCredit - payment.AmountMinor;
                    await conn.ExecuteAsync(
                        "UPDATE Customers SET StoreCreditBalanceMinor = @Bal, UpdatedAtUtc = @Now WHERE CustomerId = @CustomerId;",
                        new { CustomerId = sale.CustomerId.Value, Bal = newStoreCredit, Now = nowUtc },
                        transaction: tx).ConfigureAwait(false);

                    var currentBalance = await conn.ExecuteScalarAsync<long?>(
                        "SELECT OutstandingBalanceMinor FROM CustomerAccounts WHERE CustomerId = @CustomerId;",
                        new { CustomerId = sale.CustomerId.Value },
                        transaction: tx).ConfigureAwait(false) ?? 0L;

                    await conn.ExecuteAsync(
                        """
                        INSERT INTO CustomerLedger (
                            CustomerId, EntryType, AmountMinor, BalanceAfterMinor,
                            ReferenceType, ReferenceId, Notes, CreatedByUserId, CreatedAtUtc
                        ) VALUES (
                            @CustomerId, @EntryType, @AmountMinor, @BalanceAfterMinor,
                            'Sale', @RefId, 'Store credit redeemed', @UserId, @Now
                        );
                        """,
                        new
                        {
                            CustomerId = sale.CustomerId.Value,
                            EntryType = (int)CustomerLedgerEntryType.StoreCreditUsed,
                            AmountMinor = -payment.AmountMinor,
                            BalanceAfterMinor = currentBalance,
                            RefId = sale.ReceiptNumber,
                            UserId = sale.CashierUserId,
                            Now = nowUtc
                        },
                        transaction: tx).ConfigureAwait(false);
                }
            }

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            sale.SaleId = saleId;
            sale.TotalCogsMinor = totalSaleCogs;
            return saleId;
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    public async Task VoidSaleAtomicAsync(long saleId, string reason, long voidedByUserId, DateTime todayLocal, long? cashSessionId = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(reason))
            throw new ValidationException("Void reason is required.");

        var nowUtc = DateTime.UtcNow.ToString("O");
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var tx = conn.BeginTransaction(deferred: false);
        try
        {
            var saleRow = await conn.QuerySingleOrDefaultAsync<SaleRow>(
                "SELECT * FROM Sales WHERE SaleId = @SaleId;",
                new { SaleId = saleId },
                transaction: tx).ConfigureAwait(false)
                ?? throw new EntityNotFoundException("Sale", saleId);

            if ((SaleStatus)saleRow.Status == SaleStatus.Voided)
                throw new DomainException("Sale is already voided.");

            if ((SaleStatus)saleRow.Status != SaleStatus.Completed)
                throw new DomainException("Sales with existing returns cannot be voided; process a return instead.");

            // Restore exact FEFO batch allocations back into stock
            var allocs = await conn.QueryAsync<(long ProductId, long BatchId, long QuantityMilli, long UnitCostMinor)>(
                """
                SELECT si.ProductId, a.BatchId, a.QuantityMilli, a.UnitCostMinor
                FROM SaleBatchAllocations a
                INNER JOIN SaleItems si ON si.SaleItemId = a.SaleItemId
                WHERE si.SaleId = @SaleId;
                """,
                new { SaleId = saleId },
                transaction: tx).ConfigureAwait(false);

            foreach (var al in allocs)
            {
                await conn.ExecuteAsync(
                    """
                    UPDATE StockBatches
                    SET RemainingQuantityMilli = RemainingQuantityMilli + @Qty,
                        Status = CASE WHEN Status = 4 THEN 1 ELSE Status END
                    WHERE BatchId = @BatchId;
                    """,
                    new { al.BatchId, Qty = al.QuantityMilli },
                    transaction: tx).ConfigureAwait(false);

                await conn.ExecuteAsync(
                    """
                    INSERT INTO StockMovements (
                        ProductId, BatchId, MovementType, QuantityChangeMilli, UnitCostMinor,
                        ReferenceType, ReferenceId, Reason, CreatedAtUtc, CreatedByUserId
                    ) VALUES (
                        @ProductId, @BatchId, @MovementType, @Qty, @UnitCostMinor,
                        'SaleVoid', @RefId, @Reason, @Now, @UserId
                    );
                    """,
                    new
                    {
                        al.ProductId,
                        al.BatchId,
                        MovementType = (int)StockMovementType.ManualAdjustment,
                        Qty = al.QuantityMilli,
                        al.UnitCostMinor,
                        RefId = saleRow.ReceiptNumber,
                        Reason = $"Voided sale: {reason.Trim()}",
                        Now = nowUtc,
                        UserId = voidedByUserId
                    },
                    transaction: tx).ConfigureAwait(false);
            }

            // Reverse credit / store credit / cash drawer effects
            var payments = (await conn.QueryAsync<PaymentRow>(
                "SELECT * FROM Payments WHERE SaleId = @SaleId;",
                new { SaleId = saleId },
                transaction: tx).ConfigureAwait(false)).ToList();

            var remainingChange = saleRow.ChangeMinor;
            foreach (var p in payments)
            {
                var method = (PaymentMethod)p.Method;
                if (method == PaymentMethod.Cash)
                {
                    var deduct = Math.Min(p.AmountMinor, remainingChange);
                    remainingChange -= deduct;
                    var netCash = p.AmountMinor - deduct;
                    if (netCash > 0)
                    {
                        if (!cashSessionId.HasValue)
                            throw new ValidationException("An open cash session is required to void a cash sale.");

                        var cashAccountId = await conn.ExecuteScalarAsync<long?>(
                            "SELECT AccountId FROM FinancialAccounts WHERE AccountType = 1 AND IsActive = 1 ORDER BY AccountId LIMIT 1;",
                            transaction: tx).ConfigureAwait(false);
                        if (cashAccountId.HasValue)
                        {
                            await conn.ExecuteAsync(
                                """
                                INSERT INTO CashMovements (
                                    CashSessionId, AccountId, MovementType, AmountMinor,
                                    ReferenceType, ReferenceId, Reason, CreatedByUserId, CreatedAtUtc
                                ) VALUES (
                                    @SessionId, @AccountId, @MovementType, @AmountMinor,
                                    'SaleVoid', @RefId, @Reason, @UserId, @Now
                                );
                                """,
                                new
                                {
                                    SessionId = cashSessionId.Value,
                                    AccountId = cashAccountId.Value,
                                    MovementType = (int)CashMovementType.CashRefund,
                                    AmountMinor = -netCash,
                                    RefId = saleRow.ReceiptNumber,
                                    Reason = $"Voided sale refund: {reason.Trim()}",
                                    UserId = voidedByUserId,
                                    Now = nowUtc
                                },
                                transaction: tx).ConfigureAwait(false);
                        }
                    }
                }
                else if (method == PaymentMethod.CustomerCredit && saleRow.CustomerId.HasValue)
                {
                    var cur = await conn.ExecuteScalarAsync<long?>(
                        "SELECT OutstandingBalanceMinor FROM CustomerAccounts WHERE CustomerId = @Cid;",
                        new { Cid = saleRow.CustomerId.Value },
                        transaction: tx).ConfigureAwait(false) ?? 0L;
                    var updated = Math.Max(0L, cur - p.AmountMinor);
                    await conn.ExecuteAsync(
                        "UPDATE CustomerAccounts SET OutstandingBalanceMinor = @Bal, UpdatedAtUtc = @Now WHERE CustomerId = @Cid;",
                        new { Cid = saleRow.CustomerId.Value, Bal = updated, Now = nowUtc },
                        transaction: tx).ConfigureAwait(false);
                    await conn.ExecuteAsync(
                        """
                        INSERT INTO CustomerLedger (
                            CustomerId, EntryType, AmountMinor, BalanceAfterMinor,
                            ReferenceType, ReferenceId, Notes, CreatedByUserId, CreatedAtUtc
                        ) VALUES (
                            @Cid, @EntryType, @Amt, @Bal, 'SaleVoid', @RefId, @Notes, @Uid, @Now
                        );
                        """,
                        new
                        {
                            Cid = saleRow.CustomerId.Value,
                            EntryType = (int)CustomerLedgerEntryType.Adjustment,
                            Amt = -p.AmountMinor,
                            Bal = updated,
                            RefId = saleRow.ReceiptNumber,
                            Notes = $"Voided credit sale: {reason.Trim()}",
                            Uid = voidedByUserId,
                            Now = nowUtc
                        },
                        transaction: tx).ConfigureAwait(false);
                }
                else if (method == PaymentMethod.StoreCredit && saleRow.CustomerId.HasValue)
                {
                    await conn.ExecuteAsync(
                        "UPDATE Customers SET StoreCreditBalanceMinor = StoreCreditBalanceMinor + @Amt, UpdatedAtUtc = @Now WHERE CustomerId = @Cid;",
                        new { Cid = saleRow.CustomerId.Value, Amt = p.AmountMinor, Now = nowUtc },
                        transaction: tx).ConfigureAwait(false);

                    var currentBalance = await conn.ExecuteScalarAsync<long?>(
                        "SELECT OutstandingBalanceMinor FROM CustomerAccounts WHERE CustomerId = @Cid;",
                        new { Cid = saleRow.CustomerId.Value },
                        transaction: tx).ConfigureAwait(false) ?? 0L;

                    await conn.ExecuteAsync(
                        """
                        INSERT INTO CustomerLedger (
                            CustomerId, EntryType, AmountMinor, BalanceAfterMinor,
                            ReferenceType, ReferenceId, Notes, CreatedByUserId, CreatedAtUtc
                        ) VALUES (
                            @Cid, @EntryType, @Amt, @Bal, 'SaleVoid', @RefId, @Notes, @Uid, @Now
                        );
                        """,
                        new
                        {
                            Cid = saleRow.CustomerId.Value,
                            EntryType = (int)CustomerLedgerEntryType.Adjustment,
                            Amt = p.AmountMinor,
                            Bal = currentBalance,
                            RefId = saleRow.ReceiptNumber,
                            Notes = $"Voided store credit sale: {reason.Trim()}",
                            Uid = voidedByUserId,
                            Now = nowUtc
                        },
                        transaction: tx).ConfigureAwait(false);
                }
            }

            await conn.ExecuteAsync(
                """
                UPDATE Sales
                SET Status = 4, VoidedAtUtc = @Now, VoidedByUserId = @Uid, VoidReason = @Reason
                WHERE SaleId = @SaleId;
                """,
                new { SaleId = saleId, Now = nowUtc, Uid = voidedByUserId, Reason = reason.Trim() },
                transaction: tx).ConfigureAwait(false);

            await conn.ExecuteAsync(
                """
                INSERT INTO AuditLogs (UserId, Action, EntityType, EntityId, Details, CreatedAtUtc)
                VALUES (@Uid, 'sale.voided', 'Sale', @EntityId, @Details, @Now);
                """,
                new { Uid = voidedByUserId, EntityId = saleId.ToString(), Details = $"Voided {saleRow.ReceiptNumber}: {reason.Trim()}", Now = nowUtc },
                transaction: tx).ConfigureAwait(false);

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    public async Task<long> HoldCartAsync(HeldCart heldCart, CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow.ToString("O");
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await conn.ExecuteScalarAsync<long>(
            """
            INSERT INTO HeldCarts (Label, CartJson, CashierUserId, CreatedAtUtc, UpdatedAtUtc)
            VALUES (@Label, @CartJson, @CashierUserId, @Now, @Now);
            SELECT last_insert_rowid();
            """,
            new { heldCart.Label, heldCart.CartJson, heldCart.CashierUserId, Now = now }).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<HeldCart>> GetHeldCartsAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<HeldCartRow>("SELECT * FROM HeldCarts ORDER BY HeldCartId DESC;").ConfigureAwait(false);
        return rows.Select(r => r.ToEntity()).ToList();
    }

    public async Task DeleteHeldCartAsync(long heldCartId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await conn.ExecuteAsync("DELETE FROM HeldCarts WHERE HeldCartId = @HeldCartId;", new { HeldCartId = heldCartId }).ConfigureAwait(false);
    }

    public async Task<IReadOnlyDictionary<long, long>> GetReturnedQuantitiesBySaleAsync(long saleId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<(long SaleItemId, long ReturnedQty)>(
            """
            SELECT ri.SaleItemId, COALESCE(SUM(ri.QuantityMilli), 0) AS ReturnedQty
            FROM ReturnItems ri
            INNER JOIN Returns r ON r.ReturnId = ri.ReturnId
            WHERE r.SaleId = @SaleId AND r.ReturnType = 1 AND ri.SaleItemId IS NOT NULL
            GROUP BY ri.SaleItemId;
            """,
            new { SaleId = saleId }).ConfigureAwait(false);
        return rows.ToDictionary(r => r.SaleItemId, r => r.ReturnedQty);
    }

    public async Task<IReadOnlyList<SaleBatchAllocation>> GetBatchAllocationsForSaleItemAsync(long saleItemId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<SaleBatchAllocation>(
            "SELECT * FROM SaleBatchAllocations WHERE SaleItemId = @SaleItemId ORDER BY AllocationId ASC;",
            new { SaleItemId = saleItemId }).ConfigureAwait(false);
        return rows.ToList();
    }

    public async Task<long> RecordReturnAsync(ReturnRecord returnRecord, CancellationToken cancellationToken = default)
    {
        if (returnRecord.Items.Count == 0)
            throw new ValidationException("Return must include at least one item.");

        var nowUtc = (returnRecord.CreatedAtUtc == default ? DateTime.UtcNow : returnRecord.CreatedAtUtc).ToUniversalTime().ToString("O");
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var tx = conn.BeginTransaction(deferred: false);
        try
        {
            SaleReturnHeaderRow? saleHeader = null;
            if (returnRecord.ReturnType == ReturnType.Customer && returnRecord.SaleId.HasValue)
            {
                saleHeader = await conn.QuerySingleOrDefaultAsync<SaleReturnHeaderRow>(
                    "SELECT SaleId, Status, CustomerId, ReceiptNumber FROM Sales WHERE SaleId = @SaleId;",
                    new { SaleId = returnRecord.SaleId.Value },
                    transaction: tx).ConfigureAwait(false)
                    ?? throw new EntityNotFoundException("Sale", returnRecord.SaleId.Value);

                if ((SaleStatus)saleHeader.Status == SaleStatus.Voided)
                    throw new DomainException("Cannot return a voided sale.");

                if (returnRecord.RefundMethod is PaymentMethod.CustomerCredit or PaymentMethod.StoreCredit
                    && !saleHeader.CustomerId.HasValue)
                {
                    throw new DomainException("Customer is required for credit or store credit refunds.");
                }

                if (!Enum.IsDefined(typeof(PaymentMethod), returnRecord.RefundMethod)
                    || returnRecord.RefundMethod == PaymentMethod.Split)
                {
                    throw new ValidationException($"Unsupported refund method: {returnRecord.RefundMethod}.");
                }
            }

            var pendingReturnBySaleItem = new Dictionary<long, long>();

            foreach (var item in returnRecord.Items)
            {
                if (item.QuantityMilli <= 0)
                    throw new ValidationException("Return quantity must be greater than zero.");

                if (returnRecord.ReturnType == ReturnType.Customer && item.SaleItemId.HasValue)
                {
                    var soldQty = await conn.ExecuteScalarAsync<long?>(
                        "SELECT QuantityMilli FROM SaleItems WHERE SaleItemId = @SaleItemId;",
                        new { item.SaleItemId },
                        transaction: tx).ConfigureAwait(false)
                        ?? throw new EntityNotFoundException("SaleItem", item.SaleItemId.Value);

                    var alreadyReturned = await conn.ExecuteScalarAsync<long>(
                        """
                        SELECT COALESCE(SUM(ri.QuantityMilli), 0)
                        FROM ReturnItems ri
                        INNER JOIN Returns r ON r.ReturnId = ri.ReturnId
                        WHERE ri.SaleItemId = @SaleItemId AND r.ReturnType = 1;
                        """,
                        new { item.SaleItemId },
                        transaction: tx).ConfigureAwait(false);

                    var batchPending = pendingReturnBySaleItem.TryGetValue(item.SaleItemId.Value, out var p) ? p : 0L;
                    if (alreadyReturned + batchPending + item.QuantityMilli > soldQty)
                    {
                        var remaining = Math.Max(0L, soldQty - alreadyReturned - batchPending);
                        throw new ValidationException($"Return quantity exceeds remaining returnable quantity ({Quantity.Format(remaining)}).");
                    }

                    pendingReturnBySaleItem[item.SaleItemId.Value] = batchPending + item.QuantityMilli;
                }
                else if (returnRecord.ReturnType == ReturnType.Supplier && item.BatchId.HasValue)
                {
                    var batch = await conn.QuerySingleOrDefaultAsync<BatchRow>(
                        "SELECT BatchId, BatchNumber, ProductId, RemainingQuantityMilli, UnitCostMinor, Status FROM StockBatches WHERE BatchId = @BatchId;",
                        new { item.BatchId },
                        transaction: tx).ConfigureAwait(false)
                        ?? throw new EntityNotFoundException("StockBatch", item.BatchId.Value);

                    if (batch.RemainingQuantityMilli < item.QuantityMilli)
                        throw new InsufficientStockException(batch.ProductId, batch.BatchNumber, item.QuantityMilli, batch.RemainingQuantityMilli);
                }
            }

            var returnId = await conn.ExecuteScalarAsync<long>(
                """
                INSERT INTO Returns (
                    ReturnNumber, ReturnType, SaleId, SupplierId, ReturnDate,
                    CreatedAtUtc, CreatedByUserId, TotalRefundMinor, RefundMethod, Reason
                ) VALUES (
                    @ReturnNumber, @ReturnType, @SaleId, @SupplierId, @ReturnDate,
                    @CreatedAtUtc, @CreatedByUserId, @TotalRefundMinor, @RefundMethod, @Reason
                );
                SELECT last_insert_rowid();
                """,
                new
                {
                    returnRecord.ReturnNumber,
                    ReturnType = (int)returnRecord.ReturnType,
                    returnRecord.SaleId,
                    returnRecord.SupplierId,
                    ReturnDate = returnRecord.ReturnDateLocal,
                    CreatedAtUtc = nowUtc,
                    returnRecord.CreatedByUserId,
                    returnRecord.TotalRefundMinor,
                    RefundMethod = (int)returnRecord.RefundMethod,
                    returnRecord.Reason
                },
                transaction: tx).ConfigureAwait(false);

            foreach (var item in returnRecord.Items)
            {
                var targetBatchId = item.BatchId;
                if (!targetBatchId.HasValue && returnRecord.ReturnType == ReturnType.Customer && item.SaleItemId.HasValue)
                {
                    targetBatchId = await conn.ExecuteScalarAsync<long?>(
                        "SELECT BatchId FROM SaleBatchAllocations WHERE SaleItemId = @SaleItemId ORDER BY AllocationId ASC LIMIT 1;",
                        new { item.SaleItemId },
                        transaction: tx).ConfigureAwait(false);
                }

                var shouldRestock = returnRecord.ReturnType == ReturnType.Customer
                                    && item.InspectionStatus == ItemInspectionStatus.Acceptable
                                    && targetBatchId.HasValue;

                await conn.ExecuteAsync(
                    """
                    INSERT INTO ReturnItems (
                        ReturnId, ProductId, SaleItemId, BatchId, QuantityMilli,
                        UnitAmountMinor, LineTotalMinor, InspectionStatus, Restocked, Reason
                    ) VALUES (
                        @ReturnId, @ProductId, @SaleItemId, @BatchId, @QuantityMilli,
                        @UnitAmountMinor, @LineTotalMinor, @InspectionStatus, @Restocked, @Reason
                    );
                    """,
                    new
                    {
                        ReturnId = returnId,
                        item.ProductId,
                        item.SaleItemId,
                        BatchId = targetBatchId,
                        item.QuantityMilli,
                        item.UnitAmountMinor,
                        item.LineTotalMinor,
                        InspectionStatus = (int)item.InspectionStatus,
                        Restocked = shouldRestock ? 1 : 0,
                        item.Reason
                    },
                    transaction: tx).ConfigureAwait(false);

                if (shouldRestock)
                {
                    await conn.ExecuteAsync(
                        """
                        UPDATE StockBatches
                        SET RemainingQuantityMilli = RemainingQuantityMilli + @Qty,
                            Status = CASE WHEN Status = 4 THEN 1 ELSE Status END
                        WHERE BatchId = @BatchId;
                        """,
                        new { BatchId = targetBatchId, Qty = item.QuantityMilli },
                        transaction: tx).ConfigureAwait(false);

                    await conn.ExecuteAsync(
                        """
                        INSERT INTO StockMovements (
                            ProductId, BatchId, MovementType, QuantityChangeMilli, UnitCostMinor,
                            ReferenceType, ReferenceId, Reason, CreatedAtUtc, CreatedByUserId
                        ) VALUES (
                            @ProductId, @BatchId, @MovementType, @Qty, @UnitCostMinor,
                            'CustomerReturn', @ReferenceId, @Reason, @CreatedAtUtc, @CreatedByUserId
                        );
                        """,
                        new
                        {
                            item.ProductId,
                            BatchId = targetBatchId,
                            MovementType = (int)StockMovementType.CustomerReturn,
                            Qty = item.QuantityMilli,
                            UnitCostMinor = item.UnitAmountMinor,
                            ReferenceId = returnRecord.ReturnNumber,
                            Reason = item.Reason ?? returnRecord.Reason,
                            CreatedAtUtc = nowUtc,
                            returnRecord.CreatedByUserId
                        },
                        transaction: tx).ConfigureAwait(false);
                }
                else if (returnRecord.ReturnType == ReturnType.Supplier && targetBatchId.HasValue)
                {
                    await conn.ExecuteAsync(
                        """
                        UPDATE StockBatches
                        SET RemainingQuantityMilli = RemainingQuantityMilli - @Qty,
                            Status = CASE WHEN RemainingQuantityMilli - @Qty <= 0 THEN 4 ELSE Status END
                        WHERE BatchId = @BatchId AND RemainingQuantityMilli >= @Qty;
                        """,
                        new { BatchId = targetBatchId, Qty = item.QuantityMilli },
                        transaction: tx).ConfigureAwait(false);

                    await conn.ExecuteAsync(
                        """
                        INSERT INTO StockMovements (
                            ProductId, BatchId, MovementType, QuantityChangeMilli, UnitCostMinor,
                            ReferenceType, ReferenceId, Reason, CreatedAtUtc, CreatedByUserId
                        ) VALUES (
                            @ProductId, @BatchId, @MovementType, @Qty, @UnitCostMinor,
                            'SupplierReturn', @ReferenceId, @Reason, @CreatedAtUtc, @CreatedByUserId
                        );
                        """,
                        new
                        {
                            item.ProductId,
                            BatchId = targetBatchId,
                            MovementType = (int)StockMovementType.SupplierReturn,
                            Qty = -item.QuantityMilli,
                            UnitCostMinor = item.UnitAmountMinor,
                            ReferenceId = returnRecord.ReturnNumber,
                            Reason = item.Reason ?? returnRecord.Reason,
                            CreatedAtUtc = nowUtc,
                            returnRecord.CreatedByUserId
                        },
                        transaction: tx).ConfigureAwait(false);
                }
            }

            if (returnRecord.ReturnType == ReturnType.Customer && returnRecord.SaleId.HasValue)
            {
                var totalSold = await conn.ExecuteScalarAsync<long>(
                    "SELECT COALESCE(SUM(QuantityMilli), 0) FROM SaleItems WHERE SaleId = @SaleId;",
                    new { SaleId = returnRecord.SaleId.Value },
                    transaction: tx).ConfigureAwait(false);
                var totalReturned = await conn.ExecuteScalarAsync<long>(
                    """
                    SELECT COALESCE(SUM(ri.QuantityMilli), 0)
                    FROM ReturnItems ri
                    INNER JOIN Returns r ON r.ReturnId = ri.ReturnId
                    WHERE r.SaleId = @SaleId AND r.ReturnType = 1;
                    """,
                    new { SaleId = returnRecord.SaleId.Value },
                    transaction: tx).ConfigureAwait(false);

                var newStatus = (totalSold > 0 && totalReturned >= totalSold)
                    ? SaleStatus.FullyReturned
                    : SaleStatus.PartiallyReturned;

                await conn.ExecuteAsync(
                    "UPDATE Sales SET Status = @Status WHERE SaleId = @SaleId;",
                    new { Status = (int)newStatus, SaleId = returnRecord.SaleId.Value },
                    transaction: tx).ConfigureAwait(false);

                var totalRefundMinor = returnRecord.TotalRefundMinor;
                long? refundAccountId = null;
                if (returnRecord.RefundMethod == PaymentMethod.Cash)
                {
                    refundAccountId = await conn.ExecuteScalarAsync<long?>(
                        "SELECT AccountId FROM FinancialAccounts WHERE AccountType = 1 AND IsActive = 1 ORDER BY AccountId LIMIT 1;",
                        transaction: tx).ConfigureAwait(false);
                }
                else if (returnRecord.RefundMethod is PaymentMethod.Card or PaymentMethod.BankTransfer)
                {
                    refundAccountId = await conn.ExecuteScalarAsync<long?>(
                        "SELECT AccountId FROM FinancialAccounts WHERE AccountType = 2 AND IsActive = 1 ORDER BY AccountId LIMIT 1;",
                        transaction: tx).ConfigureAwait(false);
                }

                await conn.ExecuteAsync(
                    """
                    INSERT INTO Refunds (
                        ReturnId, SaleId, AccountId, CashSessionId, Method,
                        AmountMinor, Reference, RefundedByUserId, RefundedAtUtc
                    ) VALUES (
                        @ReturnId, @SaleId, @AccountId, @CashSessionId, @Method,
                        @AmountMinor, @Reference, @RefundedByUserId, @RefundedAtUtc
                    );
                    """,
                    new
                    {
                        ReturnId = returnId,
                        SaleId = saleHeader!.SaleId,
                        AccountId = refundAccountId,
                        CashSessionId = returnRecord.RefundMethod == PaymentMethod.Cash ? returnRecord.CashSessionId : null,
                        Method = (int)returnRecord.RefundMethod,
                        AmountMinor = totalRefundMinor,
                        Reference = returnRecord.ReturnNumber,
                        RefundedByUserId = returnRecord.CreatedByUserId,
                        RefundedAtUtc = nowUtc
                    },
                    transaction: tx).ConfigureAwait(false);

                if (returnRecord.RefundMethod == PaymentMethod.Cash && refundAccountId.HasValue && totalRefundMinor > 0)
                {
                    await conn.ExecuteAsync(
                        """
                        INSERT INTO CashMovements (
                            CashSessionId, AccountId, MovementType, AmountMinor,
                            ReferenceType, ReferenceId, Reason, CreatedByUserId, CreatedAtUtc
                        ) VALUES (
                            @SessionId, @AccountId, @MovementType, @AmountMinor,
                            'CustomerReturn', @RefId, @Reason, @UserId, @Now
                        );
                        """,
                        new
                        {
                            SessionId = returnRecord.CashSessionId,
                            AccountId = refundAccountId.Value,
                            MovementType = (int)CashMovementType.CashRefund,
                            AmountMinor = -totalRefundMinor,
                            RefId = returnRecord.ReturnNumber,
                            Reason = string.IsNullOrWhiteSpace(returnRecord.Reason)
                                ? $"Customer return refund ({saleHeader.ReceiptNumber})"
                                : returnRecord.Reason,
                            UserId = returnRecord.CreatedByUserId,
                            Now = nowUtc
                        },
                        transaction: tx).ConfigureAwait(false);
                }
                else if (returnRecord.RefundMethod == PaymentMethod.CustomerCredit)
                {
                    if (!saleHeader.CustomerId.HasValue)
                        throw new DomainException("Customer is required for customer credit refunds.");

                    if (totalRefundMinor > 0)
                    {
                        var customerId = saleHeader.CustomerId.Value;
                        var currentOutstanding = await conn.ExecuteScalarAsync<long?>(
                            "SELECT OutstandingBalanceMinor FROM CustomerAccounts WHERE CustomerId = @CustomerId;",
                            new { CustomerId = customerId },
                            transaction: tx).ConfigureAwait(false) ?? 0L;

                        var appliedToOutstanding = Math.Min(currentOutstanding, totalRefundMinor);
                        var excess = totalRefundMinor - appliedToOutstanding;
                        var newOutstanding = currentOutstanding - appliedToOutstanding;

                        if (appliedToOutstanding > 0)
                        {
                            await conn.ExecuteAsync(
                                """
                                INSERT INTO CustomerAccounts (CustomerId, OutstandingBalanceMinor, UpdatedAtUtc)
                                VALUES (@CustomerId, @NewBalance, @Now)
                                ON CONFLICT(CustomerId) DO UPDATE SET OutstandingBalanceMinor = @NewBalance, UpdatedAtUtc = @Now;
                                """,
                                new { CustomerId = customerId, NewBalance = newOutstanding, Now = nowUtc },
                                transaction: tx).ConfigureAwait(false);

                            await conn.ExecuteAsync(
                                """
                                INSERT INTO CustomerLedger (
                                    CustomerId, EntryType, AmountMinor, BalanceAfterMinor,
                                    ReferenceType, ReferenceId, Notes, CreatedByUserId, CreatedAtUtc
                                ) VALUES (
                                    @CustomerId, @EntryType, @AmountMinor, @BalanceAfterMinor,
                                    'CustomerReturn', @RefId, @Notes, @UserId, @Now
                                );
                                """,
                                new
                                {
                                    CustomerId = customerId,
                                    EntryType = (int)CustomerLedgerEntryType.Adjustment,
                                    AmountMinor = -appliedToOutstanding,
                                    BalanceAfterMinor = newOutstanding,
                                    RefId = saleHeader.ReceiptNumber,
                                    Notes = string.IsNullOrWhiteSpace(returnRecord.Reason)
                                        ? $"Credit return adjustment ({returnRecord.ReturnNumber})"
                                        : returnRecord.Reason,
                                    UserId = returnRecord.CreatedByUserId,
                                    Now = nowUtc
                                },
                                transaction: tx).ConfigureAwait(false);
                        }

                        if (excess > 0)
                        {
                            await conn.ExecuteAsync(
                                "UPDATE Customers SET StoreCreditBalanceMinor = StoreCreditBalanceMinor + @Amt, UpdatedAtUtc = @Now WHERE CustomerId = @CustomerId;",
                                new { CustomerId = customerId, Amt = excess, Now = nowUtc },
                                transaction: tx).ConfigureAwait(false);

                            await conn.ExecuteAsync(
                                """
                                INSERT INTO CustomerLedger (
                                    CustomerId, EntryType, AmountMinor, BalanceAfterMinor,
                                    ReferenceType, ReferenceId, Notes, CreatedByUserId, CreatedAtUtc
                                ) VALUES (
                                    @CustomerId, @EntryType, @AmountMinor, @BalanceAfterMinor,
                                    'CustomerReturn', @RefId, @Notes, @UserId, @Now
                                );
                                """,
                                new
                                {
                                    CustomerId = customerId,
                                    EntryType = (int)CustomerLedgerEntryType.StoreCreditIssued,
                                    AmountMinor = excess,
                                    BalanceAfterMinor = newOutstanding,
                                    RefId = saleHeader.ReceiptNumber,
                                    Notes = string.IsNullOrWhiteSpace(returnRecord.Reason)
                                        ? $"Excess return credited as store credit ({returnRecord.ReturnNumber})"
                                        : returnRecord.Reason,
                                    UserId = returnRecord.CreatedByUserId,
                                    Now = nowUtc
                                },
                                transaction: tx).ConfigureAwait(false);
                        }
                    }
                }
                else if (returnRecord.RefundMethod == PaymentMethod.StoreCredit)
                {
                    if (!saleHeader.CustomerId.HasValue)
                        throw new DomainException("Customer is required for store credit refunds.");

                    if (totalRefundMinor > 0)
                    {
                        var customerId = saleHeader.CustomerId.Value;
                        await conn.ExecuteAsync(
                            "UPDATE Customers SET StoreCreditBalanceMinor = StoreCreditBalanceMinor + @Amt, UpdatedAtUtc = @Now WHERE CustomerId = @CustomerId;",
                            new { CustomerId = customerId, Amt = totalRefundMinor, Now = nowUtc },
                            transaction: tx).ConfigureAwait(false);

                        var currentOutstanding = await conn.ExecuteScalarAsync<long?>(
                            "SELECT OutstandingBalanceMinor FROM CustomerAccounts WHERE CustomerId = @CustomerId;",
                            new { CustomerId = customerId },
                            transaction: tx).ConfigureAwait(false) ?? 0L;

                        await conn.ExecuteAsync(
                            """
                            INSERT INTO CustomerLedger (
                                CustomerId, EntryType, AmountMinor, BalanceAfterMinor,
                                ReferenceType, ReferenceId, Notes, CreatedByUserId, CreatedAtUtc
                            ) VALUES (
                                @CustomerId, @EntryType, @AmountMinor, @BalanceAfterMinor,
                                'CustomerReturn', @RefId, @Notes, @UserId, @Now
                            );
                            """,
                            new
                            {
                                CustomerId = customerId,
                                EntryType = (int)CustomerLedgerEntryType.StoreCreditIssued,
                                AmountMinor = totalRefundMinor,
                                BalanceAfterMinor = currentOutstanding,
                                RefId = saleHeader.ReceiptNumber,
                                Notes = string.IsNullOrWhiteSpace(returnRecord.Reason)
                                    ? $"Store credit issued for return ({returnRecord.ReturnNumber})"
                                    : returnRecord.Reason,
                                UserId = returnRecord.CreatedByUserId,
                                Now = nowUtc
                            },
                            transaction: tx).ConfigureAwait(false);
                    }
                }
            }

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            return returnId;
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    private static async Task<Sale> HydrateSaleAsync(Microsoft.Data.Sqlite.SqliteConnection conn, SaleRow row)
    {
        var sale = row.ToEntity();
        var items = await conn.QueryAsync<SaleItemRow>(
            "SELECT * FROM SaleItems WHERE SaleId = @SaleId ORDER BY SaleItemId ASC;",
            new { row.SaleId }).ConfigureAwait(false);
        sale.Items = items.Select(i => i.ToEntity()).ToList();

        var payments = await conn.QueryAsync<PaymentRow>(
            "SELECT * FROM Payments WHERE SaleId = @SaleId ORDER BY PaymentId ASC;",
            new { row.SaleId }).ConfigureAwait(false);
        sale.Payments = payments.Select(p => p.ToEntity()).ToList();

        return sale;
    }

    private sealed class SaleReturnHeaderRow
    {
        public long SaleId { get; set; }
        public long Status { get; set; }
        public long? CustomerId { get; set; }
        public string ReceiptNumber { get; set; } = string.Empty;
    }

    private sealed class BatchRow
    {
        public long BatchId { get; set; }
        public string BatchNumber { get; set; } = string.Empty;
        public long ProductId { get; set; }
        public long RemainingQuantityMilli { get; set; }
        public long UnitCostMinor { get; set; }
        public long Status { get; set; }
    }

    private sealed class SaleRow
    {
        public long SaleId { get; set; }
        public string TransactionId { get; set; } = string.Empty;
        public string ReceiptNumber { get; set; } = string.Empty;
        public string StoreId { get; set; } = string.Empty;
        public string TerminalId { get; set; } = string.Empty;
        public string IdempotencyKey { get; set; } = string.Empty;
        public string SaleDate { get; set; } = string.Empty;
        public string CreatedAtUtc { get; set; } = string.Empty;
        public long CashierUserId { get; set; }
        public long SubtotalMinor { get; set; }
        public long ItemDiscountTotalMinor { get; set; }
        public long BillDiscountType { get; set; }
        public string BillDiscountValue { get; set; } = "0";
        public long BillDiscountMinor { get; set; }
        public long CardSurchargeMinor { get; set; }
        public long TotalMinor { get; set; }
        public long TotalCogsMinor { get; set; }
        public long PaidTotalMinor { get; set; }
        public long ChangeMinor { get; set; }
        public long Status { get; set; }
        public string? Notes { get; set; }
        public long? CashSessionId { get; set; }
        public long? CustomerId { get; set; }
        public long TaxTotalMinor { get; set; }
        public string? VoidedAtUtc { get; set; }
        public long? VoidedByUserId { get; set; }
        public string? VoidReason { get; set; }

        public Sale ToEntity() => new()
        {
            SaleId = SaleId,
            TransactionId = TransactionId,
            ReceiptNumber = ReceiptNumber,
            StoreId = StoreId,
            TerminalId = TerminalId,
            IdempotencyKey = IdempotencyKey,
            SaleDateLocal = SaleDate,
            CreatedAtUtc = DateTime.Parse(CreatedAtUtc, null, DateTimeStyles.RoundtripKind),
            CashierUserId = CashierUserId,
            SubtotalMinor = SubtotalMinor,
            ItemDiscountTotalMinor = ItemDiscountTotalMinor,
            BillDiscountType = (DiscountType)BillDiscountType,
            BillDiscountValue = decimal.TryParse(BillDiscountValue, NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? d : 0m,
            BillDiscountMinor = BillDiscountMinor,
            CardSurchargeMinor = CardSurchargeMinor,
            TotalMinor = TotalMinor,
            TotalCogsMinor = TotalCogsMinor,
            PaidTotalMinor = PaidTotalMinor,
            ChangeMinor = ChangeMinor,
            Status = (SaleStatus)Status,
            Notes = Notes,
            CashSessionId = CashSessionId,
            CustomerId = CustomerId,
            TaxTotalMinor = TaxTotalMinor,
            VoidedAtUtc = string.IsNullOrEmpty(VoidedAtUtc) ? null : DateTime.Parse(VoidedAtUtc, null, DateTimeStyles.RoundtripKind),
            VoidedByUserId = VoidedByUserId,
            VoidReason = VoidReason
        };
    }

    private sealed class SaleItemRow
    {
        public long SaleItemId { get; set; }
        public long SaleId { get; set; }
        public long ProductId { get; set; }
        public string ProductName { get; set; } = string.Empty;
        public string Sku { get; set; } = string.Empty;
        public string UnitCode { get; set; } = string.Empty;
        public long QuantityMilli { get; set; }
        public long UnitPriceMinor { get; set; }
        public long DiscountType { get; set; }
        public string DiscountValue { get; set; } = "0";
        public long DiscountMinor { get; set; }
        public long LineTotalMinor { get; set; }
        public long CogsMinor { get; set; }

        public SaleItem ToEntity() => new()
        {
            SaleItemId = SaleItemId,
            SaleId = SaleId,
            ProductId = ProductId,
            ProductName = ProductName,
            Sku = Sku,
            UnitCode = UnitCode,
            QuantityMilli = QuantityMilli,
            UnitPriceMinor = UnitPriceMinor,
            DiscountType = (DiscountType)DiscountType,
            DiscountValue = decimal.TryParse(DiscountValue, NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? d : 0m,
            DiscountMinor = DiscountMinor,
            LineTotalMinor = LineTotalMinor,
            CogsMinor = CogsMinor
        };
    }

    private sealed class PaymentRow
    {
        public long PaymentId { get; set; }
        public long SaleId { get; set; }
        public long Method { get; set; }
        public long AmountMinor { get; set; }
        public long? TenderedAmountMinor { get; set; }
        public long? AccountId { get; set; }
        public string? Reference { get; set; }
        public string PaidAtUtc { get; set; } = string.Empty;

        public Payment ToEntity() => new()
        {
            PaymentId = PaymentId,
            SaleId = SaleId,
            Method = (PaymentMethod)Method,
            AmountMinor = AmountMinor,
            TenderedAmountMinor = TenderedAmountMinor,
            AccountId = AccountId,
            Reference = Reference,
            PaidAtUtc = DateTime.Parse(PaidAtUtc, null, DateTimeStyles.RoundtripKind)
        };
    }

    private sealed class HeldCartRow
    {
        public long HeldCartId { get; set; }
        public string Label { get; set; } = string.Empty;
        public string CartJson { get; set; } = string.Empty;
        public long CashierUserId { get; set; }
        public string CreatedAtUtc { get; set; } = string.Empty;
        public string UpdatedAtUtc { get; set; } = string.Empty;

        public HeldCart ToEntity() => new()
        {
            HeldCartId = HeldCartId,
            Label = Label,
            CartJson = CartJson,
            CashierUserId = CashierUserId,
            CreatedAtUtc = DateTime.Parse(CreatedAtUtc, null, DateTimeStyles.RoundtripKind),
            UpdatedAtUtc = DateTime.Parse(UpdatedAtUtc, null, DateTimeStyles.RoundtripKind)
        };
    }
}
