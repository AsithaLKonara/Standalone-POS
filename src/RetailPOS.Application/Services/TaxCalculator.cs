using System.Globalization;

namespace RetailPOS.Application.Services;

public sealed record VatBreakdown(long NetExclVatMinor, long VatMinor, long GrossInclVatMinor);

/// <summary>
/// Integer-safe VAT & Sri Lanka IRD Oct 2026 Tax Invoice calculator (Gazette No. 2481/22 & 2500/106).
/// Uses basis points (e.g. 1800 = 18.00%) with zero floating-point rounding drift.
/// </summary>
public static class TaxCalculator
{
    public const int StandardVatBasisPoints = 1800; // 18.00%

    public static VatBreakdown Calculate(long amountMinor, int rateBasisPoints, bool isTaxInclusive)
    {
        if (amountMinor <= 0 || rateBasisPoints <= 0)
            return new VatBreakdown(Math.Max(0L, amountMinor), 0L, Math.Max(0L, amountMinor));

        if (isTaxInclusive)
        {
            // Net = Gross * 10000 / (10000 + rateBp)
            var denom = 10_000m + rateBasisPoints;
            var net = (long)Math.Round(amountMinor * 10_000m / denom, 0, MidpointRounding.AwayFromZero);
            var vat = Math.Max(0L, amountMinor - net);
            return new VatBreakdown(net, vat, amountMinor);
        }

        // Tax exclusive: VAT = Net * rateBp / 10000
        var tax = (long)Math.Round(amountMinor * (decimal)rateBasisPoints / 10_000m, 0, MidpointRounding.AwayFromZero);
        return new VatBreakdown(amountMinor, tax, amountMinor + tax);
    }

    /// <summary>
    /// Formats IRD monthly-resetting compliance serial: e.g. 26DEC_SMRT_00045
    /// </summary>
    public static string FormatMonthlyTaxInvoiceSerial(DateTime localDate, string businessCode, long sequenceNumber)
    {
        var monthPart = localDate.ToString("yyMMM", CultureInfo.InvariantCulture).ToUpperInvariant();
        var cleanCode = string.IsNullOrWhiteSpace(businessCode)
            ? "XONT"
            : new string(businessCode.Trim().ToUpperInvariant().Where(char.IsLetterOrDigit).Take(6).ToArray());
        if (string.IsNullOrEmpty(cleanCode)) cleanCode = "XONT";
        return $"{monthPart}_{cleanCode}_{sequenceNumber:D5}";
    }

    public static bool IsValidSriLankaTin(string? tin)
    {
        if (string.IsNullOrWhiteSpace(tin)) return false;
        var trimmed = tin.Trim();
        return trimmed.Length == 9 && trimmed.All(char.IsDigit);
    }
}
