namespace RetailPOS.Core.ValueObjects;

/// <summary>
/// Converts between decimal currency values and integer minor units (cents, scale 100)
/// so SQLite never stores floating-point money values.
/// </summary>
public static class Money
{
    public const int Scale = 100;

    public static long ToMinorUnits(decimal amount) =>
        (long)Math.Round(amount * Scale, 0, MidpointRounding.AwayFromZero);

    public static decimal FromMinorUnits(long minorUnits) =>
        (decimal)minorUnits / Scale;

    public static long CalculatePercentageMinor(long amountMinor, decimal percentage)
    {
        if (percentage <= 0m) return 0L;
        if (percentage >= 100m) return amountMinor;
        return (long)Math.Round(amountMinor * (percentage / 100m), 0, MidpointRounding.AwayFromZero);
    }

    public static string Format(long minorUnits, string currencySymbol = "Rs.") =>
        $"{currencySymbol} {FromMinorUnits(minorUnits):N2}";
}
