using System.Text;
using RetailPOS.Core.DTOs;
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

    /// <summary>
    /// Full calibrated TSPL generator honoring DPI (203/300), density, speed, X/Y offsets, and multi-up thermal rolls.
    /// </summary>
    public static string BuildCalibratedTsplCommand(
        BarcodeLabelRequest request,
        int copies,
        BarcodeLabelSettings settings,
        string? storeName = null)
    {
        var safeCopies = Math.Clamp(copies, 1, 999);
        var cleanName = SanitizeTspl(request.ProductName);
        var cleanSku = SanitizeTspl(request.Sku);
        var cleanBarcode = SanitizeTspl(request.Barcode);
        var priceText = SanitizeTspl(Money.Format(request.UnitPriceMinor, request.CurrencySymbol));
        var dotsPerMm = settings.Dpi >= 280 ? 12m : 8m;
        var cols = Math.Clamp(settings.LabelsPerRow, 1, 4);
        var singleW = Math.Clamp(settings.WidthMm, 15m, 210m);
        var totalW = cols == 1 ? singleW : (singleW * cols + Math.Clamp(settings.ColumnGapMm, 0m, 20m) * (cols - 1));
        var h = Math.Clamp(settings.HeightMm, 10m, 297m);
        var gap = Math.Clamp(settings.GapMm, 0m, 20m);
        var colGapDots = (int)Math.Round(Math.Clamp(settings.ColumnGapMm, 0m, 20m) * dotsPerMm);
        var cellDotsW = (int)Math.Round(singleW * dotsPerMm);
        var dotsH = (int)Math.Round(h * dotsPerMm);
        var offX = (int)Math.Round(settings.OffsetXMm * dotsPerMm);
        var offY = (int)Math.Round(settings.OffsetYMm * dotsPerMm);

        var sb = new StringBuilder();
        sb.AppendLine($"SIZE {totalW:0.#} mm, {h:0.#} mm");
        sb.AppendLine($"GAP {gap:0.#} mm, 0 mm");
        sb.AppendLine($"SPEED {Math.Clamp(settings.PrintSpeed, 1, 6)}");
        sb.AppendLine($"DENSITY {Math.Clamp(settings.Darkness, 1, 15)}");
        sb.AppendLine("DIRECTION 1");

        var remaining = safeCopies;
        while (remaining > 0)
        {
            var batch = Math.Min(cols, remaining);
            sb.AppendLine("CLS");
            for (var c = 0; c < batch; c++)
            {
                var x = c * (cellDotsW + colGapDots) + Math.Max(0, 12 + offX);
                var y = Math.Max(0, 12 + offY);
                if (settings.ShowStoreName && !string.IsNullOrWhiteSpace(storeName))
                {
                    sb.AppendLine($"TEXT {x},{y},\"1\",0,1,1,\"{Truncate(SanitizeTspl(storeName), 28)}\"");
                    y += (int)Math.Round(2.5m * dotsPerMm);
                }
                sb.AppendLine($"TEXT {x},{y},\"2\",0,1,1,\"{Truncate(cleanName, 24)}\"");
                y += (int)Math.Round(3.5m * dotsPerMm);
                if (settings.ShowSku && !string.IsNullOrWhiteSpace(cleanSku))
                {
                    sb.AppendLine($"TEXT {x},{y},\"1\",0,1,1,\"SKU: {Truncate(cleanSku, 20)}\"");
                    y += (int)Math.Round(2.8m * dotsPerMm);
                }
                var priceReserve = settings.ShowPrice ? (int)Math.Round(5.5m * dotsPerMm) : (int)Math.Round(3m * dotsPerMm);
                var barH = Math.Clamp(dotsH - y - priceReserve, 32, 120);
                var humanFlag = settings.ShowBarcodeText ? 1 : 0;
                sb.AppendLine($"BARCODE {x},{y},\"128\",{barH},{humanFlag},0,2,2,\"{cleanBarcode}\"");
                y += barH + (settings.ShowBarcodeText ? (int)Math.Round(3.2m * dotsPerMm) : (int)Math.Round(1.2m * dotsPerMm));
                if (settings.ShowPrice)
                    sb.AppendLine($"TEXT {x},{y},\"3\",0,1,1,\"{priceText}\"");
            }
            sb.AppendLine("PRINT 1,1");
            remaining -= batch;
        }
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
        await SendRawTsplAsync(cmd, cancellationToken).ConfigureAwait(false);
    }

    public async Task PrintCalibratedLabelAsync(
        BarcodeLabelRequest label,
        int copies,
        BarcodeLabelSettings settings,
        string? storeName = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_outputTarget))
            throw new InvalidOperationException("Label printer target is not configured.");

        var cmd = BarcodeLabelFormatter.BuildCalibratedTsplCommand(label, copies, settings, storeName);
        await SendRawTsplAsync(cmd, cancellationToken).ConfigureAwait(false);
    }

    private async Task SendRawTsplAsync(string cmd, CancellationToken cancellationToken)
    {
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
