using System.Globalization;
using System.Text.RegularExpressions;
using RetailPOS.Core.Enums;
using RetailPOS.Core.Interfaces;

namespace RetailPOS.Application.Services;

/// <summary>
/// Pure domain barcode intelligence engine: GTIN check-digit validation, leading-zero
/// GTIN-14 normalization, format detection, internal vs registered distinction,
/// variable-weight EAN-13 detection, and GS1-128 / DataMatrix AI parsing.
/// Never interprets GS1 prefixes as manufacturing country.
/// </summary>
public static class BarcodeIntelligenceEngine
{
    private const char Fnc1 = '\u001D';

    private static readonly Regex ParenthesizedAiRegex = new(
        @"\((\d{2,4})\)([^()]+)",
        RegexOptions.Compiled);

    public static BarcodeAnalysis Analyze(string? rawInput)
    {
        var raw = (rawInput ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(raw))
        {
            return new BarcodeAnalysis(
                raw, string.Empty, null, BarcodeFormat.Unknown, BarcodeKind.Unknown,
                null, false, null, null, null, null, null, "Empty barcode");
        }

        // 1. GS1-128 / GS1 DataMatrix with Application Identifiers
        if (raw.Contains('(') && raw.Contains(')') || raw.Contains(Fnc1) || (raw.Length > 14 && raw.StartsWith("01", StringComparison.Ordinal) && raw.All(char.IsLetterOrDigit)))
        {
            var gs1 = ParseGs1ApplicationIdentifiers(raw);
            if (gs1 is not null)
                return gs1;
        }

        // Strip spaces/hyphens for standard numeric barcode checks
        var compact = new string(raw.Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray());

        // 2. PLU (4 or 5 digit loose produce code)
        if (compact.Length is 4 or 5 && compact.All(char.IsAsciiDigit))
        {
            return new BarcodeAnalysis(
                raw, compact, null, BarcodeFormat.Plu, BarcodeKind.PluProduce,
                null, false, null, null, null, null, null,
                $"PLU Produce Code ({compact.Length} digits) — local store item");
        }

        // 3. Standard GTIN numeric formats (EAN-8, UPC-A, EAN-13, GTIN-14 / ITF-14)
        if (compact.All(char.IsAsciiDigit) && compact.Length is 8 or 12 or 13 or 14)
        {
            var format = compact.Length switch
            {
                8 => BarcodeFormat.Ean8,
                12 => BarcodeFormat.UpcA,
                13 => BarcodeFormat.Ean13,
                14 => BarcodeFormat.Gtin14,
                _ => BarcodeFormat.Unknown
            };

            var checkValid = ValidateGs1CheckDigit(compact);
            var gtin14 = NormalizeToGtin14(compact);

            // Detect restricted/in-store prefixes (GS1 RCN: 20-29 variable-weight/internal, 02/04 internal)
            if (compact.Length == 13)
            {
                var prefix2 = compact[..2];
                if (int.TryParse(prefix2, NumberStyles.None, CultureInfo.InvariantCulture, out var p2) && p2 is >= 20 and <= 29)
                {
                    var valueDigits = compact[7..12];
                    decimal? encodedWeight = null;
                    if (int.TryParse(valueDigits, out var grams) && p2 is >= 20 and <= 24)
                        encodedWeight = grams / 1000m;

                    var status = checkValid ? "Valid check digit" : "Invalid check digit";
                    return new BarcodeAnalysis(
                        raw, compact, gtin14, BarcodeFormat.Ean13, BarcodeKind.VariableWeight,
                        checkValid, false, null, null, null, encodedWeight, null,
                        $"In-Store / Variable-Weight EAN-13 ({status}) — local lookup only");
                }
            }

            if (format == BarcodeFormat.Gtin14)
            {
                var status = checkValid ? "Valid check digit" : "Invalid check digit";
                // For external lookup, strip leading '0' to try EAN-13 when packaging indicator is 0
                var lookupKey = compact.StartsWith('0') ? compact[1..] : compact;
                return new BarcodeAnalysis(
                    raw, lookupKey, gtin14, format, BarcodeKind.LogisticsCarton,
                    checkValid, checkValid, null, null, null, null, null,
                    $"GTIN-14 / ITF-14 Carton ({status})");
            }

            if (compact.Length == 12 && (compact.StartsWith("02", StringComparison.Ordinal) || compact.StartsWith("04", StringComparison.Ordinal)))
            {
                return new BarcodeAnalysis(
                    raw, compact, gtin14, format, BarcodeKind.InternalStore,
                    checkValid, false, null, null, null, null, null,
                    $"Internal Store UPC-A ({(checkValid ? "Valid" : "Invalid")} check digit)");
            }

            var formatLabel = format switch
            {
                BarcodeFormat.Ean8 => "EAN-8",
                BarcodeFormat.UpcA => "UPC-A",
                BarcodeFormat.Ean13 => "EAN-13",
                _ => "GTIN"
            };

            return new BarcodeAnalysis(
                raw, compact, gtin14, format, BarcodeKind.RegisteredGtin,
                checkValid, checkValid, null, null, null, null, null,
                checkValid
                    ? $"{formatLabel} · Valid check digit"
                    : $"{formatLabel} · INVALID check digit");
        }

        // 4. Alphanumeric internal SKU/label barcode
        return new BarcodeAnalysis(
            raw, compact, null, BarcodeFormat.Internal, BarcodeKind.InternalStore,
            null, false, null, null, null, null, null,
            "Internal / Custom Barcode — local lookup only");
    }

    /// <summary>
    /// Standard GS1 Modulo-10 check digit validation for EAN-8, UPC-A (12), EAN-13, and GTIN-14.
    /// Weights alternate 3 and 1 starting from the rightmost digit before the check digit.
    /// </summary>
    public static bool ValidateGs1CheckDigit(string digits)
    {
        if (string.IsNullOrWhiteSpace(digits) || digits.Length < 8 || !digits.All(char.IsAsciiDigit))
            return false;

        var expected = ComputeGs1CheckDigit(digits[..^1]);
        return expected == (digits[^1] - '0');
    }

    public static int ComputeGs1CheckDigit(string bodyDigits)
    {
        var sum = 0;
        var weight = 3;
        for (var i = bodyDigits.Length - 1; i >= 0; i--)
        {
            sum += (bodyDigits[i] - '0') * weight;
            weight = weight == 3 ? 1 : 3;
        }
        return (10 - (sum % 10)) % 10;
    }

    /// <summary>
    /// Pads EAN-8, UPC-A, or EAN-13 with leading zeros to form a canonical 14-digit GTIN-14.
    /// </summary>
    public static string? NormalizeToGtin14(string digits)
    {
        if (string.IsNullOrWhiteSpace(digits) || !digits.All(char.IsAsciiDigit) || digits.Length > 14)
            return null;
        return digits.PadLeft(14, '0');
    }

    private static BarcodeAnalysis? ParseGs1ApplicationIdentifiers(string raw)
    {
        var ais = new Dictionary<string, string>(StringComparer.Ordinal);

        if (raw.Contains('(') && raw.Contains(')'))
        {
            foreach (Match m in ParenthesizedAiRegex.Matches(raw))
                ais[m.Groups[1].Value] = m.Groups[2].Value.Trim();
        }
        else
        {
            // Minimal raw FNC1 / unparenthesized parser for common retail AIs: 01, 17, 10, 21, 310x
            var cleaned = raw.Replace(Fnc1.ToString(), string.Empty, StringComparison.Ordinal);
            var pos = 0;
            while (pos + 2 <= cleaned.Length)
            {
                var ai2 = cleaned.Substring(pos, 2);
                if (ai2 == "01" && pos + 16 <= cleaned.Length)
                {
                    ais["01"] = cleaned.Substring(pos + 2, 14);
                    pos += 16;
                }
                else if (ai2 == "17" && pos + 8 <= cleaned.Length)
                {
                    ais["17"] = cleaned.Substring(pos + 2, 6);
                    pos += 8;
                }
                else if (pos + 4 <= cleaned.Length && cleaned.Substring(pos, 3) == "310" && char.IsAsciiDigit(cleaned[pos + 3]) && pos + 10 <= cleaned.Length)
                {
                    ais[cleaned.Substring(pos, 4)] = cleaned.Substring(pos + 4, 6);
                    pos += 10;
                }
                else if (ai2 is "10" or "21")
                {
                    // Variable-length AI ends at next FNC1 or end of string
                    var start = raw.IndexOf(ai2, pos, StringComparison.Ordinal);
                    if (start < 0) break;
                    var fncIdx = raw.IndexOf(Fnc1, start + 2);
                    var val = fncIdx >= 0 ? raw[(start + 2)..fncIdx] : raw[(start + 2)..];
                    ais[ai2] = val.Trim();
                    pos += 2 + val.Length;
                }
                else
                {
                    break;
                }
            }
        }

        if (!ais.TryGetValue("01", out var gtin14) || gtin14.Length != 14 || !gtin14.All(char.IsAsciiDigit))
            return null;

        var checkValid = ValidateGs1CheckDigit(gtin14);
        var lookupBarcode = gtin14.StartsWith('0') ? gtin14[1..] : gtin14;

        DateTime? expiry = null;
        if (ais.TryGetValue("17", out var expStr))
            expiry = ParseGs1Date(expStr);

        ais.TryGetValue("10", out var batch);
        ais.TryGetValue("21", out var serial);

        decimal? weightKg = null;
        var weightAi = ais.Keys.FirstOrDefault(k => k.Length == 4 && k.StartsWith("310", StringComparison.Ordinal) && char.IsAsciiDigit(k[3]));
        if (weightAi is not null && ais.TryGetValue(weightAi, out var wRaw) && int.TryParse(wRaw, out var wInt))
        {
            var decimals = weightAi[3] - '0';
            weightKg = wInt / (decimal)Math.Pow(10, decimals);
        }

        var parts = new List<string> { $"GS1-128 · GTIN {lookupBarcode} ({(checkValid ? "Valid" : "Invalid")})" };
        if (!string.IsNullOrEmpty(batch)) parts.Add($"Lot: {batch}");
        if (expiry.HasValue) parts.Add($"Exp: {expiry:yyyy-MM-dd}");
        if (weightKg.HasValue) parts.Add($"Wt: {weightKg:0.###} kg");

        return new BarcodeAnalysis(
            raw, lookupBarcode, gtin14, BarcodeFormat.Gs1128, BarcodeKind.RegisteredGtin,
            checkValid, checkValid, batch, expiry, serial, weightKg, null,
            string.Join(" · ", parts));
    }

    private static DateTime? ParseGs1Date(string yyMmDd)
    {
        if (yyMmDd.Length != 6 || !yyMmDd.All(char.IsAsciiDigit))
            return null;

        var yy = int.Parse(yyMmDd[..2], CultureInfo.InvariantCulture);
        var mm = int.Parse(yyMmDd[2..4], CultureInfo.InvariantCulture);
        var dd = int.Parse(yyMmDd[4..6], CultureInfo.InvariantCulture);

        if (mm is < 1 or > 12) return null;
        var year = 2000 + yy;
        // GS1 spec: day "00" means the last day of the month
        var day = dd == 0 ? DateTime.DaysInMonth(year, mm) : dd;
        if (day < 1 || day > DateTime.DaysInMonth(year, mm)) return null;

        return new DateTime(year, mm, day);
    }
}
