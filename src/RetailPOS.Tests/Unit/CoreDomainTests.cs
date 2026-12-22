using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.ValueObjects;

namespace RetailPOS.Tests.Unit;

public sealed class CoreDomainTests
{
    [Theory]
    [InlineData(250.00, 25000L)]
    [InlineData(125.50, 12550L)]
    [InlineData(0.00, 0L)]
    [InlineData(19.995, 2000L)]
    public void Money_ToMinorUnits_ConvertsAccurately(decimal input, long expectedMinor)
    {
        Assert.Equal(expectedMinor, Money.ToMinorUnits(input));
    }

    [Fact]
    public void Money_CalculatePercentageMinor_RoundsAwayFromZero()
    {
        Assert.Equal(1000L, Money.CalculatePercentageMinor(10000L, 10m));
        Assert.Equal(100L, Money.CalculatePercentageMinor(333L, 30m)); // 99.9 -> 100
        Assert.Equal(0L, Money.CalculatePercentageMinor(10000L, 0m));
        Assert.Equal(10000L, Money.CalculatePercentageMinor(10000L, 120m));
    }

    [Theory]
    [InlineData(1.25, 1250L)]
    [InlineData(2.0, 2000L)]
    [InlineData(0.333, 333L)]
    public void Quantity_ToMilliUnits_ConvertsAccurately(decimal input, long expectedMilli)
    {
        Assert.Equal(expectedMilli, Quantity.ToMilliUnits(input));
    }

    [Fact]
    public void Quantity_MultiplyPriceByQuantity_MatchesExactTotal()
    {
        // Rs. 120.00/kg * 1.250 kg = Rs. 150.00 (15000 minor)
        var total = Quantity.MultiplyPriceByQuantity(Money.ToMinorUnits(120m), Quantity.ToMilliUnits(1.25m));
        Assert.Equal(15000L, total);
    }

    [Theory]
    [InlineData(-1, ExpiryStatus.Expired)]
    [InlineData(0, ExpiryStatus.Critical)]
    [InlineData(7, ExpiryStatus.Critical)]
    [InlineData(8, ExpiryStatus.Warning)]
    [InlineData(30, ExpiryStatus.Warning)]
    [InlineData(31, ExpiryStatus.Upcoming)]
    [InlineData(60, ExpiryStatus.Upcoming)]
    [InlineData(61, ExpiryStatus.Normal)]
    public void StockBatch_GetExpiryStatus_MatchesSpecRules(int daysFromToday, ExpiryStatus expected)
    {
        var today = new DateTime(2026, 12, 23);
        var batch = new StockBatch
        {
            ExpiryDate = today.AddDays(daysFromToday)
        };

        Assert.Equal(expected, batch.GetExpiryStatus(today));
    }

    [Fact]
    public void StockBatch_IsSellable_BlocksExpiredBlockedAndDepletedBatches()
    {
        var today = new DateTime(2026, 12, 23);

        Assert.True(new StockBatch { Status = BatchStatus.Active, RemainingQuantityMilli = 1000, ExpiryDate = today }.IsSellable(today));
        Assert.True(new StockBatch { Status = BatchStatus.Active, RemainingQuantityMilli = 1000, ExpiryDate = null }.IsSellable(today));
        Assert.False(new StockBatch { Status = BatchStatus.Active, RemainingQuantityMilli = 1000, ExpiryDate = today.AddDays(-1) }.IsSellable(today));
        Assert.False(new StockBatch { Status = BatchStatus.Blocked, RemainingQuantityMilli = 1000, ExpiryDate = today.AddDays(30) }.IsSellable(today));
        Assert.False(new StockBatch { Status = BatchStatus.Active, RemainingQuantityMilli = 0, ExpiryDate = today.AddDays(30) }.IsSellable(today));
    }
}
