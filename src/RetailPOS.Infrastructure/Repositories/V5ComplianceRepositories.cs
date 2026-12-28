using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dapper;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Exceptions;
using RetailPOS.Infrastructure.Database;

namespace RetailPOS.Infrastructure.Repositories;

public sealed record JournalEntry(
    long JournalId,
    long SequenceNumber,
    string EventType,
    string TerminalId,
    long? UserId,
    string? ReferenceNumber,
    string PayloadJson,
    string PrevHash,
    string EntryHash,
    DateTime CreatedAtUtc);

public sealed record JournalVerificationResult(bool IsValid, int EntriesChecked, string? Error);

public sealed record ZReportSummary(
    string ZReportNumber,
    string BusinessDate,
    long GrossSalesMinor,
    long DiscountsMinor,
    long ReturnsMinor,
    long NetSalesMinor,
    long VatTotalMinor,
    int VoidCount,
    long VoidTotalMinor,
    long ExpectedCashMinor,
    long ActualCashMinor,
    long VarianceMinor);

/// <summary>
/// Tamper-evident hash-chained Electronic Journal (ECRS-style enterprise audit trail).
/// Every entry commits SHA-256(PrevHash | Sequence | EventType | Ref | Payload | TimestampUtc).
/// </summary>
public sealed class ElectronicJournalRepository
{
    public const string GenesisHash = "GENESIS-00000000000000000000000000000000000000000000000000000000";
    private readonly ISqliteConnectionFactory _connectionFactory;

    public ElectronicJournalRepository(ISqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<JournalEntry> AppendAsync(
        string eventType,
        string terminalId,
        long? userId,
        string? referenceNumber,
        object payload,
        CancellationToken cancellationToken = default)
    {
        var payloadJson = payload is string s ? s : JsonSerializer.Serialize(payload);
        var nowUtc = DateTime.UtcNow;
        var nowStr = nowUtc.ToString("O");

        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var tx = conn.BeginTransaction(deferred: false);
        try
        {
            var last = await conn.QuerySingleOrDefaultAsync<dynamic>(
                "SELECT SequenceNumber, EntryHash FROM ElectronicJournal ORDER BY SequenceNumber DESC LIMIT 1;",
                transaction: tx).ConfigureAwait(false);

            var seq = last is null ? 1L : ((long)last.SequenceNumber) + 1L;
            var prevHash = last is null ? GenesisHash : (string)last.EntryHash;
            var entryHash = ComputeEntryHash(prevHash, seq, eventType, referenceNumber ?? string.Empty, payloadJson, nowStr);

            var id = await conn.ExecuteScalarAsync<long>(
                """
                INSERT INTO ElectronicJournal (
                    SequenceNumber, EventType, TerminalId, UserId, ReferenceNumber,
                    PayloadJson, PrevHash, EntryHash, CreatedAtUtc
                ) VALUES (
                    @Seq, @EventType, @TerminalId, @UserId, @Ref,
                    @Payload, @PrevHash, @EntryHash, @Now
                );
                SELECT last_insert_rowid();
                """,
                new { Seq = seq, EventType = eventType, TerminalId = terminalId, UserId = userId, Ref = referenceNumber, Payload = payloadJson, PrevHash = prevHash, EntryHash = entryHash, Now = nowStr },
                transaction: tx).ConfigureAwait(false);

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            return new JournalEntry(id, seq, eventType, terminalId, userId, referenceNumber, payloadJson, prevHash, entryHash, nowUtc);
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    public async Task<JournalVerificationResult> VerifyChainAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = (await conn.QueryAsync<dynamic>(
            "SELECT * FROM ElectronicJournal ORDER BY SequenceNumber ASC;").ConfigureAwait(false)).ToList();

        var expectedPrev = GenesisHash;
        long expectedSeq = 1;
        var checkedCount = 0;

        foreach (var r in rows)
        {
            checkedCount++;
            var seq = (long)r.SequenceNumber;
            if (seq != expectedSeq)
                return new JournalVerificationResult(false, checkedCount, $"Sequence gap detected: expected {expectedSeq}, found {seq}.");

            var prev = (string)r.PrevHash;
            if (!string.Equals(prev, expectedPrev, StringComparison.Ordinal))
                return new JournalVerificationResult(false, checkedCount, $"PrevHash mismatch at sequence {seq}.");

            var actualHash = (string)r.EntryHash;
            var recomputed = ComputeEntryHash(
                prev, seq, (string)r.EventType, (string?)r.ReferenceNumber ?? string.Empty, (string)r.PayloadJson, (string)r.CreatedAtUtc);

            if (!string.Equals(actualHash, recomputed, StringComparison.Ordinal))
                return new JournalVerificationResult(false, checkedCount, $"Tampering detected at sequence {seq} ({(string)r.EventType}).");

            expectedPrev = actualHash;
            expectedSeq++;
        }

        return new JournalVerificationResult(true, checkedCount, null);
    }

    public async Task<IReadOnlyList<JournalEntry>> GetRecentAsync(int limit = 100, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<dynamic>(
            "SELECT * FROM ElectronicJournal ORDER BY SequenceNumber DESC LIMIT @Limit;",
            new { Limit = limit }).ConfigureAwait(false);
        return rows.Select(r => new JournalEntry(
            (long)r.JournalId,
            (long)r.SequenceNumber,
            (string)r.EventType,
            (string)r.TerminalId,
            (long?)r.UserId,
            (string?)r.ReferenceNumber,
            (string)r.PayloadJson,
            (string)r.PrevHash,
            (string)r.EntryHash,
            DateTime.Parse((string)r.CreatedAtUtc, null, DateTimeStyles.RoundtripKind))).ToList();
    }

    public async Task<int> ExportYearlyArchiveAsync(int year, string outputFilePath, CancellationToken cancellationToken = default)
    {
        var prefix = $"{year:D4}-";
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = (await conn.QueryAsync<dynamic>(
            "SELECT * FROM ElectronicJournal WHERE CreatedAtUtc LIKE @Prefix ORDER BY SequenceNumber ASC;",
            new { Prefix = prefix + "%" }).ConfigureAwait(false)).ToList();

        var sb = new StringBuilder();
        foreach (var r in rows)
        {
            sb.AppendLine(JsonSerializer.Serialize(new
            {
                SequenceNumber = (long)r.SequenceNumber,
                EventType = (string)r.EventType,
                TerminalId = (string)r.TerminalId,
                UserId = (long?)r.UserId,
                ReferenceNumber = (string?)r.ReferenceNumber,
                PayloadJson = (string)r.PayloadJson,
                PrevHash = (string)r.PrevHash,
                EntryHash = (string)r.EntryHash,
                CreatedAtUtc = (string)r.CreatedAtUtc
            }));
        }
        await File.WriteAllTextAsync(outputFilePath, sb.ToString(), Encoding.UTF8, cancellationToken).ConfigureAwait(false);
        return rows.Count;
    }

    public static string ComputeEntryHash(string prevHash, long sequence, string eventType, string reference, string payloadJson, string createdAtUtc)
    {
        var canonical = $"{prevHash}|{sequence}|{eventType}|{reference}|{payloadJson}|{createdAtUtc}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }
}

public sealed class ZReportRepository
{
    private readonly ISqliteConnectionFactory _connectionFactory;
    private readonly ElectronicJournalRepository _ej;

    public ZReportRepository(ISqliteConnectionFactory connectionFactory, ElectronicJournalRepository ej)
    {
        _connectionFactory = connectionFactory;
        _ej = ej;
    }

    public async Task<ZReportSummary> BuildXReportAsync(string businessDateLocal, long? cashSessionId = null, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        (long Gross, long Discounts, long Total, long Vat) sales;
        (int Cnt, long Total) voids;
        long returns;

        if (cashSessionId.HasValue)
        {
            sales = await conn.QuerySingleAsync<(long Gross, long Discounts, long Total, long Vat)>(
                """
                SELECT COALESCE(SUM(s.SubtotalMinor), 0),
                       COALESCE(SUM(s.ItemDiscountTotalMinor + s.BillDiscountMinor), 0),
                       COALESCE(SUM(s.TotalMinor), 0),
                       COALESCE(SUM(s.TaxTotalMinor), 0)
                FROM Sales s
                WHERE s.CashSessionId = @CashSessionId AND s.Status <> 4;
                """,
                new { CashSessionId = cashSessionId.Value }).ConfigureAwait(false);

            voids = await conn.QuerySingleAsync<(int Cnt, long Total)>(
                "SELECT COUNT(*), COALESCE(SUM(s.TotalMinor), 0) FROM Sales s WHERE s.CashSessionId = @CashSessionId AND s.Status = 4;",
                new { CashSessionId = cashSessionId.Value }).ConfigureAwait(false);

            returns = await conn.ExecuteScalarAsync<long>(
                """
                SELECT COALESCE(SUM(r.TotalRefundMinor), 0)
                FROM Returns r
                WHERE r.ReturnType = 1
                  AND COALESCE((SELECT MAX(rf.CashSessionId) FROM Refunds rf WHERE rf.ReturnId = r.ReturnId),
                               (SELECT s.CashSessionId FROM Sales s WHERE s.SaleId = r.SaleId)) = @CashSessionId;
                """,
                new { CashSessionId = cashSessionId.Value }).ConfigureAwait(false);
        }
        else
        {
            sales = await conn.QuerySingleAsync<(long Gross, long Discounts, long Total, long Vat)>(
                """
                SELECT COALESCE(SUM(SubtotalMinor), 0),
                       COALESCE(SUM(ItemDiscountTotalMinor + BillDiscountMinor), 0),
                       COALESCE(SUM(TotalMinor), 0),
                       COALESCE(SUM(TaxTotalMinor), 0)
                FROM Sales WHERE SaleDate = @Date AND Status <> 4;
                """,
                new { Date = businessDateLocal }).ConfigureAwait(false);

            voids = await conn.QuerySingleAsync<(int Cnt, long Total)>(
                "SELECT COUNT(*), COALESCE(SUM(TotalMinor), 0) FROM Sales WHERE SaleDate = @Date AND Status = 4;",
                new { Date = businessDateLocal }).ConfigureAwait(false);

            returns = await conn.ExecuteScalarAsync<long>(
                "SELECT COALESCE(SUM(TotalRefundMinor), 0) FROM Returns WHERE ReturnDate = @Date AND ReturnType = 1;",
                new { Date = businessDateLocal }).ConfigureAwait(false);
        }

        long expected = 0, actual = 0, variance = 0;
        if (cashSessionId.HasValue)
        {
            var s = await conn.QuerySingleOrDefaultAsync<dynamic>(
                """
                SELECT cs.Status,
                       cs.OpeningCashMinor,
                       cs.ExpectedCashMinor,
                       cs.ActualCashMinor,
                       cs.VarianceMinor,
                       COALESCE((SELECT SUM(cm.AmountMinor)
                                 FROM CashMovements cm
                                 INNER JOIN FinancialAccounts fa ON fa.AccountId = cm.AccountId
                                 WHERE cm.CashSessionId = cs.CashSessionId
                                   AND fa.AccountType = 1
                                   AND cm.MovementType <> 1), 0) AS LiveMovementsMinor
                FROM CashSessions cs
                WHERE cs.CashSessionId = @Id;
                """,
                new { Id = cashSessionId.Value }).ConfigureAwait(false);
            if (s is not null)
            {
                expected = (long)s.Status == 1
                    ? (long)s.OpeningCashMinor + (long)s.LiveMovementsMinor
                    : (long)s.ExpectedCashMinor;
                actual = (long?)s.ActualCashMinor ?? 0;
                variance = (long?)s.VarianceMinor ?? 0;
            }
        }

        return new ZReportSummary(
            $"X-{businessDateLocal.Replace("-", "")}",
            businessDateLocal,
            sales.Gross,
            sales.Discounts,
            returns,
            sales.Total - returns,
            sales.Vat,
            voids.Cnt,
            voids.Total,
            expected,
            actual,
            variance);
    }

    public async Task<ZReportSummary> CloseAndSaveZReportAsync(
        string businessDateLocal,
        string terminalId,
        long? cashSessionId,
        long userId,
        long actualCashMinor,
        long expectedCashMinor,
        CancellationToken cancellationToken = default)
    {
        var baseSummary = await BuildXReportAsync(businessDateLocal, cashSessionId, cancellationToken).ConfigureAwait(false);
        var now = DateTime.UtcNow;
        var zNo = $"Z-{terminalId}-{businessDateLocal.Replace("-", "")}-{now:HHmmss}";
        var variance = actualCashMinor - expectedCashMinor;

        var final = baseSummary with
        {
            ZReportNumber = zNo,
            ExpectedCashMinor = expectedCashMinor,
            ActualCashMinor = actualCashMinor,
            VarianceMinor = variance
        };
        var json = JsonSerializer.Serialize(final);

        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await conn.ExecuteAsync(
            """
            INSERT INTO ZReports (
                ZReportNumber, TerminalId, BusinessDate, CashSessionId, ClosedByUserId,
                GrossSalesMinor, DiscountsMinor, ReturnsMinor, NetSalesMinor, VatTotalMinor,
                VoidCount, VoidTotalMinor, ExpectedCashMinor, ActualCashMinor, VarianceMinor,
                ReportJson, CreatedAtUtc
            ) VALUES (
                @No, @Term, @Date, @SessionId, @Uid,
                @Gross, @Disc, @Ret, @Net, @Vat,
                @VoidCnt, @VoidTotal, @Exp, @Act, @Var,
                @Json, @Now
            );
            """,
            new
            {
                No = zNo, Term = terminalId, Date = businessDateLocal, SessionId = cashSessionId, Uid = userId,
                Gross = final.GrossSalesMinor, Disc = final.DiscountsMinor, Ret = final.ReturnsMinor, Net = final.NetSalesMinor,
                Vat = final.VatTotalMinor, VoidCnt = final.VoidCount, VoidTotal = final.VoidTotalMinor,
                Exp = expectedCashMinor, Act = actualCashMinor, Var = variance, Json = json, Now = now.ToString("O")
            }).ConfigureAwait(false);

        await _ej.AppendAsync("ZReport", terminalId, userId, zNo, json, cancellationToken).ConfigureAwait(false);
        return final;
    }

    public async Task<string> AllocateMonthlyTaxInvoiceSerialAsync(DateTime localDate, string businessCode, CancellationToken cancellationToken = default)
    {
        var monthKey = $"TAX-{localDate:yyMMM}".ToUpperInvariant();
        var now = DateTime.UtcNow.ToString("O");
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var tx = conn.BeginTransaction(deferred: false);
        try
        {
            var next = await conn.ExecuteScalarAsync<long?>(
                "SELECT NextNumber FROM DocumentSequences WHERE SequenceKey = @Key;",
                new { Key = monthKey },
                transaction: tx).ConfigureAwait(false) ?? 1L;

            await conn.ExecuteAsync(
                """
                INSERT INTO DocumentSequences (SequenceKey, Prefix, NextNumber, UpdatedAtUtc)
                VALUES (@Key, @Prefix, @NextAfter, @Now)
                ON CONFLICT(SequenceKey) DO UPDATE SET NextNumber = @NextAfter, UpdatedAtUtc = @Now;
                """,
                new { Key = monthKey, Prefix = businessCode, NextAfter = next + 1, Now = now },
                transaction: tx).ConfigureAwait(false);

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            return RetailPOS.Application.Services.TaxCalculator.FormatMonthlyTaxInvoiceSerial(localDate, businessCode, next);
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }
}

public sealed class MultiUnitAndBundleRepository
{
    private readonly ISqliteConnectionFactory _connectionFactory;

    public MultiUnitAndBundleRepository(ISqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<long> AddUnitConversionAsync(long productId, long unitId, string? barcode, long factorToBaseMilli, long sellingPriceMinor, bool isDefaultPurchase = false, CancellationToken cancellationToken = default)
    {
        if (factorToBaseMilli <= 0)
            throw new ValidationException("Conversion factor must be greater than zero.");

        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await conn.ExecuteScalarAsync<long>(
            """
            INSERT INTO ProductUnitConversions (ProductId, UnitId, Barcode, FactorToBaseMilli, SellingPriceMinor, IsDefaultPurchaseUnit, IsActive, CreatedAtUtc)
            VALUES (@Pid, @Uid, @Barcode, @Factor, @Price, @IsDef, 1, @Now);
            SELECT last_insert_rowid();
            """,
            new
            {
                Pid = productId,
                Uid = unitId,
                Barcode = string.IsNullOrWhiteSpace(barcode) ? null : barcode.Trim(),
                Factor = factorToBaseMilli,
                Price = sellingPriceMinor,
                IsDef = isDefaultPurchase ? 1 : 0,
                Now = DateTime.UtcNow.ToString("O")
            }).ConfigureAwait(false);
    }

    public async Task<long> ConvertToBaseQuantityMilliAsync(long conversionId, long unitCountMilli, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var factor = await conn.ExecuteScalarAsync<long?>(
            "SELECT FactorToBaseMilli FROM ProductUnitConversions WHERE ConversionId = @Id AND IsActive = 1;",
            new { Id = conversionId }).ConfigureAwait(false)
            ?? throw new EntityNotFoundException("ProductUnitConversion", conversionId);

        // unitCountMilli / 1000 * factor
        return (long)Math.Round((decimal)unitCountMilli * factor / 1000m, 0, MidpointRounding.AwayFromZero);
    }

    public async Task AddBundleComponentAsync(long bundleProductId, long componentProductId, long componentQtyMilli, CancellationToken cancellationToken = default)
    {
        if (componentQtyMilli <= 0)
            throw new ValidationException("Component quantity must be greater than zero.");
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await conn.ExecuteAsync(
            "INSERT INTO ProductBundles (BundleProductId, ComponentProductId, ComponentQuantityMilli) VALUES (@Bid, @Cid, @Qty);",
            new { Bid = bundleProductId, Cid = componentProductId, Qty = componentQtyMilli }).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<(long ComponentProductId, long ComponentQuantityMilli)>> GetBundleComponentsAsync(long bundleProductId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<(long, long)>(
            "SELECT ComponentProductId, ComponentQuantityMilli FROM ProductBundles WHERE BundleProductId = @Bid;",
            new { Bid = bundleProductId }).ConfigureAwait(false);
        return rows.ToList();
    }

    public async Task<IReadOnlyList<long>> SearchProductIdsFtsAsync(string query, int limit = 50, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query)) return Array.Empty<long>();
        // Escape FTS5 syntax characters safely and support prefix matching
        var safeToken = new string(query.Trim().Where(c => char.IsLetterOrDigit(c) || c == ' ').ToArray()).Trim();
        if (string.IsNullOrEmpty(safeToken)) return Array.Empty<long>();
        var matchExpr = string.Join(" ", safeToken.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(t => $"{t}*"));

        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var ids = await conn.QueryAsync<long>(
            "SELECT ProductId FROM ProductsFts WHERE ProductsFts MATCH @Expr LIMIT @Limit;",
            new { Expr = matchExpr, Limit = limit }).ConfigureAwait(false);
        return ids.ToList();
    }
}
