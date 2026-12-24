using System.Drawing;
using System.Drawing.Printing;
using RetailPOS.Core.DTOs;
using RetailPOS.Core.Interfaces;
using RetailPOS.Core.ValueObjects;

namespace RetailPOS.Desktop.Components;

/// <summary>
/// Windows PrintDocument Unicode receipt printer — renders English, Sinhala, and Tamil
/// cleanly to any Windows USB / Bluetooth / LAN thermal printer with optional Tax Invoice header.
/// </summary>
public sealed class WindowsUnicodeReceiptPrinter : IReceiptPrinter
{
    private readonly string _printerName;
    private readonly string? _supplierTin;
    private readonly bool _isTaxInvoice;
    private readonly string? _taxInvoiceSerial;
    private readonly string? _buyerTin;

    public WindowsUnicodeReceiptPrinter(
        string printerName,
        string? supplierTin = null,
        bool isTaxInvoice = false,
        string? taxInvoiceSerial = null,
        string? buyerTin = null)
    {
        _printerName = printerName;
        _supplierTin = supplierTin;
        _isTaxInvoice = isTaxInvoice;
        _taxInvoiceSerial = taxInvoiceSerial;
        _buyerTin = buyerTin;
    }

    public Task PrintReceiptAsync(Receipt receipt, CancellationToken cancellationToken = default)
    {
        using var doc = new PrintDocument();
        if (!string.IsNullOrWhiteSpace(_printerName))
            doc.PrinterSettings.PrinterName = _printerName;

        doc.PrintPage += (_, e) =>
        {
            var g = e.Graphics!;
            var y = 8f;
            const float x = 6f;
            var width = receipt.PaperWidth == Core.Enums.PaperWidth.Mm58 ? 200f : 275f;
            using var titleFont = new Font("Segoe UI", 11f, FontStyle.Bold);
            using var bodyFont = new Font("Segoe UI", 8.5f, FontStyle.Regular);
            using var boldFont = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            using var pen = new Pen(Color.Black, 1f);

            if (_isTaxInvoice)
            {
                g.DrawString("TAX INVOICE", titleFont, Brushes.Black, x, y);
                y += 20;
            }
            g.DrawString(receipt.StoreName, titleFont, Brushes.Black, x, y);
            y += 20;

            if (!string.IsNullOrWhiteSpace(_supplierTin))
            {
                g.DrawString($"TIN: {_supplierTin}", bodyFont, Brushes.Black, x, y);
                y += 14;
            }
            if (!string.IsNullOrWhiteSpace(_taxInvoiceSerial))
            {
                g.DrawString($"Tax Serial: {_taxInvoiceSerial}", bodyFont, Brushes.Black, x, y);
                y += 14;
            }
            if (!string.IsNullOrWhiteSpace(_buyerTin))
            {
                g.DrawString($"Buyer TIN: {_buyerTin}", bodyFont, Brushes.Black, x, y);
                y += 14;
            }

            g.DrawString($"Receipt: {receipt.ReceiptNumber}", bodyFont, Brushes.Black, x, y); y += 14;
            g.DrawString($"Date: {receipt.SaleTimeLocal:yyyy-MM-dd HH:mm}", bodyFont, Brushes.Black, x, y); y += 14;
            g.DrawString($"Cashier: {receipt.CashierName}", bodyFont, Brushes.Black, x, y); y += 14;
            g.DrawLine(pen, x, y, x + width, y); y += 6;

            foreach (var line in receipt.Lines)
            {
                g.DrawString(line.ProductName, bodyFont, Brushes.Black, x, y); y += 13;
                g.DrawString($"{Quantity.Format(line.QuantityMilli)} {line.UnitCode} x {Money.FromMinorUnits(line.UnitPriceMinor):N2}", bodyFont, Brushes.Black, x + 6, y);
                var totalStr = Money.FromMinorUnits(line.LineTotalMinor).ToString("N2");
                var tw = g.MeasureString(totalStr, bodyFont).Width;
                g.DrawString(totalStr, bodyFont, Brushes.Black, x + width - tw, y);
                y += 15;
            }

            g.DrawLine(pen, x, y, x + width, y); y += 6;
            g.DrawString("TOTAL", boldFont, Brushes.Black, x, y);
            var grand = Money.Format(receipt.TotalMinor);
            g.DrawString(grand, boldFont, Brushes.Black, x + width - g.MeasureString(grand, boldFont).Width, y);
            y += 18;
            g.DrawString(receipt.FooterMessage, bodyFont, Brushes.Black, x, y);
        };

        doc.Print();
        return Task.CompletedTask;
    }

    public Task<bool> TestConnectionAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_printerName)) return Task.FromResult(false);
        return Task.FromResult(PrinterSettings.InstalledPrinters.Cast<string>()
            .Any(p => string.Equals(p, _printerName, StringComparison.OrdinalIgnoreCase)));
    }
}

/// <summary>
/// Secondary-monitor Dual-Screen Customer Display (zero extra hardware cost via HDMI/VGA).
/// </summary>
public sealed class CustomerDisplayForm : Form
{
    private readonly Label _storeLbl;
    private readonly Label _lastItemLbl;
    private readonly Label _totalLbl;
    private readonly Label _savingsLbl;

    public CustomerDisplayForm(string storeName = "XONIT Supermarket")
    {
        Text = "XONIT Customer Display";
        XonitTheme.ApplyAppIcon(this);
        BackColor = XonitTheme.DarkNavy;
        ForeColor = Color.White;
        FormBorderStyle = FormBorderStyle.None;
        Size = new Size(800, 480);
        StartPosition = FormStartPosition.Manual;

        _storeLbl = new Label { Text = storeName, Font = new Font("Segoe UI", 24f, FontStyle.Bold), ForeColor = Color.White, Location = new Point(40, 36), AutoSize = true };
        _lastItemLbl = new Label { Text = "Welcome!", Font = new Font("Segoe UI", 28f, FontStyle.Regular), ForeColor = Color.FromArgb(212, 212, 216), Location = new Point(40, 140), Size = new Size(720, 90) };
        _totalLbl = new Label { Text = "TOTAL: Rs. 0.00", Font = new Font("Segoe UI", 42f, FontStyle.Bold), ForeColor = ColorTranslator.FromHtml("#4ADE80"), Location = new Point(40, 260), AutoSize = true };
        _savingsLbl = new Label { Text = string.Empty, Font = new Font("Segoe UI", 18f, FontStyle.Bold), ForeColor = ColorTranslator.FromHtml("#FBBF24"), Location = new Point(40, 350), AutoSize = true };

        Controls.AddRange(new Control[] { _storeLbl, _lastItemLbl, _totalLbl, _savingsLbl });
    }

    public void UpdateDisplay(string lastItemText, long totalMinor, long savingsMinor)
    {
        _lastItemLbl.Text = lastItemText;
        _totalLbl.Text = $"TOTAL: {Money.Format(totalMinor)}";
        _savingsLbl.Text = savingsMinor > 0 ? $"You saved {Money.Format(savingsMinor)} today!" : string.Empty;
    }

    public void MoveToSecondaryScreenIfAvailable()
    {
        var secondary = Screen.AllScreens.FirstOrDefault(s => !s.Primary);
        if (secondary is not null)
        {
            Location = secondary.Bounds.Location;
            Size = secondary.Bounds.Size;
        }
    }
}
