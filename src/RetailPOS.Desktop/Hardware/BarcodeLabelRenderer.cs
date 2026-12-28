using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using RetailPOS.Core.DTOs;
using RetailPOS.Core.ValueObjects;

namespace RetailPOS.Desktop.Hardware;

/// <summary>
/// Renders and prints crisp, proportionally scaled EAN-13 &amp; Code 128B barcode labels.
/// Supports configurable mm sizes (50x25, 50x30, 40x30, 38x25, Custom), 300-DPI PNG export,
/// visibility toggles (Store Name, SKU, Price), GS1 EAN-13 grouping, and A4 sticker sheet grids.
/// </summary>
public static class BarcodeLabelRenderer
{
    public static Bitmap RenderLabelBitmap(
        string productName,
        string barcode,
        long priceMinor,
        int widthPx = 420,
        int heightPx = 220,
        string? sku = null,
        string? storeName = null,
        bool showPrice = true,
        bool showSku = false,
        bool showBarcodeText = true)
    {
        var bmp = new Bitmap(Math.Max(120, widthPx), Math.Max(70, heightPx));
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.None;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        g.Clear(Color.White);

        var padX = Math.Max(4f, widthPx * 0.03f);
        var padY = Math.Max(3f, heightPx * 0.04f);
        DrawLabel(g, productName, barcode, priceMinor,
            new RectangleF(padX, padY, widthPx - padX * 2f, heightPx - padY * 2f),
            sku, storeName, showPrice, showSku, showBarcodeText);
        return bmp;
    }

    public static void DrawLabel(
        Graphics g,
        string productName,
        string barcode,
        long priceMinor,
        RectangleF bounds,
        string? sku = null,
        string? storeName = null,
        bool showPrice = true,
        bool showSku = false,
        bool showBarcodeText = true)
    {
        var h = Math.Max(40f, bounds.Height);
        var w = Math.Max(60f, bounds.Width);
        using var black = new SolidBrush(Color.Black);
        using var muted = new SolidBrush(Color.FromArgb(60, 60, 66));
        using var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter };

        // Proportional heights guarantee ZERO clipping at 50x25mm, 38x25mm, or 300 DPI PNG!
        var showStoreLine = !string.IsNullOrWhiteSpace(storeName);
        var showSkuLine = showSku && !string.IsNullOrWhiteSpace(sku);

        var storeH = showStoreLine ? h * 0.11f : 0f;
        var nameH = h * (showPrice ? 0.17f : 0.21f);
        var skuH = showSkuLine ? h * 0.10f : 0f;
        var priceH = showPrice ? h * 0.15f : 0f;
        var codeH = showBarcodeText ? h * 0.13f : 0f;
        var gap = Math.Max(1f, h * 0.015f);
        var usedH = storeH + nameH + skuH + priceH + codeH + gap * 4f;
        var barH = Math.Max(h * 0.26f, h - usedH);

        // Compute readable font sizes scaled strictly to line slot heights (GraphicsUnit.Pixel works identically on screen & 300 DPI!)
        using var storeFont = new Font("Segoe UI", Math.Max(5f, storeH * 0.72f), FontStyle.Bold, GraphicsUnit.Pixel);
        using var nameFont = new Font("Segoe UI", Math.Max(6f, nameH * 0.68f), FontStyle.Bold, GraphicsUnit.Pixel);
        using var skuFont = new Font("Segoe UI", Math.Max(5f, skuH * 0.72f), FontStyle.Regular, GraphicsUnit.Pixel);
        using var priceFont = new Font("Segoe UI", Math.Max(6f, priceH * 0.72f), FontStyle.Bold, GraphicsUnit.Pixel);
        using var codeFont = new Font("Consolas", Math.Max(5.5f, codeH * 0.74f), FontStyle.Bold, GraphicsUnit.Pixel);

        var y = bounds.Top;
        if (showStoreLine)
        {
            g.DrawString(storeName!, storeFont, muted, new RectangleF(bounds.Left, y, w, storeH), center);
            y += storeH;
        }

        g.DrawString(productName, nameFont, black, new RectangleF(bounds.Left, y, w, nameH), center);
        y += nameH;

        if (showSkuLine)
        {
            g.DrawString($"SKU: {sku}", skuFont, muted, new RectangleF(bounds.Left, y, w, skuH), center);
            y += skuH;
        }

        if (showPrice)
        {
            g.DrawString(Money.Format(priceMinor), priceFont, black, new RectangleF(bounds.Left, y, w, priceH), center);
            y += priceH;
        }
        y += gap;

        var barTop = y;
        var cleanCode = (barcode ?? string.Empty).Trim();
        var isEan13 = InternalBarcodeGenerator.IsValidEan13(cleanCode);
        bool[]? modules = null;
        if (isEan13)
        {
            modules = InternalBarcodeGenerator.EncodeEan13Modules(cleanCode);
        }
        else if (!string.IsNullOrWhiteSpace(cleanCode))
        {
            try { modules = InternalBarcodeGenerator.EncodeCode128BModules(cleanCode); }
            catch { modules = null; }
        }

        if (modules is not null && modules.Length > 0)
        {
            var quietModules = isEan13 ? 18 : 20;
            var totalModules = modules.Length + quietModules;
            var modW = w / totalModules;
            var startX = bounds.Left + (quietModules / 2f) * modW;

            for (var i = 0; i < modules.Length; i++)
            {
                if (!modules[i]) continue;
                var isGuard = isEan13 && (i < 3 || (i >= 45 && i < 50) || i >= 92);
                var rectH = isGuard ? barH + gap * 1.6f : barH;
                g.FillRectangle(black, startX + i * modW, barTop, Math.Max(0.8f, modW + 0.04f), rectH);
            }
        }
        else if (string.IsNullOrWhiteSpace(cleanCode))
        {
            using var borderPen = new Pen(Color.FromArgb(200, 200, 208), 1f);
            using var placeholderFont = new Font("Segoe UI", Math.Max(6f, h * 0.068f), FontStyle.Italic, GraphicsUnit.Pixel);
            g.DrawRectangle(borderPen, bounds.Left + w * 0.08f, barTop, w * 0.84f, barH);
            g.DrawString("No barcode — generate first", placeholderFont, muted, new RectangleF(bounds.Left + w * 0.08f, barTop, w * 0.84f, barH), center);
        }
        else
        {
            using var borderPen = new Pen(Color.FromArgb(200, 200, 208), 1f);
            g.DrawRectangle(borderPen, bounds.Left + w * 0.1f, barTop, w * 0.8f, barH);
            g.DrawString(cleanCode, nameFont, black, new RectangleF(bounds.Left, barTop, w, barH), center);
        }

        if (showBarcodeText)
        {
            var humanText = isEan13 ? InternalBarcodeGenerator.FormatEan13HumanReadable(cleanCode) : cleanCode;
            g.DrawString(humanText, codeFont, black, new RectangleF(bounds.Left, barTop + barH + gap, w, codeH), center);
        }
    }

    /// <summary>
    /// Saves a crisp print-ready 300-DPI PNG barcode label scaled to the exact physical mm size.
    /// </summary>
    public static void SaveLabelPng(
        string filePath,
        string productName,
        string barcode,
        long priceMinor,
        BarcodeLabelSettings? settings = null,
        string? sku = null,
        string? storeName = null,
        int dpi = 300)
    {
        var cfg = settings ?? new BarcodeLabelSettings();
        var pxW = cfg.GetWidthPixelsAtDpi(dpi);
        var pxH = cfg.GetHeightPixelsAtDpi(dpi);
        using var bmp = RenderLabelBitmap(productName, barcode, priceMinor, pxW, pxH,
            sku: sku,
            storeName: cfg.ShowStoreName ? storeName : null,
            showPrice: cfg.ShowPrice,
            showSku: cfg.ShowSku,
            showBarcodeText: cfg.ShowBarcodeText);
        bmp.SetResolution(dpi, dpi);
        bmp.Save(filePath, ImageFormat.Png);
    }

    public static Task PrintWindowsLabelAsync(
        string printerName,
        string productName,
        string barcode,
        long priceMinor,
        int copies = 1,
        BarcodeLabelSettings? settings = null,
        string? sku = null,
        string? storeName = null,
        CancellationToken cancellationToken = default) =>
        Task.Run(() =>
        {
            var cfg = settings ?? new BarcodeLabelSettings();
            using var doc = new PrintDocument();
            if (!string.IsNullOrWhiteSpace(printerName))
                doc.PrinterSettings.PrinterName = printerName;
            if (!doc.PrinterSettings.IsValid)
                throw new InvalidOperationException($"Windows printer '{printerName}' is not available or invalid.");

            var wH = cfg.GetWidthHundredthsInch();
            var hH = cfg.GetHeightHundredthsInch();
            var offX = (float)(cfg.OffsetXMm * 100m / 25.4m);
            var offY = (float)(cfg.OffsetYMm * 100m / 25.4m);
            var remaining = Math.Clamp(copies, 1, 500);
            doc.PrinterSettings.Copies = 1;
            doc.DefaultPageSettings.PaperSize = new PaperSize($"Label_{cfg.WidthMm:0}x{cfg.HeightMm:0}", wH, hH);
            doc.DefaultPageSettings.Margins = new Margins(0, 0, 0, 0);
            doc.PrintPage += (_, e) =>
            {
                var g = e.Graphics!;
                g.SmoothingMode = SmoothingMode.None;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                DrawLabel(g, productName, barcode, priceMinor,
                    new RectangleF(offX + 4f, offY + 3f, Math.Max(40f, e.MarginBounds.Width - 8f), Math.Max(30f, e.MarginBounds.Height - 6f)),
                    sku: sku,
                    storeName: cfg.ShowStoreName ? storeName : null,
                    showPrice: cfg.ShowPrice,
                    showSku: cfg.ShowSku,
                    showBarcodeText: cfg.ShowBarcodeText);
                remaining--;
                e.HasMorePages = remaining > 0;
            };
            doc.Print();
        }, cancellationToken);

    /// <summary>
    /// Prints a queue of barcode stickers onto a thermal roll printer (supports 1-up, 2-up, 3-up, 4-up rows + X/Y offsets).
    /// </summary>
    public static Task PrintThermalRollBatchAsync(
        string printerName,
        IReadOnlyList<BatchLabelEntry> entries,
        BarcodeLabelSettings settings,
        string? storeName = null,
        CancellationToken cancellationToken = default) =>
        Task.Run(() =>
        {
            var queue = new List<BatchLabelEntry>();
            foreach (var item in entries)
                for (var c = 0; c < Math.Clamp(item.Copies, 0, 999); c++)
                    queue.Add(item);
            if (queue.Count == 0) return;

            using var doc = new PrintDocument();
            if (!string.IsNullOrWhiteSpace(printerName))
                doc.PrinterSettings.PrinterName = printerName;
            if (!doc.PrinterSettings.IsValid)
                throw new InvalidOperationException($"Windows printer '{printerName}' is not available or invalid.");

            var cols = Math.Clamp(settings.LabelsPerRow, 1, 4);
            var cellW = settings.GetWidthHundredthsInch();
            var colGap = PrinterPrintSettings.MmToHundredthsInch(Math.Clamp(settings.ColumnGapMm, 0m, 20m));
            var totalW = cols * cellW + (cols - 1) * colGap;
            var totalH = settings.GetHeightHundredthsInch();
            var offX = PrinterPrintSettings.MmToHundredthsInch(settings.OffsetXMm);
            var offY = PrinterPrintSettings.MmToHundredthsInch(settings.OffsetYMm);

            doc.DefaultPageSettings.PaperSize = new PaperSize($"Roll_{cols}x{settings.WidthMm:0}x{settings.HeightMm:0}", totalW, totalH);
            doc.DefaultPageSettings.Margins = new Margins(0, 0, 0, 0);

            var index = 0;
            doc.PrintPage += (_, e) =>
            {
                var g = e.Graphics!;
                g.SmoothingMode = SmoothingMode.None;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                for (var c = 0; c < cols && index < queue.Count; c++)
                {
                    var item = queue[index++];
                    var x = c * (cellW + colGap) + offX + 4;
                    var y = offY + 3;
                    DrawLabel(g, item.ProductName, item.Barcode, item.PriceMinor,
                        new RectangleF(x, y, Math.Max(40, cellW - 8), Math.Max(30, totalH - 6)),
                        sku: item.Sku,
                        storeName: settings.ShowStoreName ? storeName : null,
                        showPrice: settings.ShowPrice,
                        showSku: settings.ShowSku,
                        showBarcodeText: settings.ShowBarcodeText);
                }
                e.HasMorePages = index < queue.Count;
            };
            doc.Print();
        }, cancellationToken);

    /// <summary>
    /// Prints multiple products across paginated A4 or custom sticker sheets honoring margins, column/row gaps, and page size.
    /// </summary>
    public static Task PrintA4StickerSheetAsync(
        string printerName,
        IReadOnlyList<BatchLabelEntry> entries,
        BarcodeLabelSettings settings,
        string? storeName = null,
        CancellationToken cancellationToken = default) =>
        Task.Run(() =>
        {
            var queue = new List<BatchLabelEntry>();
            foreach (var item in entries)
            {
                for (var c = 0; c < Math.Clamp(item.Copies, 0, 999); c++)
                    queue.Add(item);
            }
            if (queue.Count == 0) return;

            using var doc = new PrintDocument();
            if (!string.IsNullOrWhiteSpace(printerName))
                doc.PrinterSettings.PrinterName = printerName;
            if (!doc.PrinterSettings.IsValid)
                throw new InvalidOperationException($"Windows printer '{printerName}' is not available or invalid.");

            doc.DefaultPageSettings.PaperSize = new PaperSize(
                $"Sheet_{settings.SheetWidthMm:0}x{settings.SheetHeightMm:0}",
                settings.GetSheetWidthHundredthsInch(),
                settings.GetSheetHeightHundredthsInch());
            doc.DefaultPageSettings.Margins = new Margins(
                PrinterPrintSettings.MmToHundredthsInch(Math.Clamp(settings.MarginLeftMm, 0m, 40m)),
                PrinterPrintSettings.MmToHundredthsInch(Math.Clamp(settings.MarginRightMm, 0m, 40m)),
                PrinterPrintSettings.MmToHundredthsInch(Math.Clamp(settings.MarginTopMm, 0m, 40m)),
                PrinterPrintSettings.MmToHundredthsInch(Math.Clamp(settings.MarginBottomMm, 0m, 40m)));

            var cols = Math.Clamp(settings.SheetColumns, 1, 8);
            var rows = Math.Clamp(settings.SheetRows, 1, 20);
            var colGap = (float)PrinterPrintSettings.MmToHundredthsInch(Math.Clamp(settings.ColumnGapMm, 0m, 20m));
            var rowGap = (float)PrinterPrintSettings.MmToHundredthsInch(Math.Clamp(settings.RowGapMm, 0m, 20m));
            var offX = (float)PrinterPrintSettings.MmToHundredthsInch(settings.OffsetXMm);
            var offY = (float)PrinterPrintSettings.MmToHundredthsInch(settings.OffsetYMm);
            var index = 0;

            doc.PrintPage += (_, e) =>
            {
                var g = e.Graphics!;
                g.SmoothingMode = SmoothingMode.None;
                var m = e.MarginBounds;
                var cellW = (m.Width - colGap * (cols - 1)) / cols;
                var cellH = (m.Height - rowGap * (rows - 1)) / rows;
                using var cutPen = settings.ShowCutGuides
                    ? new Pen(Color.FromArgb(220, 220, 226), 0.7f) { DashStyle = DashStyle.Dot }
                    : null;

                for (var r = 0; r < rows && index < queue.Count; r++)
                {
                    for (var c = 0; c < cols && index < queue.Count; c++)
                    {
                        var item = queue[index++];
                        var x = m.Left + offX + c * (cellW + colGap);
                        var y = m.Top + offY + r * (cellH + rowGap);
                        var cellRect = new RectangleF(x, y, cellW, cellH);
                        if (cutPen is not null)
                            g.DrawRectangle(cutPen, x, y, cellW, cellH);
                        DrawLabel(g, item.ProductName, item.Barcode, item.PriceMinor,
                            RectangleF.Inflate(cellRect, -5f, -3f),
                            sku: item.Sku,
                            storeName: settings.ShowStoreName ? storeName : null,
                            showPrice: settings.ShowPrice,
                            showSku: settings.ShowSku,
                            showBarcodeText: settings.ShowBarcodeText);
                    }
                }
                e.HasMorePages = index < queue.Count;
            };
            doc.Print();
        }, cancellationToken);
}
