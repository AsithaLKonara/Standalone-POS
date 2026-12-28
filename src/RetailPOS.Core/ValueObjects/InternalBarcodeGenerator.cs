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
}
