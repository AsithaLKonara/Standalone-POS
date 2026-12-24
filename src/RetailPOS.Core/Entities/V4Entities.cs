using RetailPOS.Core.Enums;

namespace RetailPOS.Core.Entities;

public sealed class TerminalInfo
{
    public long TerminalId { get; set; }
    public string TerminalCode { get; set; } = "TERM-01";
    public string TerminalName { get; set; } = "Main Checkout Counter";
    public string DeploymentMode { get; set; } = "Standalone";
    public bool IsActive { get; set; } = true;
    public DateTime? LastSeenAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class BarcodeRule
{
    public long BarcodeRuleId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Prefix { get; set; } = string.Empty;
    public int TotalLength { get; set; } = 13;
    public int ProductCodeStart { get; set; } = 2;
    public int ProductCodeLength { get; set; } = 5;
    public int ValueStart { get; set; } = 7;
    public int ValueLength { get; set; } = 5;
    public BarcodeValueType ValueType { get; set; } = BarcodeValueType.Weight;
    public int DecimalPlaces { get; set; } = 3;
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class AdvancedPromotion
{
    public long PromotionId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public DiscountType PromotionType { get; set; } = DiscountType.Percentage;
    public decimal DiscountValue { get; set; }
    public long MinBillMinor { get; set; }
    public DateTime? StartsAtUtc { get; set; }
    public DateTime? EndsAtUtc { get; set; }
    public string? StartTime { get; set; } // HH:mm
    public string? EndTime { get; set; }   // HH:mm
    public int Priority { get; set; } = 10;
    public bool Stackable { get; set; }
    public long? MaxDiscountMinor { get; set; }
    public long? CustomerGroupId { get; set; }
    public int? UsageLimit { get; set; }
    public int UsedCount { get; set; }
    public bool IsActive { get; set; } = true;
    public long? CreatedByUserId { get; set; }
    public long? ApprovedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }

    public List<PromotionCondition> Conditions { get; set; } = new();
    public List<PromotionReward> Rewards { get; set; } = new();
}

public sealed class PromotionCondition
{
    public long ConditionId { get; set; }
    public long PromotionId { get; set; }
    public PromotionConditionType ConditionType { get; set; }
    public long? ProductId { get; set; }
    public long? CategoryId { get; set; }
    public long MinimumQuantityMilli { get; set; }
    public long MinimumAmountMinor { get; set; }
    public long? CustomerGroupId { get; set; }
}

public sealed class PromotionReward
{
    public long RewardId { get; set; }
    public long PromotionId { get; set; }
    public PromotionRewardType RewardType { get; set; }
    public long? RewardProductId { get; set; }
    public decimal DiscountValue { get; set; }
    public long BuyQuantityMilli { get; set; }
    public long GetQuantityMilli { get; set; }
    public long? MaxRewardQuantityMilli { get; set; }
}

public sealed class PromotionCoupon
{
    public long CouponId { get; set; }
    public long PromotionId { get; set; }
    public string CouponCode { get; set; } = string.Empty;
    public int? UsageLimit { get; set; }
    public int? PerCustomerLimit { get; set; }
    public int UsedCount { get; set; }
    public string? ExpiryDate { get; set; } // YYYY-MM-DD
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class HardwareDevice
{
    public long DeviceId { get; set; }
    public string DeviceName { get; set; } = string.Empty;
    public HardwareDeviceType DeviceType { get; set; }
    public string ConnectionType { get; set; } = "USB";
    public string? PortName { get; set; }
    public string? ConfigurationJson { get; set; }
    public bool IsEnabled { get; set; } = true;
    public bool IsDefault { get; set; }
    public DateTime? LastConnectedAtUtc { get; set; }
    public string? LastError { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class HardwareDeviceLog
{
    public long DeviceLogId { get; set; }
    public long? DeviceId { get; set; }
    public string? DeviceName { get; set; }
    public string EventType { get; set; } = string.Empty;
    public string Status { get; set; } = "OK";
    public string? ErrorMessage { get; set; }
    public DateTime OccurredAtUtc { get; set; }
}

public sealed class SecurityEvent
{
    public long SecurityEventId { get; set; }
    public string EventType { get; set; } = string.Empty;
    public long? UserId { get; set; }
    public string? UserName { get; set; }
    public string TerminalId { get; set; } = "TERM-01";
    public string? RelatedEntityType { get; set; }
    public string? RelatedEntityId { get; set; }
    public long? AmountMinor { get; set; }
    public long? QuantityMilli { get; set; }
    public string? Reason { get; set; }
    public SecurityEventSeverity Severity { get; set; } = SecurityEventSeverity.Low;
    public SecurityReviewStatus ReviewStatus { get; set; } = SecurityReviewStatus.New;
    public DateTime OccurredAtUtc { get; set; }
}

public sealed class SecurityReview
{
    public long SecurityReviewId { get; set; }
    public long SecurityEventId { get; set; }
    public SecurityReviewStatus ReviewStatus { get; set; }
    public long ReviewedByUserId { get; set; }
    public string? ReviewerName { get; set; }
    public string? ReviewNotes { get; set; }
    public DateTime ReviewedAtUtc { get; set; }
}

/// <summary>
/// Edition capability matrix (V3 Plan §6: Essential / Professional / Enterprise).
/// </summary>
public static class EditionFeatures
{
    public static CommercialEdition ParseEdition(string? editionName) =>
        editionName?.Trim().ToLowerInvariant() switch
        {
            "enterprise" => CommercialEdition.Enterprise,
            "professional" or "pro" => CommercialEdition.Professional,
            _ => CommercialEdition.Essential
        };

    public static bool SupportsAdvancedPromotions(CommercialEdition e) => e >= CommercialEdition.Professional;
    public static bool SupportsBarcodeRules(CommercialEdition e) => e >= CommercialEdition.Professional;
    public static bool SupportsLossPrevention(CommercialEdition e) => e >= CommercialEdition.Professional;
    public static bool SupportsHardwarePack(CommercialEdition e) => e >= CommercialEdition.Professional;
    public static bool SupportsLanMultiTerminal(CommercialEdition e) => e >= CommercialEdition.Professional;
    public static bool SupportsCustomTemplates(CommercialEdition e) => e >= CommercialEdition.Enterprise;
}
