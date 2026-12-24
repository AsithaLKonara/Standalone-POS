using System.Globalization;
using Dapper;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.Exceptions;
using RetailPOS.Infrastructure.Database;

namespace RetailPOS.Infrastructure.Repositories;

public sealed class BarcodeRuleRepository
{
    private readonly ISqliteConnectionFactory _connectionFactory;

    public BarcodeRuleRepository(ISqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<IReadOnlyList<BarcodeRule>> GetAllAsync(bool activeOnly = true, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var filter = activeOnly ? "WHERE IsActive = 1" : string.Empty;
        var rows = await conn.QueryAsync<dynamic>($"SELECT * FROM BarcodeRules {filter} ORDER BY BarcodeRuleId;").ConfigureAwait(false);
        return rows.Select(r => new BarcodeRule
        {
            BarcodeRuleId = (long)r.BarcodeRuleId,
            Name = (string)r.Name,
            Prefix = (string)r.Prefix,
            TotalLength = (int)(long)r.TotalLength,
            ProductCodeStart = (int)(long)r.ProductCodeStart,
            ProductCodeLength = (int)(long)r.ProductCodeLength,
            ValueStart = (int)(long)r.ValueStart,
            ValueLength = (int)(long)r.ValueLength,
            ValueType = (BarcodeValueType)(long)r.ValueType,
            DecimalPlaces = (int)(long)r.DecimalPlaces,
            IsActive = (long)r.IsActive != 0,
            CreatedAtUtc = DateTime.Parse((string)r.CreatedAtUtc, null, DateTimeStyles.RoundtripKind)
        }).ToList();
    }

    public async Task<long> CreateAsync(BarcodeRule rule, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(rule.Name) || string.IsNullOrWhiteSpace(rule.Prefix))
            throw new ValidationException("Rule name and prefix are required.");
        if (rule.TotalLength <= 0 || rule.ProductCodeLength <= 0 || rule.ValueLength <= 0)
            throw new ValidationException("Barcode segment lengths must be positive.");

        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await conn.ExecuteScalarAsync<long>(
            """
            INSERT INTO BarcodeRules (
                Name, Prefix, TotalLength, ProductCodeStart, ProductCodeLength,
                ValueStart, ValueLength, ValueType, DecimalPlaces, IsActive, CreatedAtUtc
            ) VALUES (
                @Name, @Prefix, @TotalLength, @ProductCodeStart, @ProductCodeLength,
                @ValueStart, @ValueLength, @ValueType, @DecimalPlaces, @IsActive, @Now
            );
            SELECT last_insert_rowid();
            """,
            new
            {
                Name = rule.Name.Trim(),
                Prefix = rule.Prefix.Trim(),
                rule.TotalLength,
                rule.ProductCodeStart,
                rule.ProductCodeLength,
                rule.ValueStart,
                rule.ValueLength,
                ValueType = (int)rule.ValueType,
                rule.DecimalPlaces,
                IsActive = rule.IsActive ? 1 : 0,
                Now = DateTime.UtcNow.ToString("O")
            }).ConfigureAwait(false);
    }
}

public sealed class PromotionRepository
{
    private readonly ISqliteConnectionFactory _connectionFactory;

    public PromotionRepository(ISqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<IReadOnlyList<AdvancedPromotion>> GetAllAsync(bool activeOnly = false, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var filter = activeOnly ? "WHERE IsActive = 1" : string.Empty;
        var rows = (await conn.QueryAsync<dynamic>($"SELECT * FROM Promotions {filter} ORDER BY Priority DESC, PromotionId DESC;").ConfigureAwait(false)).ToList();

        var conds = (await conn.QueryAsync<dynamic>("SELECT * FROM PromotionConditions;").ConfigureAwait(false)).ToList();
        var rewards = (await conn.QueryAsync<dynamic>("SELECT * FROM PromotionRewards;").ConfigureAwait(false)).ToList();

        return rows.Select(r =>
        {
            var pid = (long)r.PromotionId;
            return new AdvancedPromotion
            {
                PromotionId = pid,
                Name = (string)r.Name,
                Description = (string?)r.Description,
                PromotionType = (DiscountType)(long)r.PromotionType,
                DiscountValue = decimal.TryParse((string)r.DiscountValue, NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? d : 0m,
                MinBillMinor = (long)r.MinBillMinor,
                StartsAtUtc = string.IsNullOrEmpty((string?)r.StartsAtUtc) ? null : DateTime.Parse((string)r.StartsAtUtc, null, DateTimeStyles.RoundtripKind),
                EndsAtUtc = string.IsNullOrEmpty((string?)r.EndsAtUtc) ? null : DateTime.Parse((string)r.EndsAtUtc, null, DateTimeStyles.RoundtripKind),
                StartTime = (string?)r.StartTime,
                EndTime = (string?)r.EndTime,
                Priority = (int)(long)r.Priority,
                Stackable = (long)r.Stackable != 0,
                MaxDiscountMinor = (long?)r.MaxDiscountMinor,
                CustomerGroupId = (long?)r.CustomerGroupId,
                UsageLimit = (int?)(long?)r.UsageLimit,
                UsedCount = (int)(long)r.UsedCount,
                IsActive = (long)r.IsActive != 0,
                CreatedByUserId = (long?)r.CreatedByUserId,
                ApprovedByUserId = (long?)r.ApprovedByUserId,
                CreatedAtUtc = DateTime.Parse((string)r.CreatedAtUtc, null, DateTimeStyles.RoundtripKind),
                Conditions = conds.Where(c => (long)c.PromotionId == pid).Select(c => new PromotionCondition
                {
                    ConditionId = (long)c.ConditionId,
                    PromotionId = pid,
                    ConditionType = (PromotionConditionType)(long)c.ConditionType,
                    ProductId = (long?)c.ProductId,
                    CategoryId = (long?)c.CategoryId,
                    MinimumQuantityMilli = (long)c.MinimumQuantityMilli,
                    MinimumAmountMinor = (long)c.MinimumAmountMinor,
                    CustomerGroupId = (long?)c.CustomerGroupId
                }).ToList(),
                Rewards = rewards.Where(rw => (long)rw.PromotionId == pid).Select(rw => new PromotionReward
                {
                    RewardId = (long)rw.RewardId,
                    PromotionId = pid,
                    RewardType = (PromotionRewardType)(long)rw.RewardType,
                    RewardProductId = (long?)rw.RewardProductId,
                    DiscountValue = decimal.TryParse((string)rw.DiscountValue, NumberStyles.Any, CultureInfo.InvariantCulture, out var rv) ? rv : 0m,
                    BuyQuantityMilli = (long)rw.BuyQuantityMilli,
                    GetQuantityMilli = (long)rw.GetQuantityMilli,
                    MaxRewardQuantityMilli = (long?)rw.MaxRewardQuantityMilli
                }).ToList()
            };
        }).ToList();
    }

    public async Task<long> CreateAsync(AdvancedPromotion promo, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(promo.Name))
            throw new ValidationException("Promotion name is required.");

        var now = DateTime.UtcNow.ToString("O");
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var tx = conn.BeginTransaction(deferred: false);
        try
        {
            var pid = await conn.ExecuteScalarAsync<long>(
                """
                INSERT INTO Promotions (
                    Name, Description, PromotionType, DiscountValue, MinBillMinor,
                    StartsAtUtc, EndsAtUtc, StartTime, EndTime, Priority, Stackable,
                    MaxDiscountMinor, CustomerGroupId, UsageLimit, UsedCount, IsActive,
                    CreatedByUserId, CreatedAtUtc, UpdatedAtUtc
                ) VALUES (
                    @Name, @Desc, @Type, @Val, @MinBill,
                    @Start, @End, @StartTime, @EndTime, @Priority, @Stackable,
                    @MaxDisc, @GroupId, @UsageLimit, 0, @IsActive,
                    @CreatedBy, @Now, @Now
                );
                SELECT last_insert_rowid();
                """,
                new
                {
                    Name = promo.Name.Trim(),
                    Desc = promo.Description,
                    Type = (int)promo.PromotionType,
                    Val = promo.DiscountValue.ToString(CultureInfo.InvariantCulture),
                    MinBill = promo.MinBillMinor,
                    Start = promo.StartsAtUtc?.ToUniversalTime().ToString("O"),
                    End = promo.EndsAtUtc?.ToUniversalTime().ToString("O"),
                    promo.StartTime,
                    promo.EndTime,
                    promo.Priority,
                    Stackable = promo.Stackable ? 1 : 0,
                    MaxDisc = promo.MaxDiscountMinor,
                    GroupId = promo.CustomerGroupId,
                    promo.UsageLimit,
                    IsActive = promo.IsActive ? 1 : 0,
                    CreatedBy = promo.CreatedByUserId,
                    Now = now
                },
                transaction: tx).ConfigureAwait(false);

            foreach (var c in promo.Conditions)
            {
                await conn.ExecuteAsync(
                    """
                    INSERT INTO PromotionConditions (PromotionId, ConditionType, ProductId, CategoryId, MinimumQuantityMilli, MinimumAmountMinor, CustomerGroupId)
                    VALUES (@Pid, @Type, @ProdId, @CatId, @MinQty, @MinAmt, @GroupId);
                    """,
                    new { Pid = pid, Type = (int)c.ConditionType, ProdId = c.ProductId, CatId = c.CategoryId, MinQty = c.MinimumQuantityMilli, MinAmt = c.MinimumAmountMinor, GroupId = c.CustomerGroupId },
                    transaction: tx).ConfigureAwait(false);
            }

            foreach (var rw in promo.Rewards)
            {
                await conn.ExecuteAsync(
                    """
                    INSERT INTO PromotionRewards (PromotionId, RewardType, RewardProductId, DiscountValue, BuyQuantityMilli, GetQuantityMilli, MaxRewardQuantityMilli)
                    VALUES (@Pid, @Type, @ProdId, @Val, @BuyQty, @GetQty, @MaxQty);
                    """,
                    new { Pid = pid, Type = (int)rw.RewardType, ProdId = rw.RewardProductId, Val = rw.DiscountValue.ToString(CultureInfo.InvariantCulture), BuyQty = rw.BuyQuantityMilli, GetQty = rw.GetQuantityMilli, MaxQty = rw.MaxRewardQuantityMilli },
                    transaction: tx).ConfigureAwait(false);
            }

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            promo.PromotionId = pid;
            return pid;
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    public async Task SetActiveAsync(long promotionId, bool isActive, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await conn.ExecuteAsync(
            "UPDATE Promotions SET IsActive = @Active, UpdatedAtUtc = @Now WHERE PromotionId = @Id;",
            new { Id = promotionId, Active = isActive ? 1 : 0, Now = DateTime.UtcNow.ToString("O") }).ConfigureAwait(false);
    }

    public async Task<long> CreateCouponAsync(long promotionId, string couponCode, int? usageLimit = null, string? expiryDate = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(couponCode))
            throw new ValidationException("Coupon code is required.");
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await conn.ExecuteScalarAsync<long>(
            """
            INSERT INTO PromotionCoupons (PromotionId, CouponCode, UsageLimit, UsedCount, ExpiryDate, IsActive, CreatedAtUtc)
            VALUES (@Pid, @Code, @Limit, 0, @Expiry, 1, @Now);
            SELECT last_insert_rowid();
            """,
            new { Pid = promotionId, Code = couponCode.Trim().ToUpperInvariant(), Limit = usageLimit, Expiry = expiryDate, Now = DateTime.UtcNow.ToString("O") }).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<PromotionCoupon>> GetCouponsAsync(long? promotionId = null, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<dynamic>(
            "SELECT * FROM PromotionCoupons WHERE (@Pid IS NULL OR PromotionId = @Pid) ORDER BY CouponId DESC;",
            new { Pid = promotionId }).ConfigureAwait(false);
        return rows.Select(r => new PromotionCoupon
        {
            CouponId = (long)r.CouponId,
            PromotionId = (long)r.PromotionId,
            CouponCode = (string)r.CouponCode,
            UsageLimit = (int?)(long?)r.UsageLimit,
            PerCustomerLimit = (int?)(long?)r.PerCustomerLimit,
            UsedCount = (int)(long)r.UsedCount,
            ExpiryDate = (string?)r.ExpiryDate,
            IsActive = (long)r.IsActive != 0,
            CreatedAtUtc = DateTime.Parse((string)r.CreatedAtUtc, null, DateTimeStyles.RoundtripKind)
        }).ToList();
    }

    public async Task RecordSaleApplicationsAsync(long saleId, IEnumerable<RetailPOS.Application.Services.AppliedPromotionLine> applied, CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow.ToString("O");
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var tx = conn.BeginTransaction(deferred: false);
        try
        {
            foreach (var a in applied)
            {
                await conn.ExecuteAsync(
                    """
                    INSERT INTO SalePromotionApplications (SaleId, PromotionId, PromotionName, CouponId, DiscountMinor, AppliedAtUtc)
                    VALUES (@SaleId, @Pid, @Name, @Cid, @Disc, @Now);
                    UPDATE Promotions SET UsedCount = UsedCount + 1 WHERE PromotionId = @Pid;
                    """,
                    new { SaleId = saleId, Pid = a.PromotionId, Name = a.PromotionName, Cid = a.CouponId, Disc = a.DiscountMinor, Now = now },
                    transaction: tx).ConfigureAwait(false);

                if (a.CouponId.HasValue)
                {
                    await conn.ExecuteAsync(
                        "UPDATE PromotionCoupons SET UsedCount = UsedCount + 1 WHERE CouponId = @Cid;",
                        new { Cid = a.CouponId.Value },
                        transaction: tx).ConfigureAwait(false);
                }
            }
            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }
}

public sealed class HardwareDeviceRepository
{
    private readonly ISqliteConnectionFactory _connectionFactory;

    public HardwareDeviceRepository(ISqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<IReadOnlyList<HardwareDevice>> GetDevicesAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<dynamic>("SELECT * FROM HardwareDevices ORDER BY DeviceType, DeviceName COLLATE NOCASE;").ConfigureAwait(false);
        return rows.Select(r => new HardwareDevice
        {
            DeviceId = (long)r.DeviceId,
            DeviceName = (string)r.DeviceName,
            DeviceType = (HardwareDeviceType)(long)r.DeviceType,
            ConnectionType = (string)r.ConnectionType,
            PortName = (string?)r.PortName,
            ConfigurationJson = (string?)r.ConfigurationJson,
            IsEnabled = (long)r.IsEnabled != 0,
            IsDefault = (long)r.IsDefault != 0,
            LastConnectedAtUtc = string.IsNullOrEmpty((string?)r.LastConnectedAtUtc) ? null : DateTime.Parse((string)r.LastConnectedAtUtc, null, DateTimeStyles.RoundtripKind),
            LastError = (string?)r.LastError,
            CreatedAtUtc = DateTime.Parse((string)r.CreatedAtUtc, null, DateTimeStyles.RoundtripKind)
        }).ToList();
    }

    public async Task<long> AddDeviceAsync(HardwareDevice device, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(device.DeviceName))
            throw new ValidationException("Device name is required.");

        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await conn.ExecuteScalarAsync<long>(
            """
            INSERT INTO HardwareDevices (DeviceName, DeviceType, ConnectionType, PortName, ConfigurationJson, IsEnabled, IsDefault, CreatedAtUtc)
            VALUES (@Name, @Type, @Conn, @Port, @Cfg, @Enabled, @Def, @Now);
            SELECT last_insert_rowid();
            """,
            new
            {
                Name = device.DeviceName.Trim(),
                Type = (int)device.DeviceType,
                Conn = device.ConnectionType,
                Port = device.PortName,
                Cfg = device.ConfigurationJson,
                Enabled = device.IsEnabled ? 1 : 0,
                Def = device.IsDefault ? 1 : 0,
                Now = DateTime.UtcNow.ToString("O")
            }).ConfigureAwait(false);
    }

    public async Task LogEventAsync(long? deviceId, string eventType, string status, string? errorMessage = null, CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow.ToString("O");
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await conn.ExecuteAsync(
            "INSERT INTO HardwareDeviceLogs (DeviceId, EventType, Status, ErrorMessage, OccurredAtUtc) VALUES (@Did, @Type, @Status, @Err, @Now);",
            new { Did = deviceId, Type = eventType, Status = status, Err = errorMessage, Now = now }).ConfigureAwait(false);

        if (deviceId.HasValue)
        {
            if (string.Equals(status, "OK", StringComparison.OrdinalIgnoreCase))
                await conn.ExecuteAsync("UPDATE HardwareDevices SET LastConnectedAtUtc = @Now, LastError = NULL WHERE DeviceId = @Id;", new { Now = now, Id = deviceId.Value }).ConfigureAwait(false);
            else
                await conn.ExecuteAsync("UPDATE HardwareDevices SET LastError = @Err WHERE DeviceId = @Id;", new { Err = errorMessage, Id = deviceId.Value }).ConfigureAwait(false);
        }
    }

    public async Task<IReadOnlyList<HardwareDeviceLog>> GetRecentLogsAsync(int limit = 100, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<dynamic>(
            """
            SELECT l.*, d.DeviceName
            FROM HardwareDeviceLogs l
            LEFT JOIN HardwareDevices d ON d.DeviceId = l.DeviceId
            ORDER BY l.DeviceLogId DESC
            LIMIT @Limit;
            """,
            new { Limit = limit }).ConfigureAwait(false);
        return rows.Select(r => new HardwareDeviceLog
        {
            DeviceLogId = (long)r.DeviceLogId,
            DeviceId = (long?)r.DeviceId,
            DeviceName = (string?)r.DeviceName,
            EventType = (string)r.EventType,
            Status = (string)r.Status,
            ErrorMessage = (string?)r.ErrorMessage,
            OccurredAtUtc = DateTime.Parse((string)r.OccurredAtUtc, null, DateTimeStyles.RoundtripKind)
        }).ToList();
    }
}

public sealed class LossPreventionRepository
{
    private readonly ISqliteConnectionFactory _connectionFactory;

    public LossPreventionRepository(ISqliteConnectionFactory connectionFactory) => _connectionFactory = connectionFactory;

    public async Task<long> RecordEventAsync(SecurityEvent evt, CancellationToken cancellationToken = default)
    {
        var now = (evt.OccurredAtUtc == default ? DateTime.UtcNow : evt.OccurredAtUtc).ToUniversalTime().ToString("O");
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await conn.ExecuteScalarAsync<long>(
            """
            INSERT INTO SecurityEvents (
                EventType, UserId, TerminalId, RelatedEntityType, RelatedEntityId,
                AmountMinor, QuantityMilli, Reason, Severity, ReviewStatus, OccurredAtUtc
            ) VALUES (
                @EventType, @UserId, @TerminalId, @RelType, @RelId,
                @Amount, @Qty, @Reason, @Severity, 1, @Now
            );
            SELECT last_insert_rowid();
            """,
            new
            {
                evt.EventType,
                evt.UserId,
                evt.TerminalId,
                RelType = evt.RelatedEntityType,
                RelId = evt.RelatedEntityId,
                Amount = evt.AmountMinor,
                Qty = evt.QuantityMilli,
                evt.Reason,
                Severity = (int)evt.Severity,
                Now = now
            }).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<SecurityEvent>> GetEventsAsync(
        SecurityReviewStatus? statusFilter = null,
        SecurityEventSeverity? severityFilter = null,
        int limit = 200,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<dynamic>(
            """
            SELECT e.*, u.DisplayName AS UserName
            FROM SecurityEvents e
            LEFT JOIN Users u ON u.UserId = e.UserId
            WHERE (@Status IS NULL OR e.ReviewStatus = @Status)
              AND (@Severity IS NULL OR e.Severity = @Severity)
            ORDER BY e.SecurityEventId DESC
            LIMIT @Limit;
            """,
            new
            {
                Status = statusFilter.HasValue ? (int?)statusFilter.Value : null,
                Severity = severityFilter.HasValue ? (int?)severityFilter.Value : null,
                Limit = limit
            }).ConfigureAwait(false);

        return rows.Select(r => new SecurityEvent
        {
            SecurityEventId = (long)r.SecurityEventId,
            EventType = (string)r.EventType,
            UserId = (long?)r.UserId,
            UserName = (string?)r.UserName,
            TerminalId = (string)r.TerminalId,
            RelatedEntityType = (string?)r.RelatedEntityType,
            RelatedEntityId = (string?)r.RelatedEntityId,
            AmountMinor = (long?)r.AmountMinor,
            QuantityMilli = (long?)r.QuantityMilli,
            Reason = (string?)r.Reason,
            Severity = (SecurityEventSeverity)(long)r.Severity,
            ReviewStatus = (SecurityReviewStatus)(long)r.ReviewStatus,
            OccurredAtUtc = DateTime.Parse((string)r.OccurredAtUtc, null, DateTimeStyles.RoundtripKind)
        }).ToList();
    }

    public async Task ReviewEventAsync(long securityEventId, SecurityReviewStatus newStatus, long reviewerUserId, string? notes, CancellationToken cancellationToken = default)
    {
        if (newStatus == SecurityReviewStatus.New)
            throw new ValidationException("Review status must be UnderReview, Resolved, Escalated, or Dismissed.");

        var now = DateTime.UtcNow.ToString("O");
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var tx = conn.BeginTransaction(deferred: false);
        try
        {
            await conn.ExecuteAsync(
                "UPDATE SecurityEvents SET ReviewStatus = @Status WHERE SecurityEventId = @Id;",
                new { Status = (int)newStatus, Id = securityEventId },
                transaction: tx).ConfigureAwait(false);

            await conn.ExecuteAsync(
                """
                INSERT INTO SecurityReviews (SecurityEventId, ReviewStatus, ReviewedByUserId, ReviewNotes, ReviewedAtUtc)
                VALUES (@Eid, @Status, @Uid, @Notes, @Now);
                """,
                new { Eid = securityEventId, Status = (int)newStatus, Uid = reviewerUserId, Notes = notes, Now = now },
                transaction: tx).ConfigureAwait(false);

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    public async Task<IReadOnlyList<SecurityReview>> GetReviewsAsync(long securityEventId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<dynamic>(
            """
            SELECT r.*, u.DisplayName AS ReviewerName
            FROM SecurityReviews r
            INNER JOIN Users u ON u.UserId = r.ReviewedByUserId
            WHERE r.SecurityEventId = @Eid
            ORDER BY r.SecurityReviewId DESC;
            """,
            new { Eid = securityEventId }).ConfigureAwait(false);
        return rows.Select(r => new SecurityReview
        {
            SecurityReviewId = (long)r.SecurityReviewId,
            SecurityEventId = (long)r.SecurityEventId,
            ReviewStatus = (SecurityReviewStatus)(long)r.ReviewStatus,
            ReviewedByUserId = (long)r.ReviewedByUserId,
            ReviewerName = (string?)r.ReviewerName,
            ReviewNotes = (string?)r.ReviewNotes,
            ReviewedAtUtc = DateTime.Parse((string)r.ReviewedAtUtc, null, DateTimeStyles.RoundtripKind)
        }).ToList();
    }
}
