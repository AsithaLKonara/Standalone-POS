using System.Drawing;
using System.Drawing.Printing;
using RetailPOS.Core.DTOs;
using RetailPOS.Core.Enums;
using RetailPOS.Core.Interfaces;
using RetailPOS.Core.ValueObjects;

namespace RetailPOS.Desktop.Hardware;

/// <summary>
/// Prints crisp thermal receipts through the Windows Print Spooler using GDI+ PrintDocument.
/// Supports Sinhala, Tamil, and English Unicode fonts on any USB/Bluetooth/LAN thermal printer
/// plus optional store logo bitmap rendering.
/// </summary>
public sealed class WindowsUnicodeReceiptPrinter : IReceiptPrinter
{
    private readonly string _printerName;
    private readonly string? _logoPath;

    public WindowsUnicodeReceiptPrinter(string printerName, string? logoPath = null)
    {
        _printerName = printerName;
        _logoPath = logoPath;
    }

    public Task PrintReceiptAsync(Receipt receipt, CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            using var doc = new PrintDocument();
            if (!string.IsNullOrWhiteSpace(_printerName))
                doc.PrinterSettings.PrinterName = _printerName;

            if (!doc.PrinterSettings.IsValid)
                throw new InvalidOperationException($"Windows printer '{_printerName}' is not available or invalid.");

            var paperWidthHundredths = receipt.PaperWidth == PaperWidth.Mm58 ? 228 : 315; // ~58mm or ~80mm
            doc.DefaultPageSettings.Margins = new Margins(6, 6, 8, 8);
            doc.DefaultPageSettings.PaperSize = new PaperSize("Thermal", paperWidthHundredths, 1200);

            doc.PrintPage += (_, e) => RenderReceiptPage(e, receipt, paperWidthHundredths - 12);
            doc.Print();
        }, cancellationToken);
    }

    public Task<bool> TestConnectionAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            if (string.IsNullOrWhiteSpace(_printerName))
                return false;

            var settings = new PrinterSettings { PrinterName = _printerName };
            return settings.IsValid;
        }, cancellationToken);
    }

    private void RenderReceiptPage(PrintPageEventArgs e, Receipt receipt, int printableWidth)
    {
        var g = e.Graphics!;
        float y = 8f;
        var brush = Brushes.Black;
        using var pen = new Pen(Color.Black, 1f) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash };

        using var titleFont = new Font("Nirmala UI", 11f, FontStyle.Bold);
        using var bodyFont = new Font("Nirmala UI", 8.5f, FontStyle.Regular);
        using var boldFont = new Font("Nirmala UI", 8.5f, FontStyle.Bold);
        using var totalFont = new Font("Nirmala UI", 10.5f, FontStyle.Bold);

        var center = new StringFormat { Alignment = StringAlignment.Center };
        var left = new StringFormat { Alignment = StringAlignment.Near };
        var right = new StringFormat { Alignment = StringAlignment.Far };

        // Optional store logo
        if (!string.IsNullOrWhiteSpace(_logoPath) && File.Exists(_logoPath))
        {
            try
            {
                using var img = Image.FromFile(_logoPath);
                const float maxLogoW = 90f;
                var scale = Math.Min(1f, maxLogoW / img.Width);
                var w = img.Width * scale;
                var h = img.Height * scale;
                g.DrawImage(img, (printableWidth - w) / 2f, y, w, h);
                y += h + 6f;
            }
            catch
            {
                // Ignore corrupt logo images so checkout printing never fails
            }
        }

        // Store header
        g.DrawString(receipt.StoreName, titleFont, brush, new RectangleF(0, y, printableWidth, 24), center);
        y += 22f;

        if (!string.IsNullOrWhiteSpace(receipt.StoreAddress))
        {
            g.DrawString(receipt.StoreAddress, bodyFont, brush, new RectangleF(0, y, printableWidth, 18), center);
            y += 16f;
        }
        if (!string.IsNullOrWhiteSpace(receipt.StorePhone))
        {
            g.DrawString(receipt.StorePhone, bodyFont, brush, new RectangleF(0, y, printableWidth, 18), center);
            y += 16f;
        }
        if (receipt.IsReprint)
        {
            g.DrawString("*** REPRINT ***", boldFont, brush, new RectangleF(0, y, printableWidth, 18), center);
            y += 16f;
        }

        g.DrawLine(pen, 0, y + 2, printableWidth, y + 2);
        y += 8f;

        g.DrawString($"Receipt: {receipt.ReceiptNumber}", bodyFont, brush, new RectangleF(0, y, printableWidth, 16), left);
        y += 15f;
        g.DrawString($"Date: {receipt.SaleTimeLocal:yyyy-MM-dd HH:mm}", bodyFont, brush, new RectangleF(0, y, printableWidth, 16), left);
        y += 15f;
        g.DrawString($"Cashier: {receipt.CashierName}", bodyFont, brush, new RectangleF(0, y, printableWidth, 16), left);
        y += 18f;

        g.DrawLine(pen, 0, y, printableWidth, y);
        y += 6f;

        // Line items (Unicode-safe for Sinhala / Tamil / English product names)
        foreach (var line in receipt.Lines)
        {
            g.DrawString(line.ProductName, bodyFont, brush, new RectangleF(0, y, printableWidth, 20), left);
            y += 16f;
            var qtyText = $"{Quantity.Format(line.QuantityMilli)} {line.UnitCode} x {Money.FromMinorUnits(line.UnitPriceMinor):N2}";
            g.DrawString(qtyText, bodyFont, brush, new RectangleF(6, y, printableWidth * 0.62f, 16), left);
            g.DrawString(Money.FromMinorUnits(line.LineTotalMinor).ToString("N2"), bodyFont, brush, new RectangleF(0, y, printableWidth, 16), right);
            y += 15f;

            if (line.DiscountMinor > 0)
            {
                g.DrawString("  Discount", bodyFont, brush, new RectangleF(6, y, printableWidth * 0.6f, 16), left);
                g.DrawString($"-{Money.FromMinorUnits(line.DiscountMinor):N2}", bodyFont, brush, new RectangleF(0, y, printableWidth, 16), right);
                y += 14f;
            }
        }

        g.DrawLine(pen, 0, y + 2, printableWidth, y + 2);
        y += 8f;

        DrawRow(g, "Subtotal", Money.FromMinorUnits(receipt.SubtotalMinor).ToString("N2"), bodyFont, brush, printableWidth, ref y, left, right);
        if (receipt.TotalDiscountMinor > 0)
            DrawRow(g, "Discounts", $"-{Money.FromMinorUnits(receipt.TotalDiscountMinor):N2}", bodyFont, brush, printableWidth, ref y, left, right);
        DrawRow(g, "TOTAL", Money.Format(receipt.TotalMinor), totalFont, brush, printableWidth, ref y, left, right, 22f);

        g.DrawLine(pen, 0, y + 2, printableWidth, y + 2);
        y += 8f;

        foreach (var p in receipt.Payments)
            DrawRow(g, p.Method.ToString(), Money.FromMinorUnits(p.AmountMinor).ToString("N2"), bodyFont, brush, printableWidth, ref y, left, right);
        if (receipt.ChangeMinor > 0)
            DrawRow(g, "Change", Money.FromMinorUnits(receipt.ChangeMinor).ToString("N2"), boldFont, brush, printableWidth, ref y, left, right);

        g.DrawLine(pen, 0, y + 2, printableWidth, y + 2);
        y += 10f;

        g.DrawString(receipt.FooterMessage, bodyFont, brush, new RectangleF(0, y, printableWidth, 24), center);
        e.HasMorePages = false;
    }

    private static void DrawRow(Graphics g, string label, string value, Font font, Brush brush, int width, ref float y, StringFormat left, StringFormat right, float rowHeight = 16f)
    {
        g.DrawString(label, font, brush, new RectangleF(0, y, width * 0.6f, rowHeight), left);
        g.DrawString(value, font, brush, new RectangleF(0, y, width, rowHeight), right);
        y += rowHeight;
    }
}
