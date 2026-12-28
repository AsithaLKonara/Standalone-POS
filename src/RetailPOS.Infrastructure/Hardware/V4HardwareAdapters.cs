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
        ArgumentNullException.ThrowIfNull(request);
        var safeCopies = Math.Clamp(copies, 1, 999);
        var priceText = Money.Format(request.UnitPriceMinor, request.CurrencySymbol);
        var items = new List<CalibratedLabelCell>(safeCopies);
        var cell = new CalibratedLabelCell(request.ProductName, request.Sku, request.Barcode, priceText);
        for (var i = 0; i < safeCopies; i++)
            items.Add(cell);

        return BuildCalibratedTsplCore(items, settings, storeName);
    }

    /// <summary>
    /// Packs multiple products continuously across multi-up thermal roll rows (LabelsPerRow) using calibrated TSPL output.
    /// </summary>
    public static string BuildCalibratedTsplBatchCommand(
        IReadOnlyList<BatchLabelEntry> entries,
        BarcodeLabelSettings settings,
        string? storeName = null)
    {
        if (entries is null || entries.Count == 0)
            return string.Empty;

        var items = new List<CalibratedLabelCell>();
        foreach (var entry in entries)
        {
            if (entry is null) continue;
            var safeCopies = Math.Clamp(entry.Copies, 0, 999);
            if (safeCopies <= 0) continue;

            var cell = new CalibratedLabelCell(entry.ProductName, entry.Sku, entry.Barcode, Money.Format(entry.PriceMinor));
            for (var c = 0; c < safeCopies; c++)
                items.Add(cell);
        }

        return items.Count == 0 ? string.Empty : BuildCalibratedTsplCore(items, settings, storeName);
    }

    private readonly record struct CalibratedLabelCell(
        string ProductName,
        string Sku,
        string Barcode,
        string PriceText);

    private static string BuildCalibratedTsplCore(
        IReadOnlyList<CalibratedLabelCell> items,
        BarcodeLabelSettings settings,
        string? storeName)
    {
        settings ??= new BarcodeLabelSettings();
        var is300Dpi = settings.Dpi >= 280;
        var dotsPerMm = is300Dpi ? 12m : 8m;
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

        // Scale TSPL font selection and character truncation proportionally to DPI and cell dot width
        var usableDotsW = Math.Max(80, cellDotsW - (int)Math.Round(3m * dotsPerMm));
        var smallFont = is300Dpi ? "2" : "1";
        var nameFont = is300Dpi ? "3" : "2";
        var priceFont = is300Dpi ? "4" : "3";
        var smallCharDots = is300Dpi ? 14 : 10;
        var nameCharDots = is300Dpi ? 18 : 14;
        var maxStoreChars = Math.Max(6, usableDotsW / smallCharDots);
        var maxNameChars = Math.Max(6, usableDotsW / nameCharDots);
        var maxSkuChars = Math.Max(4, maxStoreChars - 5); // "SKU: " prefix is 5 chars
        var cleanStore = string.IsNullOrWhiteSpace(storeName) ? string.Empty : Truncate(SanitizeTspl(storeName), maxStoreChars);

        var sb = new StringBuilder();
        sb.AppendLine($"SIZE {totalW:0.#} mm, {h:0.#} mm");
        sb.AppendLine($"GAP {gap:0.#} mm, 0 mm");
        sb.AppendLine($"SPEED {Math.Clamp(settings.PrintSpeed, 1, 6)}");
        sb.AppendLine($"DENSITY {Math.Clamp(settings.Darkness, 1, 15)}");
        sb.AppendLine("DIRECTION 1");

        var index = 0;
        while (index < items.Count)
        {
            var batch = Math.Min(cols, items.Count - index);
            sb.AppendLine("CLS");
            for (var c = 0; c < batch; c++)
            {
                var item = items[index++];
                var cleanName = Truncate(SanitizeTspl(item.ProductName), maxNameChars);
                var cleanSku = Truncate(SanitizeTspl(item.Sku), maxSkuChars);
                var cleanBarcode = SanitizeTspl(item.Barcode);
                var priceText = SanitizeTspl(item.PriceText);

                var colX = Math.Max(0, c * (cellDotsW + colGapDots) + 12 + offX);
                var y = Math.Max(0, 12 + offY);
                if (settings.ShowStoreName && !string.IsNullOrEmpty(cleanStore))
                {
                    sb.AppendLine($"TEXT {colX},{y},\"{smallFont}\",0,1,1,\"{cleanStore}\"");
                    y += (int)Math.Round(2.5m * dotsPerMm);
                }
                sb.AppendLine($"TEXT {colX},{y},\"{nameFont}\",0,1,1,\"{cleanName}\"");
                y += (int)Math.Round(3.5m * dotsPerMm);
                if (settings.ShowSku && !string.IsNullOrWhiteSpace(cleanSku))
                {
                    sb.AppendLine($"TEXT {colX},{y},\"{smallFont}\",0,1,1,\"SKU: {cleanSku}\"");
                    y += (int)Math.Round(2.8m * dotsPerMm);
                }

                var isEan13 = InternalBarcodeGenerator.IsValidEan13(cleanBarcode);
                var symbology = isEan13 ? "EAN13" : "128";
                var estimatedModules = isEan13 ? 113 : Math.Max(79, cleanBarcode.Length * 11 + 35);
                var maxFittingNarrow = Math.Max(1, usableDotsW / estimatedModules);
                var targetNarrow = is300Dpi
                    ? (singleW >= 60m ? 4 : singleW >= 40m ? 3 : 2)
                    : (singleW >= 60m ? 3 : singleW >= 34m ? 2 : 1);
                var narrow = Math.Clamp(Math.Min(targetNarrow, maxFittingNarrow), 1, 4);

                var humanGap = settings.ShowBarcodeText ? (int)Math.Round(3.2m * dotsPerMm) : (int)Math.Round(1.2m * dotsPerMm);
                var priceReserve = settings.ShowPrice ? (int)Math.Round(5.5m * dotsPerMm) : (int)Math.Round(3m * dotsPerMm);
                var minBarH = Math.Max(20, (int)Math.Round(3.5m * dotsPerMm));
                var maxBarH = (int)Math.Round(15m * dotsPerMm);
                var barH = Math.Clamp(dotsH - y - humanGap - priceReserve, minBarH, maxBarH);
                var humanFlag = settings.ShowBarcodeText ? 1 : 0;
                sb.AppendLine($"BARCODE {colX},{y},\"{symbology}\",{barH},{humanFlag},0,{narrow},{narrow},\"{cleanBarcode}\"");
                y += barH + humanGap;
                if (settings.ShowPrice)
                {
                    var priceY = Math.Min(y, Math.Max(0, dotsH - priceReserve));
                    var activePriceFont = priceText.Length * (is300Dpi ? 26 : 18) > usableDotsW ? nameFont : priceFont;
                    sb.AppendLine($"TEXT {colX},{priceY},\"{activePriceFont}\",0,1,1,\"{priceText}\"");
                }
            }
            sb.AppendLine("PRINT 1,1");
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

    public async Task PrintCalibratedBatchAsync(
        IReadOnlyList<BatchLabelEntry> entries,
        BarcodeLabelSettings settings,
        string? storeName = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_outputTarget))
            throw new InvalidOperationException("Label printer target is not configured.");

        var cmd = BarcodeLabelFormatter.BuildCalibratedTsplBatchCommand(entries, settings, storeName);
        if (string.IsNullOrEmpty(cmd))
            return;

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
