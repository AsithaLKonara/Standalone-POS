namespace RetailPOS.Core.ValueObjects;

/// <summary>
/// Converts between decimal quantities and integer milli-units (scale 1000)
/// to support both whole and weighted decimal quantities (e.g. 1.250 kg -> 1250)
/// without floating-point rounding errors.
/// </summary>
public static class Quantity
{
    public const int Scale = 1000;

    public static long ToMilliUnits(decimal value) =>
        (long)Math.Round(value * Scale, 0, MidpointRounding.AwayFromZero);

    public static decimal FromMilliUnits(long milliUnits) =>
        (decimal)milliUnits / Scale;

    /// <summary>
    /// Computes line total in minor units from unit price (minor) and quantity (milli).
    /// </summary>
    public static long MultiplyPriceByQuantity(long unitPriceMinor, long quantityMilli) =>
        (long)Math.Round((decimal)unitPriceMinor * quantityMilli / Scale, 0, MidpointRounding.AwayFromZero);

    public static string Format(long milliUnits)
    {
        var value = FromMilliUnits(milliUnits);
        return value % 1m == 0m ? value.ToString("N0") : value.ToString("0.###");
    }
}
