using RetailPOS.Core.DTOs;
using RetailPOS.Core.Interfaces;

namespace RetailPOS.Infrastructure.Hardware;

/// <summary>
/// Receipt printer adapter that formats ESC/POS bytes and writes them to a configured
/// stream/port or raw file/device path (e.g., USB printer share, COM port, or test spool file).
/// </summary>
public sealed class EscPosReceiptPrinter : IReceiptPrinter
{
    private readonly string _outputTarget;

    public EscPosReceiptPrinter(string outputTarget)
    {
        _outputTarget = outputTarget;
    }

    public async Task PrintReceiptAsync(Receipt receipt, CancellationToken cancellationToken = default)
    {
        var bytes = EscPosReceiptFormatter.BuildEscPosBytes(receipt);
        if (string.IsNullOrWhiteSpace(_outputTarget))
            throw new InvalidOperationException("Receipt printer target is not configured.");

        var dir = Path.GetDirectoryName(_outputTarget);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        await File.WriteAllBytesAsync(_outputTarget, bytes, cancellationToken).ConfigureAwait(false);
    }

    public Task<bool> TestConnectionAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(!string.IsNullOrWhiteSpace(_outputTarget));
}

/// <summary>
/// Parses ASCII weight lines emitted by common RS232/USB-serial weighing scales
/// (e.g., "ST,GS,+  1.250 kg" or "1.250"). Supports manual weight entry fallback.
/// </summary>
public static class ScaleProtocolParser
{
    public static bool TryParseWeight(string rawLine, int decimalPlaces, out decimal weight)
    {
        weight = 0m;
        if (string.IsNullOrWhiteSpace(rawLine))
            return false;

        // Extract first numeric token (optional +/- sign, digits, optional decimal)
        var span = rawLine.AsSpan();
        var start = -1;
        var end = -1;
        for (var i = 0; i < span.Length; i++)
        {
            var c = span[i];
            if (start == -1 && (char.IsDigit(c) || c == '+' || c == '-'))
            {
                if ((c == '+' || c == '-') && i + 1 < span.Length && !char.IsDigit(span[i + 1]) && span[i + 1] != ' ')
                    continue;
                start = i;
            }
            else if (start != -1 && !(char.IsDigit(c) || c == '.' || c == ' ' && end == -1))
            {
                end = i;
                break;
            }
        }

        if (start == -1) return false;
        if (end == -1) end = span.Length;

        var token = span[start..end].ToString().Replace(" ", string.Empty, StringComparison.Ordinal);
        if (!decimal.TryParse(token, System.Globalization.NumberStyles.AllowLeadingSign | System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out var parsed))
            return false;

        if (parsed < 0) return false;
        weight = Math.Round(parsed, Math.Clamp(decimalPlaces, 0, 3), MidpointRounding.AwayFromZero);
        return true;
    }
}

public sealed class NullWeighingScale : IWeighingScale
{
    public Task<decimal> ReadWeightAsync(CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("No weighing scale is connected. Please enter weight manually.");
}

/// <summary>
/// Formats 2x20 VFD customer pole display frames (line 1: item name, line 2: price/total).
/// </summary>
public static class PoleDisplayFormatter
{
    public const int LineWidth = 20;

    public static string FormatItemFrame(string itemName, decimal price, string currencySymbol = "Rs.")
    {
        var line1 = TruncateOrPad(itemName, LineWidth);
        var line2 = TruncateOrPad($"{currencySymbol} {price:N2}", LineWidth);
        return line1 + line2;
    }

    public static string FormatTotalFrame(decimal total, string currencySymbol = "Rs.")
    {
        var line1 = TruncateOrPad("TOTAL", LineWidth);
        var line2 = TruncateOrPad($"{currencySymbol} {total:N2}", LineWidth);
        return line1 + line2;
    }

    private static string TruncateOrPad(string text, int width)
    {
        var clean = (text ?? string.Empty).Trim();
        return clean.Length >= width ? clean[..width] : clean.PadRight(width);
    }
}

public sealed class MemoryCustomerDisplay : ICustomerDisplay
{
    public string LastFrame { get; private set; } = string.Empty;

    public Task ShowItemAsync(string name, decimal price, CancellationToken cancellationToken = default)
    {
        LastFrame = PoleDisplayFormatter.FormatItemFrame(name, price);
        return Task.CompletedTask;
    }

    public Task ShowTotalAsync(decimal total, CancellationToken cancellationToken = default)
    {
        LastFrame = PoleDisplayFormatter.FormatTotalFrame(total);
        return Task.CompletedTask;
    }

    public Task ClearAsync(CancellationToken cancellationToken = default)
    {
        LastFrame = new string(' ', PoleDisplayFormatter.LineWidth * 2);
        return Task.CompletedTask;
    }
}
