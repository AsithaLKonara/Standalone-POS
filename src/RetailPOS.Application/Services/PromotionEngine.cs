using System.Globalization;
using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.ValueObjects;

namespace RetailPOS.Application.Services;

public sealed record PromoCartLineInput(
    long ProductId,
    long? CategoryId,
    string ProductName,
    long UnitPriceMinor,
    long QuantityMilli)
{
    public long GrossTotalMinor => Quantity.MultiplyPriceByQuantity(UnitPriceMinor, QuantityMilli);
}

public sealed record AppliedPromotionLine(
    long PromotionId,
    string PromotionName,
    long? ProductId,
    long? CouponId,
    long DiscountMinor,
    string Reason);

public sealed record PromotionEvaluationResult(
    long SubtotalMinor,
    long TotalDiscountMinor,
    long FinalTotalMinor,
    IReadOnlyList<AppliedPromotionLine> AppliedPromotions);

/// <summary>
/// Deterministic, integer-safe Promotions & Pricing Engine (V3 Plan Module B).
/// Supports percentage/fixed discounts, Buy X Get Y, quantity tiers, category promos,
/// time-window promos, customer-group offers, coupons, priority & stacking rules,
/// and simulation without mutating any database state.
/// </summary>
public static class PromotionEngine
{
    public static PromotionEvaluationResult Evaluate(
        IReadOnlyList<PromoCartLineInput> cartLines,
        IReadOnlyList<AdvancedPromotion> promotions,
        DateTime localNow,
        long? customerGroupId = null,
        string? enteredCouponCode = null,
        IReadOnlyList<PromotionCoupon>? coupons = null)
    {
        var subtotal = cartLines.Sum(l => l.GrossTotalMinor);
        if (subtotal <= 0 || promotions.Count == 0)
            return new PromotionEvaluationResult(subtotal, 0, Math.Max(0L, subtotal), Array.Empty<AppliedPromotionLine>());

        var utcNow = localNow.ToUniversalTime();
        var todayLocal = localNow.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var currentTime = localNow.TimeOfDay;

        var applied = new List<AppliedPromotionLine>();
        var remainingTotal = subtotal;
        var usedExclusive = false;

        // Resolve coupon if supplied
        PromotionCoupon? matchedCoupon = null;
        if (!string.IsNullOrWhiteSpace(enteredCouponCode) && coupons is not null)
        {
            var code = enteredCouponCode.Trim();
            matchedCoupon = coupons.FirstOrDefault(c =>
                c.IsActive
                && string.Equals(c.CouponCode, code, StringComparison.OrdinalIgnoreCase)
                && (string.IsNullOrEmpty(c.ExpiryDate) || string.CompareOrdinal(c.ExpiryDate, todayLocal) >= 0)
                && (!c.UsageLimit.HasValue || c.UsedCount < c.UsageLimit.Value));
        }

        var ordered = promotions
            .Where(p => p.IsActive)
            .OrderByDescending(p => p.Priority)
            .ThenBy(p => p.PromotionId)
            .ToList();

        foreach (var promo in ordered)
        {
            if (remainingTotal <= 0) break;
            if (usedExclusive && !promo.Stackable) continue;

            // Check date window
            if (promo.StartsAtUtc.HasValue && utcNow < promo.StartsAtUtc.Value) continue;
            if (promo.EndsAtUtc.HasValue && utcNow > promo.EndsAtUtc.Value) continue;

            // Check time-of-day window (happy hour / evening special)
            if (!IsWithinTimeWindow(currentTime, promo.StartTime, promo.EndTime)) continue;

            // Check usage limit
            if (promo.UsageLimit.HasValue && promo.UsedCount >= promo.UsageLimit.Value) continue;

            // Check customer group eligibility
            if (promo.CustomerGroupId.HasValue && promo.CustomerGroupId != customerGroupId) continue;

            // If promotion has coupons defined, require the matching active coupon
            var promoCoupons = coupons?.Where(c => c.PromotionId == promo.PromotionId).ToList();
            long? appliedCouponId = null;
            if (promoCoupons is { Count: > 0 })
            {
                if (matchedCoupon is null || matchedCoupon.PromotionId != promo.PromotionId) continue;
                appliedCouponId = matchedCoupon.CouponId;
            }

            // Determine matching cart lines & conditions
            var eligibleLines = FilterEligibleLines(cartLines, promo, customerGroupId, subtotal);
            if (eligibleLines is null) continue;

            var discount = CalculatePromotionDiscount(promo, eligibleLines, remainingTotal);
            if (discount <= 0) continue;

            if (promo.MaxDiscountMinor.HasValue && promo.MaxDiscountMinor.Value > 0)
                discount = Math.Min(discount, promo.MaxDiscountMinor.Value);

            // Safety rule: never produce negative total
            discount = Math.Clamp(discount, 0L, remainingTotal);
            if (discount <= 0) continue;

            applied.Add(new AppliedPromotionLine(
                promo.PromotionId,
                promo.Name,
                eligibleLines.Count == 1 ? eligibleLines[0].ProductId : null,
                appliedCouponId,
                discount,
                BuildReason(promo)));

            remainingTotal -= discount;
            if (!promo.Stackable)
                usedExclusive = true;
        }

        var totalDiscount = subtotal - remainingTotal;
        return new PromotionEvaluationResult(subtotal, totalDiscount, Math.Max(0L, remainingTotal), applied);
    }

    private static bool IsWithinTimeWindow(TimeSpan current, string? startStr, string? endStr)
    {
        if (string.IsNullOrWhiteSpace(startStr) || string.IsNullOrWhiteSpace(endStr))
            return true;
        if (!TimeSpan.TryParse(startStr, CultureInfo.InvariantCulture, out var start)) return true;
        if (!TimeSpan.TryParse(endStr, CultureInfo.InvariantCulture, out var end)) return true;

        return start <= end
            ? current >= start && current <= end
            : current >= start || current <= end; // Overnight window
    }

    private static List<PromoCartLineInput>? FilterEligibleLines(
        IReadOnlyList<PromoCartLineInput> cartLines,
        AdvancedPromotion promo,
        long? customerGroupId,
        long billSubtotalMinor)
    {
        if (billSubtotalMinor < promo.MinBillMinor)
            return null;

        if (promo.Conditions.Count == 0)
            return cartLines.ToList();

        var productIds = promo.Conditions
            .Where(c => c.ConditionType == PromotionConditionType.Product && c.ProductId.HasValue)
            .Select(c => c.ProductId!.Value)
            .ToHashSet();

        var categoryIds = promo.Conditions
            .Where(c => c.ConditionType == PromotionConditionType.Category && c.CategoryId.HasValue)
            .Select(c => c.CategoryId!.Value)
            .ToHashSet();

        var filtered = cartLines.Where(line =>
        {
            if (productIds.Count == 0 && categoryIds.Count == 0) return true;
            if (productIds.Contains(line.ProductId)) return true;
            if (line.CategoryId.HasValue && categoryIds.Contains(line.CategoryId.Value)) return true;
            return false;
        }).ToList();

        if (filtered.Count == 0)
            return null;

        foreach (var cond in promo.Conditions)
        {
            if (cond.ConditionType == PromotionConditionType.CustomerGroup && cond.CustomerGroupId.HasValue && cond.CustomerGroupId != customerGroupId)
                return null;
            if (cond.ConditionType == PromotionConditionType.MinQuantity && filtered.Sum(l => l.QuantityMilli) < cond.MinimumQuantityMilli)
                return null;
            if (cond.ConditionType == PromotionConditionType.MinAmount && filtered.Sum(l => l.GrossTotalMinor) < cond.MinimumAmountMinor)
                return null;
        }

        return filtered;
    }

    private static long CalculatePromotionDiscount(AdvancedPromotion promo, IReadOnlyList<PromoCartLineInput> eligibleLines, long remainingBillMinor)
    {
        var eligibleSubtotal = eligibleLines.Sum(l => l.GrossTotalMinor);
        var cap = Math.Min(eligibleSubtotal, remainingBillMinor);

        // Simple legacy promotion (no explicit PromotionRewards rows)
        if (promo.Rewards.Count == 0)
        {
            return promo.PromotionType == DiscountType.Percentage
                ? Money.CalculatePercentageMinor(cap, promo.DiscountValue)
                : Math.Clamp(Money.ToMinorUnits(promo.DiscountValue), 0L, cap);
        }

        long totalReward = 0;
        foreach (var reward in promo.Rewards)
        {
            switch (reward.RewardType)
            {
                case PromotionRewardType.PercentageOff:
                    totalReward += Money.CalculatePercentageMinor(cap, reward.DiscountValue);
                    break;

                case PromotionRewardType.FixedOff:
                    totalReward += Math.Clamp(Money.ToMinorUnits(reward.DiscountValue), 0L, cap);
                    break;

                case PromotionRewardType.BuyXGetY:
                    if (reward.BuyQuantityMilli > 0 && reward.GetQuantityMilli > 0)
                    {
                        var groupSize = reward.BuyQuantityMilli + reward.GetQuantityMilli;
                        var totalQty = eligibleLines.Sum(l => l.QuantityMilli);
                        var sets = totalQty / groupSize;
                        if (sets > 0)
                        {
                            var freeQty = sets * reward.GetQuantityMilli;
                            if (reward.MaxRewardQuantityMilli.HasValue)
                                freeQty = Math.Min(freeQty, reward.MaxRewardQuantityMilli.Value);
                            var lowestUnitPrice = eligibleLines.Min(l => l.UnitPriceMinor);
                            totalReward += Quantity.MultiplyPriceByQuantity(lowestUnitPrice, freeQty);
                        }
                    }
                    break;

                case PromotionRewardType.BundleFixedPrice:
                    var bundlePriceMinor = Money.ToMinorUnits(reward.DiscountValue);
                    if (bundlePriceMinor >= 0 && eligibleSubtotal > bundlePriceMinor)
                        totalReward += eligibleSubtotal - bundlePriceMinor;
                    break;

                case PromotionRewardType.SpecialUnitPrice:
                    var specialMinor = Money.ToMinorUnits(reward.DiscountValue);
                    foreach (var line in eligibleLines)
                    {
                        if (line.UnitPriceMinor > specialMinor)
                        {
                            var diffPerUnit = line.UnitPriceMinor - specialMinor;
                            totalReward += Quantity.MultiplyPriceByQuantity(diffPerUnit, line.QuantityMilli);
                        }
                    }
                    break;
            }
        }

        return Math.Clamp(totalReward, 0L, cap);
    }

    private static string BuildReason(AdvancedPromotion promo)
    {
        if (promo.Rewards.Count > 0)
        {
            var r = promo.Rewards[0];
            return r.RewardType switch
            {
                PromotionRewardType.BuyXGetY => $"{promo.Name} (Buy {Quantity.Format(r.BuyQuantityMilli)} Get {Quantity.Format(r.GetQuantityMilli)})",
                PromotionRewardType.BundleFixedPrice => $"{promo.Name} (Bundle price {Money.Format(Money.ToMinorUnits(r.DiscountValue))})",
                PromotionRewardType.SpecialUnitPrice => $"{promo.Name} (Special unit price {Money.Format(Money.ToMinorUnits(r.DiscountValue))})",
                PromotionRewardType.PercentageOff => $"{promo.Name} ({r.DiscountValue:0.##}% off)",
                PromotionRewardType.FixedOff => $"{promo.Name} ({Money.Format(Money.ToMinorUnits(r.DiscountValue))} off)",
                _ => promo.Name
            };
        }

        return promo.PromotionType == DiscountType.Percentage
            ? $"{promo.Name} ({promo.DiscountValue:0.##}% off)"
            : $"{promo.Name} ({Money.Format(Money.ToMinorUnits(promo.DiscountValue))} off)";
    }
}
