using System.Globalization;
using Dapper;
using RetailPOS.Core.Enums;
using RetailPOS.Core.Exceptions;
using RetailPOS.Core.ValueObjects;
using RetailPOS.Infrastructure.Database;

namespace RetailPOS.Infrastructure.Repositories;

public sealed record LoyaltyBalance(long CustomerId, long PointsBalance, long LifetimePointsEarned);
public sealed record PromotionRecord(long PromotionId, string Name, DiscountType DiscountType, decimal DiscountValue, long MinBillMinor, DateTime? StartsAtUtc, DateTime? EndsAtUtc, bool IsActive);
public sealed record PriceHistoryEntry(long PriceHistoryId, long ProductId, long OldCostMinor, long NewCostMinor, long OldSellingMinor, long NewSellingMinor, string? Reason, DateTime ChangedAtUtc);

public sealed class AdvancedRetailRepository
{
    private readonly ISqliteConnectionFactory _connectionFactory;

    public AdvancedRetailRepository(ISqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<LoyaltyBalance> GetLoyaltyBalanceAsync(long customerId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var row = await conn.QuerySingleOrDefaultAsync<dynamic>(
            "SELECT CustomerId, PointsBalance, LifetimePointsEarned FROM LoyaltyAccounts WHERE CustomerId = @Cid;",
            new { Cid = customerId }).ConfigureAwait(false);
        return row is null
            ? new LoyaltyBalance(customerId, 0, 0)
            : new LoyaltyBalance((long)row.CustomerId, (long)row.PointsBalance, (long)row.LifetimePointsEarned);
    }

    public async Task<long> AddLoyaltyPointsAsync(long customerId, long pointsDelta, string? referenceType, string? referenceId, string? notes, CancellationToken cancellationToken = default)
    {
        if (pointsDelta == 0)
            throw new ValidationException("Points change cannot be zero.");

        var now = DateTime.UtcNow.ToString("O");
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var tx = conn.BeginTransaction(deferred: false);
        try
        {
            var row = await conn.QuerySingleOrDefaultAsync<dynamic>(
                "SELECT PointsBalance, LifetimePointsEarned FROM LoyaltyAccounts WHERE CustomerId = @Cid;",
                new { Cid = customerId },
                transaction: tx).ConfigureAwait(false);

            long current = row is null ? 0L : (long)row.PointsBalance;
            long lifetime = row is null ? 0L : (long)row.LifetimePointsEarned;

            var newBalance = current + pointsDelta;
            if (newBalance < 0)
                throw new DomainException($"Insufficient loyalty points. Available: {current}.");

            var newLifetime = pointsDelta > 0 ? lifetime + pointsDelta : lifetime;

            await conn.ExecuteAsync(
                """
                INSERT INTO LoyaltyAccounts (CustomerId, PointsBalance, LifetimePointsEarned, UpdatedAtUtc)
                VALUES (@Cid, @Bal, @Life, @Now)
                ON CONFLICT(CustomerId) DO UPDATE SET PointsBalance = @Bal, LifetimePointsEarned = @Life, UpdatedAtUtc = @Now;
                """,
                new { Cid = customerId, Bal = newBalance, Life = newLifetime, Now = now },
                transaction: tx).ConfigureAwait(false);

            await conn.ExecuteAsync(
                """
                INSERT INTO LoyaltyTransactions (CustomerId, PointsChange, BalanceAfter, ReferenceType, ReferenceId, Notes, CreatedAtUtc)
                VALUES (@Cid, @Delta, @Bal, @RefType, @RefId, @Notes, @Now);
                """,
                new { Cid = customerId, Delta = pointsDelta, Bal = newBalance, RefType = referenceType, RefId = referenceId, Notes = notes, Now = now },
                transaction: tx).ConfigureAwait(false);

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            return newBalance;
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    public async Task<long> CreatePromotionAsync(string name, DiscountType discountType, decimal discountValue, long minBillMinor, DateTime? startsAtUtc, DateTime? endsAtUtc, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ValidationException("Promotion name is required.");
        if (discountType is not (DiscountType.Percentage or DiscountType.FixedAmount) || discountValue <= 0m)
            throw new ValidationException("Valid positive discount type and value are required.");

        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await conn.ExecuteScalarAsync<long>(
            """
            INSERT INTO Promotions (Name, PromotionType, DiscountValue, MinBillMinor, StartsAtUtc, EndsAtUtc, IsActive, CreatedAtUtc)
            VALUES (@Name, @Type, @Val, @MinBill, @Start, @End, 1, @Now);
            SELECT last_insert_rowid();
            """,
            new
            {
                Name = name.Trim(),
                Type = (int)discountType,
                Val = discountValue.ToString(CultureInfo.InvariantCulture),
                MinBill = minBillMinor,
                Start = startsAtUtc?.ToUniversalTime().ToString("O"),
                End = endsAtUtc?.ToUniversalTime().ToString("O"),
                Now = DateTime.UtcNow.ToString("O")
            }).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<PromotionRecord>> GetPromotionsAsync(bool activeOnly = true, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var filter = activeOnly ? "WHERE IsActive = 1" : string.Empty;
        var rows = await conn.QueryAsync<dynamic>($"SELECT * FROM Promotions {filter} ORDER BY PromotionId DESC;").ConfigureAwait(false);
        return rows.Select(r => new PromotionRecord(
            (long)r.PromotionId,
            (string)r.Name,
            (DiscountType)(long)r.PromotionType,
            decimal.TryParse((string)r.DiscountValue, NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? d : 0m,
            (long)r.MinBillMinor,
            string.IsNullOrEmpty((string?)r.StartsAtUtc) ? null : DateTime.Parse((string)r.StartsAtUtc, null, DateTimeStyles.RoundtripKind),
            string.IsNullOrEmpty((string?)r.EndsAtUtc) ? null : DateTime.Parse((string)r.EndsAtUtc, null, DateTimeStyles.RoundtripKind),
            (long)r.IsActive != 0)).ToList();
    }

    public static (PromotionRecord? Promotion, long DiscountMinor) EvaluateBestBillPromotion(
        IEnumerable<PromotionRecord> promotions,
        long billSubtotalMinor,
        DateTime utcNow)
    {
        PromotionRecord? best = null;
        long bestDiscount = 0;
        foreach (var p in promotions)
        {
            if (!p.IsActive) continue;
            if (p.StartsAtUtc.HasValue && utcNow < p.StartsAtUtc.Value) continue;
            if (p.EndsAtUtc.HasValue && utcNow > p.EndsAtUtc.Value) continue;
            if (billSubtotalMinor < p.MinBillMinor) continue;

            var discount = p.DiscountType == DiscountType.Percentage
                ? Money.CalculatePercentageMinor(billSubtotalMinor, p.DiscountValue)
                : Math.Clamp(Money.ToMinorUnits(p.DiscountValue), 0L, billSubtotalMinor);

            if (discount > bestDiscount)
            {
                bestDiscount = discount;
                best = p;
            }
        }
        return (best, bestDiscount);
    }

    public async Task RecordPriceHistoryAsync(long productId, long oldCostMinor, long newCostMinor, long oldSellingMinor, long newSellingMinor, long? userId, string? reason, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await conn.ExecuteAsync(
            """
            INSERT INTO ProductPriceHistory (ProductId, OldCostMinor, NewCostMinor, OldSellingMinor, NewSellingMinor, ChangedByUserId, Reason, ChangedAtUtc)
            VALUES (@Pid, @OldCost, @NewCost, @OldSell, @NewSell, @Uid, @Reason, @Now);
            """,
            new
            {
                Pid = productId,
                OldCost = oldCostMinor,
                NewCost = newCostMinor,
                OldSell = oldSellingMinor,
                NewSell = newSellingMinor,
                Uid = userId,
                Reason = reason,
                Now = DateTime.UtcNow.ToString("O")
            }).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<PriceHistoryEntry>> GetPriceHistoryAsync(long productId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<dynamic>(
            "SELECT * FROM ProductPriceHistory WHERE ProductId = @Pid ORDER BY PriceHistoryId DESC;",
            new { Pid = productId }).ConfigureAwait(false);
        return rows.Select(r => new PriceHistoryEntry(
            (long)r.PriceHistoryId,
            (long)r.ProductId,
            (long)r.OldCostMinor,
            (long)r.NewCostMinor,
            (long)r.OldSellingMinor,
            (long)r.NewSellingMinor,
            (string?)r.Reason,
            DateTime.Parse((string)r.ChangedAtUtc, null, DateTimeStyles.RoundtripKind))).ToList();
    }
}
