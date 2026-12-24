using RetailPOS.Core.Entities;
using RetailPOS.Core.Enums;
using RetailPOS.Core.ValueObjects;

namespace RetailPOS.Application.Services;

public sealed record BarcodeScanResult(
    bool IsValid,
    string RawBarcode,
    string Format,
    string LookupCode,
    long? EmbeddedQuantityMilli,
    long? EmbeddedPriceMinor,
    string? MatchedRuleName,
    string? Error = null);

/// <summary>
/// Configurable Barcode Processing Engine (V3 Plan Module A2).
/// Supports EAN-8, EAN-13, UPC-A, UPC-E, internal SKUs, and configurable
/// weight/price-embedded barcodes without hardcoding formats in UI forms.
/// </summary>
public static class BarcodeEngine
{
    public static BarcodeScanResult Parse(string rawInput, IReadOnlyList<BarcodeRule> rules)
    {
        var cleaned = (rawInput ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(cleaned))
            return new BarcodeScanResult(false, string.Empty, "Empty", string.Empty, null, null, null, "Barcode input is empty.");

        // First test active embedded rules (prefix + exact length + numeric segments)
        foreach (var rule in rules.Where(r => r.IsActive))
        {
            if (cleaned.Length != rule.TotalLength) continue;
            if (!cleaned.StartsWith(rule.Prefix, StringComparison.OrdinalIgnoreCase)) continue;
            if (rule.ProductCodeStart < 0 || rule.ProductCodeStart + rule.ProductCodeLength > cleaned.Length) continue;
            if (rule.ValueStart < 0 || rule.ValueStart + rule.ValueLength > cleaned.Length) continue;

            var codePart = cleaned.Substring(rule.ProductCodeStart, rule.ProductCodeLength);
            var valPart = cleaned.Substring(rule.ValueStart, rule.ValueLength);

            if (!IsAllDigits(valPart) || !long.TryParse(valPart, out var rawVal))
                continue;

            if (rawVal <= 0)
                return new BarcodeScanResult(false, cleaned, rule.ValueType == BarcodeValueType.Weight ? "EmbeddedWeight" : "EmbeddedPrice", codePart, null, null, rule.Name, "Embedded barcode value must be greater than zero.");

            var divisor = (decimal)Math.Pow(10, Math.Clamp(rule.DecimalPlaces, 0, 4));
            var scaled = rawVal / divisor;

            if (rule.ValueType == BarcodeValueType.Weight)
            {
                return new BarcodeScanResult(
                    IsValid: true,
                    RawBarcode: cleaned,
                    Format: "EmbeddedWeight",
                    LookupCode: codePart,
                    EmbeddedQuantityMilli: Quantity.ToMilliUnits(scaled),
                    EmbeddedPriceMinor: null,
                    MatchedRuleName: rule.Name);
            }

            return new BarcodeScanResult(
                IsValid: true,
                RawBarcode: cleaned,
                Format: "EmbeddedPrice",
                LookupCode: codePart,
                EmbeddedQuantityMilli: null,
                EmbeddedPriceMinor: Money.ToMinorUnits(scaled),
                MatchedRuleName: rule.Name);
        }

        // Standard symbology classification
        var format = ClassifyStandardFormat(cleaned);
        return new BarcodeScanResult(true, cleaned, format, cleaned, null, null, null);
    }

    public static string ClassifyStandardFormat(string barcode)
    {
        if (IsAllDigits(barcode))
        {
            return barcode.Length switch
            {
                8 => "EAN-8",
                12 => "UPC-A",
                13 => "EAN-13",
                6 or 7 => "UPC-E",
                _ => "Internal"
            };
        }
        return "Internal";
    }

    private static bool IsAllDigits(string value)
    {
        if (string.IsNullOrEmpty(value)) return false;
        foreach (var c in value)
            if (c < '0' || c > '9') return false;
        return true;
    }
}
