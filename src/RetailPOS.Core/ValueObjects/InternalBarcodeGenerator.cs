namespace RetailPOS.Core.ValueObjects;

/// <summary>
/// Pure, zero-dependency GS1 in-store EAN-13 barcode generator and module encoder.
/// Prefix 200-299 is reserved by GS1 globally for internal store-generated barcodes.
/// </summary>
public static class InternalBarcodeGenerator
{
    private static readonly string[] LeftOdd =
    {
        "0001101", "0011001", "0010011", "0111101", "0100011",
        "0110001", "0101111", "0111011", "0110111", "0001011"
    };

    private static readonly string[] LeftEven =
    {
        "0100111", "0110011", "0011011", "0100001", "0011101",
        "0111001", "0000101", "0010001", "0001001", "0010111"
    };

    private static readonly string[] Right =
    {
        "1110010", "1100110", "1101100", "1000010", "1011100",
        "1001110", "1010000", "1000100", "1001000", "1110100"
    };

    private static readonly string[] ParityPatterns =
    {
        "OOOOOO", "OOEOEE", "OOEEOE", "OOEEEO", "OEOOEE",
        "OEEOOE", "OEEEOO", "OEOEOE", "OEOEEO", "OEEOEO"
    };

    /// <summary>
    /// Generates a valid 13-digit internal EAN-13 barcode (prefix 200 + 9 digits + mod-10 check digit).
    /// </summary>
    public static string GenerateEan13(long sequenceOrProductId, string prefix = "200")
    {
        var cleanPrefix = new string((prefix ?? "200").Where(char.IsDigit).ToArray());
        if (cleanPrefix.Length != 3) cleanPrefix = "200";

        var bodyDigits = Math.Abs(sequenceOrProductId) % 1_000_000_000L;
        var first12 = cleanPrefix + bodyDigits.ToString("D9");
        var check = CalculateEan13CheckDigit(first12);
        return first12 + check;
    }

    /// <summary>
    /// Generates a unique random internal EAN-13 barcode using ticks + random entropy.
    /// </summary>
    public static string GenerateUniqueEan13(string prefix = "200")
    {
        var seed = (DateTime.UtcNow.Ticks / 1000L) ^ Random.Shared.NextInt64(100_000_000L, 999_999_999L);
        return GenerateEan13(seed, prefix);
    }

    public static int CalculateEan13CheckDigit(string first12Digits)
    {
        if (first12Digits is null || first12Digits.Length != 12 || !first12Digits.All(char.IsDigit))
            throw new ArgumentException("EAN-13 payload must be exactly 12 numeric digits.", nameof(first12Digits));

        var sum = 0;
        for (var i = 0; i < 12; i++)
        {
            var digit = first12Digits[i] - '0';
            sum += (i % 2 == 0) ? digit : digit * 3;
        }
        return (10 - (sum % 10)) % 10;
    }

    public static bool IsValidEan13(string barcode)
    {
        if (barcode is null || barcode.Length != 13 || !barcode.All(char.IsDigit))
            return false;
        return CalculateEan13CheckDigit(barcode[..12]) == (barcode[12] - '0');
    }

    /// <summary>
    /// Encodes a valid 13-digit EAN-13 barcode into the exact 95 GS1 module bits (true = dark bar).
    /// </summary>
    public static bool[] EncodeEan13Modules(string ean13)
    {
        if (!IsValidEan13(ean13))
            throw new ArgumentException($"Invalid EAN-13 barcode: '{ean13}'", nameof(ean13));

        var first = ean13[0] - '0';
        var parity = ParityPatterns[first];
        var bits = new bool[95];
        var idx = 0;

        void Append(string pattern)
        {
            foreach (var ch in pattern)
                bits[idx++] = ch == '1';
        }

        // Start guard
        Append("101");

        // Left 6 digits (indices 1..6)
        for (var i = 0; i < 6; i++)
        {
            var d = ean13[i + 1] - '0';
            Append(parity[i] == 'O' ? LeftOdd[d] : LeftEven[d]);
        }

        // Center guard
        Append("01010");

        // Right 6 digits (indices 7..12)
        for (var i = 0; i < 6; i++)
        {
            var d = ean13[i + 7] - '0';
            Append(Right[d]);
        }

        // End guard
        Append("101");
        return bits;
    }

    /// <summary>
    /// Formats a 13-digit EAN-13 barcode in standard GS1 visual grouping: "2 001234 567890".
    /// </summary>
    public static string FormatEan13HumanReadable(string ean13)
    {
        if (string.IsNullOrEmpty(ean13) || ean13.Length != 13 || !ean13.All(char.IsDigit))
            return ean13 ?? string.Empty;
        return $"{ean13[0]} {ean13[1..7]} {ean13[7..13]}";
    }

    public static bool HasNonAscii(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        foreach (var ch in text)
        {
            if (ch > 127) return true;
        }
        return false;
    }

    // Standard ISO/IEC 15417 Code 128 bar/space width patterns (indices 0..106)
    private static readonly string[] Code128Patterns =
    {
        "212222","222122","222221","121223","121322","131222","122213","122312","132212","221213",
        "221312","231212","112232","122132","122231","113222","123122","123221","223211","221132",
        "221231","213212","223112","312131","311222","321122","321221","312212","322112","322211",
        "212123","212321","232121","111323","131123","131321","112313","132113","132311","211313",
        "231113","231311","112133","112331","132131","113123","113321","133121","313121","211331",
        "231131","213113","213311","213131","311123","311321","331121","312113","312311","332111",
        "314111","221411","431111","111224","111422","121124","121421","141122","141221","112214",
        "112412","122114","122411","142112","142211","241211","221114","413111","241112","134111",
        "111242","121142","121241","114212","124112","124211","411212","421112","421211","212141",
        "214121","412121","111143","111341","131141","114113","114311","411113","411311","113141",
        "114131","311141","411131","211412","211214","211232","2331112"
    };

    /// <summary>
    /// Encodes printable ASCII text (32..126) as Code 128B module bits (true = dark bar).
    /// Supports arbitrary SKUs, alphanumeric internal codes, UPC-A, and EAN-8 fallback rendering.
    /// </summary>
    public static bool[] EncodeCode128BModules(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new ArgumentException("Code 128B payload cannot be empty.", nameof(text));

        var values = new List<int> { 104 }; // Start Code B
        var checksum = 104;
        var position = 1;
        foreach (var ch in text)
        {
            if (ch < 32 || ch > 126) continue;
            var v = ch - 32;
            values.Add(v);
            checksum += v * position++;
        }
        if (values.Count == 1)
            throw new ArgumentException("Code 128B payload contains no printable ASCII characters.", nameof(text));

        values.Add(checksum % 103);
        values.Add(106); // Stop pattern

        var bits = new List<bool>();
        foreach (var val in values)
        {
            var pattern = Code128Patterns[val];
            var isBar = true;
            foreach (var wChar in pattern)
            {
                var width = wChar - '0';
                for (var i = 0; i < width; i++)
                    bits.Add(isBar);
                isBar = !isBar;
            }
        }
        return bits.ToArray();
    }
}
