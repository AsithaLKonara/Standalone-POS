using System.Text;
using RetailPOS.Core.Interfaces;
using RetailPOS.Core.ValueObjects;

namespace RetailPOS.Infrastructure.Hardware;

/// <summary>
/// Sends standard ESC/POS cash drawer kick pulse (ESC p m t1 t2) to the configured printer port/target.
/// </summary>
public sealed class EscPosCashDrawer : ICashDrawer
{
    public static readonly byte[] StandardKickCommand = { 0x1B, 0x70, 0x00, 0x19, 0xFA };
    private readonly string _outputTarget;

    public EscPosCashDrawer(string outputTarget)
    {
        _outputTarget = outputTarget;
    }

    public async Task OpenDrawerAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_outputTarget))
            throw new InvalidOperationException("Cash drawer target port/printer is not configured.");

        var dir = Path.GetDirectoryName(_outputTarget);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        await File.WriteAllBytesAsync(_outputTarget, StandardKickCommand, cancellationToken).ConfigureAwait(false);
    }

    public Task<bool> TestConnectionAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(!string.IsNullOrWhiteSpace(_outputTarget));
}

/// <summary>
/// Formats TSPL (TSC/Xprinter compatible) barcode label commands for supermarket shelf & item labels.
/// </summary>
public static class BarcodeLabelFormatter
{
    public static string BuildTsplCommand(BarcodeLabelRequest request, int copies = 1) =>
        BuildTsplCommand(request, copies, widthMm: 50m, heightMm: 30m, gapMm: 2m, showPrice: true, showSku: true);

    public static string BuildTsplCommand(
        BarcodeLabelRequest request,
        int copies,
        decimal widthMm,
        decimal heightMm,
        decimal gapMm = 2m,
        bool showPrice = true,
        bool showSku = true,
        string? storeName = null)
    {
        var safeCopies = Math.Clamp(copies, 1, 500);
        var cleanName = SanitizeTspl(request.ProductName);
        var cleanSku = SanitizeTspl(request.Sku);
        var cleanBarcode = SanitizeTspl(request.Barcode);
        var priceText = SanitizeTspl(Money.Format(request.UnitPriceMinor, request.CurrencySymbol));
        var w = Math.Clamp(widthMm, 20m, 210m);
        var h = Math.Clamp(heightMm, 12m, 297m);
        var gap = Math.Clamp(gapMm, 0m, 20m);
        var dotsH = (int)Math.Round(h * 8m); // 203 DPI standard TSPL (8 dots/mm)

        var sb = new StringBuilder();
        sb.AppendLine($"SIZE {w:0.#} mm, {h:0.#} mm");
        sb.AppendLine($"GAP {gap:0.#} mm, 0 mm");
        sb.AppendLine("DIRECTION 1");
        sb.AppendLine("CLS");

        var y = 12;
        if (!string.IsNullOrWhiteSpace(storeName))
        {
            sb.AppendLine($"TEXT 16,{y},\"1\",0,1,1,\"{Truncate(SanitizeTspl(storeName), 28)}\"");
            y += 20;
        }
        sb.AppendLine($"TEXT 16,{y},\"2\",0,1,1,\"{Truncate(cleanName, 24)}\"");
        y += 30;
        if (showSku)
        {
            sb.AppendLine($"TEXT 16,{y},\"1\",0,1,1,\"SKU: {Truncate(cleanSku, 20)}\"");
            y += 24;
        }

        var barH = Math.Clamp(dotsH - y - (showPrice ? 44 : 24), 40, 100);
        sb.AppendLine($"BARCODE 16,{y},\"128\",{barH},1,0,2,2,\"{cleanBarcode}\"");
        y += barH + 26;

        if (showPrice)
            sb.AppendLine($"TEXT 16,{y},\"3\",0,1,1,\"{priceText}\"");

        sb.AppendLine($"PRINT {safeCopies},1");
        return sb.ToString();
    }

    private static string SanitizeTspl(string s) =>
        (s ?? string.Empty)
            .Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal)
            .Replace("\"", "'", StringComparison.Ordinal)
            .Trim();

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];
}

public sealed class TsplLabelPrinter : ILabelPrinter
{
    private readonly string _outputTarget;

    public TsplLabelPrinter(string outputTarget) => _outputTarget = outputTarget;

    public async Task PrintLabelAsync(BarcodeLabelRequest label, int copies = 1, CancellationToken cancellationToken = default)
        => await PrintLabelAsync(label, copies, widthMm: 50m, heightMm: 30m, gapMm: 2m, showPrice: true, showSku: true, storeName: null, cancellationToken).ConfigureAwait(false);

    public async Task PrintLabelAsync(
        BarcodeLabelRequest label,
        int copies,
        decimal widthMm,
        decimal heightMm,
        decimal gapMm,
        bool showPrice,
        bool showSku,
        string? storeName = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_outputTarget))
            throw new InvalidOperationException("Label printer target is not configured.");

        var cmd = BarcodeLabelFormatter.BuildTsplCommand(label, copies, widthMm, heightMm, gapMm, showPrice, showSku, storeName);
        var bytes = Encoding.ASCII.GetBytes(cmd);
        var trimmed = _outputTarget.Trim();

        // Direct COM serial port target (never call Directory.CreateDirectory on device names!)
        if (trimmed.StartsWith("COM", StringComparison.OrdinalIgnoreCase) && trimmed.Length <= 6)
        {
            await Task.Run(() =>
            {
                using var port = new System.IO.Ports.SerialPort(trimmed, 9600, System.IO.Ports.Parity.None, 8, System.IO.Ports.StopBits.One);
                port.Open();
                port.Write(bytes, 0, bytes.Length);
            }, cancellationToken).ConfigureAwait(false);
            return;
        }

        // Raw Windows device path (e.g. \\.\USB001 or LPT1) — skip Directory.CreateDirectory
        var isRawDevice = trimmed.StartsWith(@"\\.\", StringComparison.Ordinal) ||
                          trimmed.StartsWith("LPT", StringComparison.OrdinalIgnoreCase);
        if (!isRawDevice)
        {
            var dir = Path.GetDirectoryName(trimmed);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);
        }

        await File.WriteAllBytesAsync(trimmed, bytes, cancellationToken).ConfigureAwait(false);
    }

    public Task<bool> TestConnectionAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(!string.IsNullOrWhiteSpace(_outputTarget));
}
