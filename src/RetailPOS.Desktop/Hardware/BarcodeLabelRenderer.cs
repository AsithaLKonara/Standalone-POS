using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using RetailPOS.Core.ValueObjects;

namespace RetailPOS.Desktop.Hardware;

/// <summary>
/// Renders and prints crisp graphical EAN-13 barcode labels for items without manufacturer barcodes.
/// </summary>
public static class BarcodeLabelRenderer
{
    public static Bitmap RenderLabelBitmap(string productName, string barcode, long priceMinor, int widthPx = 420, int heightPx = 220)
    {
        var bmp = new Bitmap(widthPx, heightPx);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.None;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        g.Clear(Color.White);

        DrawLabel(g, productName, barcode, priceMinor, new RectangleF(10, 8, widthPx - 20, heightPx - 16));
        return bmp;
    }

    public static void DrawLabel(Graphics g, string productName, string barcode, long priceMinor, RectangleF bounds)
    {
        using var black = new SolidBrush(Color.Black);
        using var borderPen = new Pen(Color.FromArgb(220, 220, 225), 1f);
        using var nameFont = new Font("Segoe UI", 10.5f, FontStyle.Bold);
        using var priceFont = new Font("Segoe UI", 12f, FontStyle.Bold);
        using var codeFont = new Font("Consolas", 10f, FontStyle.Bold);
        using var center = new StringFormat { Alignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter };

        var y = bounds.Top;
        var nameRect = new RectangleF(bounds.Left, y, bounds.Width, 28f);
        g.DrawString(productName, nameFont, black, nameRect, center);
        y += 28f;

        var priceRect = new RectangleF(bounds.Left, y, bounds.Width, 24f);
        g.DrawString(Money.Format(priceMinor), priceFont, black, priceRect, center);
        y += 28f;

        var barTop = y;
        var barHeight = Math.Max(48f, bounds.Bottom - y - 24f);

        if (InternalBarcodeGenerator.IsValidEan13(barcode))
        {
            var modules = InternalBarcodeGenerator.EncodeEan13Modules(barcode);
            var quietModules = 18; // left + right quiet zone
            var totalModules = modules.Length + quietModules;
            var modW = bounds.Width / totalModules;
            var startX = bounds.Left + (quietModules / 2f) * modW;

            for (var i = 0; i < modules.Length; i++)
            {
                if (!modules[i]) continue;
                var isGuard = i < 3 || (i >= 45 && i < 50) || i >= 92;
                var h = isGuard ? barHeight + 6f : barHeight;
                g.FillRectangle(black, startX + i * modW, barTop, Math.Max(1f, modW + 0.05f), h);
            }
        }
        else
        {
            // Fallback clean human-readable box for non-EAN13 codes (SKU / custom)
            var boxRect = new RectangleF(bounds.Left + 24f, barTop + 8f, bounds.Width - 48f, barHeight - 16f);
            g.DrawRectangle(borderPen, boxRect.X, boxRect.Y, boxRect.Width, boxRect.Height);
            g.DrawString(barcode, priceFont, black, boxRect, new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center });
        }

        var codeRect = new RectangleF(bounds.Left, barTop + barHeight + 4f, bounds.Width, 20f);
        g.DrawString(barcode, codeFont, black, codeRect, center);
    }

    public static void SaveLabelPng(string filePath, string productName, string barcode, long priceMinor)
    {
        using var bmp = RenderLabelBitmap(productName, barcode, priceMinor, 560, 290);
        bmp.Save(filePath, ImageFormat.Png);
    }

    public static Task PrintWindowsLabelAsync(string printerName, string productName, string barcode, long priceMinor, int copies = 1, CancellationToken cancellationToken = default) =>
        Task.Run(() =>
        {
            using var doc = new PrintDocument();
            if (!string.IsNullOrWhiteSpace(printerName))
                doc.PrinterSettings.PrinterName = printerName;
            if (!doc.PrinterSettings.IsValid)
                throw new InvalidOperationException($"Windows printer '{printerName}' is not available or invalid.");

            doc.PrinterSettings.Copies = (short)Math.Clamp(copies, 1, 100);
            doc.DefaultPageSettings.PaperSize = new PaperSize("Label50x25", 197, 98); // ~50mm x 25mm
            doc.DefaultPageSettings.Margins = new Margins(4, 4, 4, 4);
            doc.PrintPage += (_, e) =>
            {
                DrawLabel(e.Graphics!, productName, barcode, priceMinor, new RectangleF(0, 0, e.MarginBounds.Width, e.MarginBounds.Height));
                e.HasMorePages = false;
            };
            doc.Print();
        }, cancellationToken);
}
