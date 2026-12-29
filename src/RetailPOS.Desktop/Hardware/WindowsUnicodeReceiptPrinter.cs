using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Printing;
using System.Net;
using System.Text;
using RetailPOS.Core.DTOs;
using RetailPOS.Core.Enums;
using RetailPOS.Core.Interfaces;
using RetailPOS.Core.ValueObjects;

namespace RetailPOS.Desktop.Hardware;

/// <summary>
/// Comprehensive enterprise bill printer & preview renderer using Windows GDI+ PrintDocument.
/// Supports uploaded business logo, English/Sinhala/Tamil Unicode (Nirmala UI), TAX INVOICE header,
/// full business details (tagline, address, phone, email, website, BRN, TIN), itemized lines,
/// savings callout, VAT breakdown, tenders, change due, return policy, and HTML/PDF export.
/// </summary>
public sealed class WindowsUnicodeReceiptPrinter : IReceiptPrinter
{
    private readonly string _printerName;
    private readonly string? _logoPath;
    private readonly PrinterPrintSettings? _printSettings;

    public WindowsUnicodeReceiptPrinter(string printerName, string? logoPath = null, PrinterPrintSettings? printSettings = null)
    {
        _printerName = printerName;
        _logoPath = logoPath;
        _printSettings = printSettings;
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

            var cfg = _printSettings ?? PrinterPrintSettings.DefaultFor(receipt.PaperWidth);
            doc.PrinterSettings.Copies = (short)cfg.GetEffectiveCopies();
            doc.DefaultPageSettings.Landscape = cfg.Landscape;

            var paperWidthHundredths = cfg.GetPaperWidthHundredthsInch();
            var mLeft = cfg.GetMarginLeftHundredthsInch();
            var mRight = cfg.GetMarginRightHundredthsInch();
            var mTop = cfg.GetMarginTopHundredthsInch();
            var mBottom = cfg.GetMarginBottomHundredthsInch();
            var printableWidth = cfg.GetPrintableWidthHundredthsInch();
            var fontScale = cfg.GetEffectiveFontScale();
            var offsetX = cfg.GetOffsetXHundredthsInch();
            var bottomFeed = cfg.GetBottomFeedHundredthsInch();

            var measured = MeasureReceiptHeight(receipt, printableWidth, _logoPath, fontScale);
            var paperHeightHundredths = cfg.AutoHeight
                ? Math.Max(220, (int)Math.Ceiling(measured) + mTop + mBottom + bottomFeed + 12)
                : cfg.GetFixedPaperHeightHundredthsInch();

            doc.DefaultPageSettings.Margins = new Margins(mLeft, mRight, mTop, mBottom);
            doc.DefaultPageSettings.PaperSize = new PaperSize(cfg.PaperPreset, paperWidthHundredths, paperHeightHundredths);
            doc.PrintPage += (_, e) =>
            {
                var startX = Math.Max(0f, offsetX);
                RenderReceipt(e.Graphics!, receipt, printableWidth, startX, 0f, _logoPath, dryRun: false, fontScale: fontScale);
                e.HasMorePages = false;
            };
            doc.Print();
        }, cancellationToken);
    }

    public Task<bool> TestConnectionAsync(CancellationToken cancellationToken = default) =>
        Task.Run(() =>
        {
            if (string.IsNullOrWhiteSpace(_printerName)) return false;
            return new PrinterSettings { PrinterName = _printerName }.IsValid;
        }, cancellationToken);

    /// <summary>
    /// Renders an exact graphical bitmap preview of the bill for ReceiptPreviewDialog.
    /// </summary>
    public static Bitmap RenderPreviewBitmap(Receipt receipt, int paperWidthPx = 380, string? fallbackLogoPath = null, PrinterPrintSettings? printSettings = null)
    {
        var cfg = printSettings ?? PrinterPrintSettings.DefaultFor(receipt.PaperWidth);
        var pxPerMm = paperWidthPx / (float)Math.Max(30m, cfg.PaperWidthMm);
        var padLeft = Math.Max(4f, (float)cfg.MarginLeftMm * pxPerMm);
        var padRight = Math.Max(4f, (float)cfg.MarginRightMm * pxPerMm);
        var padTop = Math.Max(4f, (float)cfg.MarginTopMm * pxPerMm);
        var padBottom = Math.Max(8f, (float)(cfg.MarginBottomMm + cfg.BottomFeedMm) * pxPerMm);
        var maxInner = Math.Max(140f, paperWidthPx - padLeft - padRight);
        var innerW = cfg.PrintableWidthMm > 0m ? Math.Min(maxInner, (float)cfg.PrintableWidthMm * pxPerMm) : maxInner;
        var startX = Math.Max(0f, padLeft + (float)cfg.OffsetXMm * pxPerMm);
        var fontScale = cfg.GetEffectiveFontScale();

        var contentH = MeasureReceiptHeight(receipt, innerW, fallbackLogoPath, fontScale);
        var totalH = Math.Max(280, (int)Math.Ceiling(contentH + padTop + padBottom));

        var bmp = new Bitmap(paperWidthPx, totalH);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        g.Clear(Color.White);

        RenderReceipt(g, receipt, innerW, startX, padTop, fallbackLogoPath, dryRun: false, fontScale: fontScale);
        return bmp;
    }

    private static float MeasureReceiptHeight(Receipt receipt, float width, string? fallbackLogoPath = null, float fontScale = 1.0f)
    {
        using var tempBmp = new Bitmap(1, 1);
        using var g = Graphics.FromImage(tempBmp);
        return RenderReceipt(g, receipt, width, 0f, 0f, fallbackLogoPath, dryRun: true, fontScale: fontScale);
    }

    private static float RenderReceipt(Graphics g, Receipt receipt, float width, float startX, float startY, string? fallbackLogoPath, bool dryRun = false, float fontScale = 1.0f)
    {
        float y = startY;
        var is58 = receipt.PaperWidth == PaperWidth.Mm58 || width < 245;
        using var brush = new SolidBrush(Color.FromArgb(20, 20, 24));
        using var mutedBrush = new SolidBrush(Color.FromArgb(82, 82, 91));
        using var dashPen = new Pen(Color.FromArgb(140, 140, 148), 1f) { DashStyle = DashStyle.Dash };
        using var solidPen = new Pen(Color.FromArgb(24, 24, 27), 1.4f);

        using var taxBadgeFont = new Font("Nirmala UI", (is58 ? 8.5f : 9.5f) * fontScale, FontStyle.Bold);
        using var titleFont = new Font("Nirmala UI", (is58 ? 11f : 13.5f) * fontScale, FontStyle.Bold);
        using var subFont = new Font("Nirmala UI", (is58 ? 7.5f : 8.5f) * fontScale, FontStyle.Italic);
        using var bodyFont = new Font("Nirmala UI", (is58 ? 7.5f : 8.5f) * fontScale, FontStyle.Regular);
        using var boldFont = new Font("Nirmala UI", (is58 ? 7.5f : 8.5f) * fontScale, FontStyle.Bold);
        using var smallFont = new Font("Nirmala UI", (is58 ? 6.75f : 7.5f) * fontScale, FontStyle.Regular);
        using var totalFont = new Font("Nirmala UI", (is58 ? 10.5f : 12.5f) * fontScale, FontStyle.Bold);

        using var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        using var left = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Near };
        using var right = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Near };

        // 1. Uploaded Business Logo (or fallback app logo)
        var effectiveLogo = !string.IsNullOrWhiteSpace(receipt.LogoPath) && File.Exists(receipt.LogoPath)
            ? receipt.LogoPath
            : (!string.IsNullOrWhiteSpace(fallbackLogoPath) && File.Exists(fallbackLogoPath) ? fallbackLogoPath : null);

        if (effectiveLogo is not null)
        {
            try
            {
                using var img = LoadImageWithoutLock(effectiveLogo);
                var maxW = Math.Min(is58 ? 84f : 112f, width * 0.45f);
                var maxH = is58 ? 64f : 84f;
                var scale = Math.Min(1f, Math.Min(maxW / img.Width, maxH / img.Height));
                var w = img.Width * scale;
                var h = img.Height * scale;
                if (!dryRun)
                    g.DrawImage(img, startX + (width - w) / 2f, y, w, h);
                y += h + 8f;
            }
            catch { }
        }

        // 2. TAX INVOICE banner
        if (receipt.IsTaxInvoice)
        {
            var badgeRect = new RectangleF(startX + width * 0.22f, y, width * 0.56f, 20f);
            if (!dryRun)
            {
                g.FillRectangle(Brushes.Black, badgeRect);
                g.DrawString("TAX INVOICE", taxBadgeFont, Brushes.White, badgeRect, center);
            }
            y += 24f;
        }

        // 3. Business Identity Header
        DrawWrappedCenter(g, receipt.StoreName.ToUpperInvariant(), titleFont, brush, startX, width, ref y, dryRun);
        if (!string.IsNullOrWhiteSpace(receipt.StoreTagline))
            DrawWrappedCenter(g, receipt.StoreTagline, subFont, mutedBrush, startX, width, ref y, dryRun);

        if (!string.IsNullOrWhiteSpace(receipt.StoreAddress))
        {
            foreach (var addrLine in receipt.StoreAddress.Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries))
                DrawWrappedCenter(g, addrLine.Trim(), bodyFont, mutedBrush, startX, width, ref y, dryRun);
        }

        if (!string.IsNullOrWhiteSpace(receipt.StorePhone))
            DrawWrappedCenter(g, $"Tel: {receipt.StorePhone.Trim()}", bodyFont, brush, startX, width, ref y, dryRun);

        var webParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(receipt.StoreEmail)) webParts.Add(receipt.StoreEmail.Trim());
        if (!string.IsNullOrWhiteSpace(receipt.StoreWebsite)) webParts.Add(receipt.StoreWebsite.Trim());
        if (webParts.Count > 0)
            DrawWrappedCenter(g, string.Join("  |  ", webParts), smallFont, mutedBrush, startX, width, ref y, dryRun);

        var taxParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(receipt.StoreRegistrationNo)) taxParts.Add($"BRN: {receipt.StoreRegistrationNo.Trim()}");
        if (!string.IsNullOrWhiteSpace(receipt.StoreTin)) taxParts.Add($"TIN: {receipt.StoreTin.Trim()}");
        if (taxParts.Count > 0)
            DrawWrappedCenter(g, string.Join("   ·   ", taxParts), boldFont, brush, startX, width, ref y, dryRun);

        if (receipt.IsReprint)
        {
            y += 2f;
            DrawWrappedCenter(g, "*** REPRINT COPY ***", boldFont, brush, startX, width, ref y, dryRun);
        }

        y += 6f;
        if (!dryRun) g.DrawLine(solidPen, startX, y, startX + width, y);
        y += 7f;

        // 4. Bill Metadata
        DrawPair(g, $"Bill #: {receipt.ReceiptNumber}", $"POS: {receipt.TerminalId}", boldFont, brush, startX, width, ref y, left, right, dryRun);
        if (!string.IsNullOrWhiteSpace(receipt.TaxInvoiceSerial))
            DrawWrappedLeft(g, $"Tax Serial: {receipt.TaxInvoiceSerial}", bodyFont, brush, startX, width, ref y, dryRun);
        DrawWrappedLeft(g, $"Date: {receipt.SaleTimeLocal:yyyy-MM-dd  HH:mm:ss}", bodyFont, brush, startX, width, ref y, dryRun);
        DrawWrappedLeft(g, $"Cashier: {receipt.CashierName}", bodyFont, brush, startX, width, ref y, dryRun);

        if (!string.IsNullOrWhiteSpace(receipt.CustomerName))
        {
            DrawWrappedLeft(g, $"Customer: {receipt.CustomerName}", boldFont, brush, startX, width, ref y, dryRun);
            if (!string.IsNullOrWhiteSpace(receipt.CustomerPhone))
                DrawWrappedLeft(g, $"Phone: {receipt.CustomerPhone}", smallFont, mutedBrush, startX, width, ref y, dryRun);
            if (!string.IsNullOrWhiteSpace(receipt.CustomerTin))
                DrawWrappedLeft(g, $"Buyer TIN: {receipt.CustomerTin}", smallFont, mutedBrush, startX, width, ref y, dryRun);
        }

        // 5. Items Table Header
        y += 4f;
        if (!dryRun) g.DrawLine(dashPen, startX, y, startX + width, y);
        y += 5f;
        DrawPair(g, "ITEM / QTY × PRICE", "AMOUNT", boldFont, mutedBrush, startX, width, ref y, left, right, dryRun);
        y += 2f;
        if (!dryRun) g.DrawLine(dashPen, startX, y, startX + width, y);
        y += 6f;

        // 6. Line Items
        long totalQtyMilli = 0;
        for (var i = 0; i < receipt.Lines.Count; i++)
        {
            var line = receipt.Lines[i];
            totalQtyMilli += line.QuantityMilli;
            var title = !string.IsNullOrWhiteSpace(line.Sku) && !is58
                ? $"{i + 1}. {line.ProductName}  [{line.Sku}]"
                : $"{i + 1}. {line.ProductName}";
            DrawWrappedLeft(g, title, boldFont, brush, startX, width, ref y, dryRun);

            var qtyPrice = $"   {Quantity.Format(line.QuantityMilli)} {line.UnitCode} × {Money.FromMinorUnits(line.UnitPriceMinor):N2}";
            var amount = Money.FromMinorUnits(line.LineTotalMinor).ToString("N2");
            DrawPair(g, qtyPrice, amount, bodyFont, brush, startX, width, ref y, left, right, dryRun);

            if (line.DiscountMinor > 0)
                DrawPair(g, "   Item Discount", $"-{Money.FromMinorUnits(line.DiscountMinor):N2}", smallFont, mutedBrush, startX, width, ref y, left, right, dryRun);

            y += 2f;
        }

        // 7. Totals Summary
        y += 2f;
        if (!dryRun) g.DrawLine(dashPen, startX, y, startX + width, y);
        y += 6f;
        DrawWrappedLeft(g, $"Items: {receipt.Lines.Count}   ·   Total Qty: {Quantity.Format(totalQtyMilli)}", smallFont, mutedBrush, startX, width, ref y, dryRun);
        DrawPair(g, "Subtotal", Money.FromMinorUnits(receipt.SubtotalMinor).ToString("N2"), bodyFont, brush, startX, width, ref y, left, right, dryRun);
        if (receipt.TotalDiscountMinor > 0)
            DrawPair(g, receipt.DiscountDisplayLabel, $"-{Money.FromMinorUnits(receipt.TotalDiscountMinor):N2}", boldFont, brush, startX, width, ref y, left, right, dryRun);
        if (receipt.TaxTotalMinor > 0)
            DrawPair(g, "VAT / Tax (Incl.)", Money.FromMinorUnits(receipt.TaxTotalMinor).ToString("N2"), bodyFont, mutedBrush, startX, width, ref y, left, right, dryRun);
        if (receipt.CardSurchargeMinor > 0)
            DrawPair(g, "Card Fee / Surcharge", $"+{Money.FromMinorUnits(receipt.CardSurchargeMinor):N2}", bodyFont, brush, startX, width, ref y, left, right, dryRun);

        y += 4f;
        if (!dryRun) g.DrawLine(solidPen, startX, y, startX + width, y);
        y += 6f;
        DrawPair(g, "GRAND TOTAL", Money.Format(receipt.TotalMinor), totalFont, brush, startX, width, ref y, left, right, dryRun, 24f);
        if (!dryRun) g.DrawLine(solidPen, startX, y + 2, startX + width, y + 2);
        y += 9f;

        // 8. Payment Breakdown
        foreach (var p in receipt.Payments)
        {
            var label = string.IsNullOrWhiteSpace(p.Reference) ? p.Method.ToString() : $"{p.Method} ({p.Reference})";
            DrawPair(g, label, Money.FromMinorUnits(p.AmountMinor).ToString("N2"), bodyFont, brush, startX, width, ref y, left, right, dryRun);
        }
        DrawPair(g, "Total Paid", Money.FromMinorUnits(receipt.PaidMinor).ToString("N2"), boldFont, brush, startX, width, ref y, left, right, dryRun);
        if (receipt.ChangeMinor > 0)
            DrawPair(g, "CHANGE DUE", Money.Format(receipt.ChangeMinor), boldFont, brush, startX, width, ref y, left, right, dryRun);

        // 9. Savings Highlight Box
        if (receipt.TotalDiscountMinor > 0)
        {
            y += 6f;
            var saveRect = new RectangleF(startX + 4, y, width - 8, 24f);
            if (!dryRun)
            {
                using var saveBg = new SolidBrush(Color.FromArgb(240, 240, 242));
                using var savePen = new Pen(Color.FromArgb(24, 24, 27), 1f) { DashStyle = DashStyle.Dot };
                g.FillRectangle(saveBg, saveRect);
                g.DrawRectangle(savePen, saveRect.X, saveRect.Y, saveRect.Width, saveRect.Height);
                g.DrawString($"★  YOU SAVED {Money.Format(receipt.TotalDiscountMinor)}  ★", boldFont, brush, saveRect, center);
            }
            y += 28f;
        }

        // 10. Footer & Return Policy
        y += 6f;
        if (!dryRun) g.DrawLine(dashPen, startX, y, startX + width, y);
        y += 8f;

        if (!string.IsNullOrWhiteSpace(receipt.FooterMessage))
        {
            foreach (var fLine in receipt.FooterMessage.Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries))
                DrawWrappedCenter(g, fLine.Trim(), boldFont, brush, startX, width, ref y, dryRun);
        }
        if (!string.IsNullOrWhiteSpace(receipt.ReturnPolicy))
            DrawWrappedCenter(g, receipt.ReturnPolicy.Trim(), smallFont, mutedBrush, startX, width, ref y, dryRun);

        y += 4f;
        DrawWrappedCenter(g, "Powered by XONIT Retail POS", smallFont, mutedBrush, startX, width, ref y, dryRun);
        return y;
    }

    /// <summary>
    /// Generates an offline print-ready HTML/PDF bill with embedded base64 logo and full business details.
    /// </summary>
    public static string BuildHtmlBill(Receipt receipt)
    {
        var sb = new StringBuilder();
        var maxWidthPx = receipt.PaperWidth == PaperWidth.Mm58 ? 290 : 380;

        string? logoDataUri = null;
        if (!string.IsNullOrWhiteSpace(receipt.LogoPath) && File.Exists(receipt.LogoPath))
        {
            try
            {
                var ext = Path.GetExtension(receipt.LogoPath).ToLowerInvariant();
                var mime = ext switch { ".png" => "image/png", ".jpg" or ".jpeg" => "image/jpeg", ".bmp" => "image/bmp", _ => "image/png" };
                var b64 = Convert.ToBase64String(File.ReadAllBytes(receipt.LogoPath));
                logoDataUri = $"data:{mime};base64,{b64}";
            }
            catch { }
        }

        sb.AppendLine("<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"/>");
        sb.AppendLine($"<title>Bill {Enc(receipt.ReceiptNumber)} - {Enc(receipt.StoreName)}</title>");
        sb.AppendLine("<style>body{font-family:'Nirmala UI','Segoe UI',Arial,sans-serif;background:#f4f4f5;margin:16px;color:#18181b;}");
        sb.AppendLine($".bill{{max-width:{maxWidthPx}px;margin:0 auto;background:#fff;padding:20px;border:1px solid #d4d4d8;}}");
        sb.AppendLine(".c{text-align:center;}.r{text-align:right;}.b{font-weight:700;}.muted{color:#52525b;font-size:11px;}");
        sb.AppendLine(".badge{display:inline-block;background:#18181b;color:#fff;padding:3px 12px;font-weight:700;font-size:11px;letter-spacing:.08em;margin-bottom:6px;}");
        sb.AppendLine("hr{border:0;border-top:1px dashed #a1a1aa;margin:10px 0;}hr.solid{border-top:2px solid #18181b;}");
        sb.AppendLine("table{width:100%;border-collapse:collapse;font-size:12px;}td{padding:3px 0;vertical-align:top;}");
        sb.AppendLine(".save{background:#f4f4f5;border:1px dashed #18181b;padding:6px;text-align:center;font-weight:700;margin-top:8px;font-size:12px;}");
        sb.AppendLine("@media print{body{background:#fff;margin:0;}.bill{border:none;max-width:none;padding:4px;}}</style></head><body><div class=\"bill\">");

        sb.AppendLine("<div class=\"c\">");
        if (logoDataUri is not null)
            sb.AppendLine($"<img src=\"{logoDataUri}\" style=\"max-width:120px;max-height:84px;margin-bottom:6px;\" alt=\"Logo\"/><br/>");
        if (receipt.IsTaxInvoice)
            sb.AppendLine("<div class=\"badge\">TAX INVOICE</div><br/>");
        sb.AppendLine($"<div style=\"font-size:18px;font-weight:800;\">{Enc(receipt.StoreName.ToUpperInvariant())}</div>");
        if (!string.IsNullOrWhiteSpace(receipt.StoreTagline))
            sb.AppendLine($"<div style=\"font-style:italic;font-size:11px;color:#52525b;\">{Enc(receipt.StoreTagline)}</div>");
        if (!string.IsNullOrWhiteSpace(receipt.StoreAddress))
            sb.AppendLine($"<div class=\"muted\">{Enc(receipt.StoreAddress).Replace("\n", "<br/>")}</div>");
        if (!string.IsNullOrWhiteSpace(receipt.StorePhone))
            sb.AppendLine($"<div style=\"font-size:12px;\">Tel: {Enc(receipt.StorePhone)}</div>");
        var web = string.Join(" | ", new[] { receipt.StoreEmail, receipt.StoreWebsite }.Where(s => !string.IsNullOrWhiteSpace(s)));
        if (!string.IsNullOrEmpty(web))
            sb.AppendLine($"<div class=\"muted\">{Enc(web)}</div>");
        var tax = string.Join(" &nbsp;·&nbsp; ", new[]
        {
            !string.IsNullOrWhiteSpace(receipt.StoreRegistrationNo) ? $"BRN: {Enc(receipt.StoreRegistrationNo)}" : null,
            !string.IsNullOrWhiteSpace(receipt.StoreTin) ? $"TIN: {Enc(receipt.StoreTin)}" : null
        }.Where(s => s is not null));
        if (!string.IsNullOrEmpty(tax))
            sb.AppendLine($"<div class=\"b\" style=\"font-size:11px;margin-top:3px;\">{tax}</div>");
        if (receipt.IsReprint)
            sb.AppendLine("<div class=\"b\" style=\"margin-top:4px;\">*** REPRINT COPY ***</div>");
        sb.AppendLine("</div><hr class=\"solid\"/>");

        sb.AppendLine($"<table><tr><td class=\"b\">Bill #: {Enc(receipt.ReceiptNumber)}</td><td class=\"r b\">POS: {Enc(receipt.TerminalId)}</td></tr>");
        sb.AppendLine($"<tr><td colspan=\"2\">Date: {receipt.SaleTimeLocal:yyyy-MM-dd HH:mm:ss}</td></tr>");
        sb.AppendLine($"<tr><td colspan=\"2\">Cashier: {Enc(receipt.CashierName)}</td></tr>");
        if (!string.IsNullOrWhiteSpace(receipt.CustomerName))
            sb.AppendLine($"<tr><td colspan=\"2\" class=\"b\">Customer: {Enc(receipt.CustomerName)} {(string.IsNullOrWhiteSpace(receipt.CustomerPhone) ? "" : $"({Enc(receipt.CustomerPhone)})")}</td></tr>");
        if (!string.IsNullOrWhiteSpace(receipt.CustomerTin))
            sb.AppendLine($"<tr><td colspan=\"2\" class=\"muted\">Buyer TIN: {Enc(receipt.CustomerTin)}</td></tr>");
        sb.AppendLine("</table><hr/><table><tr><td class=\"b muted\">ITEM / QTY × PRICE</td><td class=\"r b muted\">AMOUNT</td></tr>");

        long totalQtyMilli = 0;
        for (var i = 0; i < receipt.Lines.Count; i++)
        {
            var l = receipt.Lines[i];
            totalQtyMilli += l.QuantityMilli;
            sb.AppendLine($"<tr><td colspan=\"2\" class=\"b\">{i + 1}. {Enc(l.ProductName)}{(string.IsNullOrWhiteSpace(l.Sku) ? "" : $" <span class=\"muted\">[{Enc(l.Sku)}]</span>")}</td></tr>");
            sb.AppendLine($"<tr><td class=\"muted\" style=\"padding-left:10px;\">{Quantity.Format(l.QuantityMilli)} {Enc(l.UnitCode)} × {Money.FromMinorUnits(l.UnitPriceMinor):N2}</td><td class=\"r\">{Money.FromMinorUnits(l.LineTotalMinor):N2}</td></tr>");
            if (l.DiscountMinor > 0)
                sb.AppendLine($"<tr><td class=\"muted\" style=\"padding-left:10px;\">Item Discount</td><td class=\"r muted\">-{Money.FromMinorUnits(l.DiscountMinor):N2}</td></tr>");
        }
        sb.AppendLine("</table><hr/><table>");
        sb.AppendLine($"<tr><td class=\"muted\" colspan=\"2\">Items: {receipt.Lines.Count} &nbsp;·&nbsp; Total Qty: {Quantity.Format(totalQtyMilli)}</td></tr>");
        sb.AppendLine($"<tr><td>Subtotal</td><td class=\"r\">{Money.FromMinorUnits(receipt.SubtotalMinor):N2}</td></tr>");
        if (receipt.TotalDiscountMinor > 0)
            sb.AppendLine($"<tr><td class=\"b\">{Enc(receipt.DiscountDisplayLabel)}</td><td class=\"r b\">-{Money.FromMinorUnits(receipt.TotalDiscountMinor):N2}</td></tr>");
        if (receipt.TaxTotalMinor > 0)
            sb.AppendLine($"<tr><td>VAT / Tax (Incl.)</td><td class=\"r\">{Money.FromMinorUnits(receipt.TaxTotalMinor):N2}</td></tr>");
        if (receipt.CardSurchargeMinor > 0)
            sb.AppendLine($"<tr><td>Card Fee / Surcharge</td><td class=\"r\">+{Money.FromMinorUnits(receipt.CardSurchargeMinor):N2}</td></tr>");
        sb.AppendLine($"</table><hr class=\"solid\"/><table><tr><td class=\"b\" style=\"font-size:16px;\">GRAND TOTAL</td><td class=\"r b\" style=\"font-size:16px;\">{Enc(Money.Format(receipt.TotalMinor))}</td></tr></table><hr class=\"solid\"/><table>");

        foreach (var p in receipt.Payments)
            sb.AppendLine($"<tr><td>{Enc(p.Method.ToString())}{(string.IsNullOrWhiteSpace(p.Reference) ? "" : $" ({Enc(p.Reference)})")}</td><td class=\"r\">{Money.FromMinorUnits(p.AmountMinor):N2}</td></tr>");
        sb.AppendLine($"<tr><td class=\"b\">Total Paid</td><td class=\"r b\">{Money.FromMinorUnits(receipt.PaidMinor):N2}</td></tr>");
        if (receipt.ChangeMinor > 0)
            sb.AppendLine($"<tr><td class=\"b\">CHANGE DUE</td><td class=\"r b\">{Enc(Money.Format(receipt.ChangeMinor))}</td></tr>");
        sb.AppendLine("</table>");

        if (receipt.TotalDiscountMinor > 0)
            sb.AppendLine($"<div class=\"save\">★ YOU SAVED {Enc(Money.Format(receipt.TotalDiscountMinor))} ★</div>");

        sb.AppendLine("<hr/><div class=\"c\">");
        sb.AppendLine($"<div class=\"b\" style=\"font-size:12px;\">{Enc(receipt.FooterMessage).Replace("\n", "<br/>")}</div>");
        if (!string.IsNullOrWhiteSpace(receipt.ReturnPolicy))
            sb.AppendLine($"<div class=\"muted\" style=\"margin-top:4px;\">{Enc(receipt.ReturnPolicy)}</div>");
        sb.AppendLine("<div class=\"muted\" style=\"margin-top:6px;\">Powered by XONIT Retail POS</div>");
        sb.AppendLine("</div></div></body></html>");
        return sb.ToString();
    }

    public static Image LoadImageWithoutLock(string path)
    {
        var bytes = File.ReadAllBytes(path);
        using var ms = new MemoryStream(bytes);
        using var temp = Image.FromStream(ms);
        return new Bitmap(temp);
    }

    private static void DrawWrappedCenter(Graphics g, string text, Font font, Brush brush, float startX, float width, ref float y, bool dryRun)
    {
        var size = g.MeasureString(text, font, (int)Math.Max(40, width));
        var h = Math.Max(font.GetHeight(g), size.Height);
        if (!dryRun)
        {
            using var fmt = new StringFormat { Alignment = StringAlignment.Center };
            g.DrawString(text, font, brush, new RectangleF(startX, y, width, h + 2), fmt);
        }
        y += h + 1.5f;
    }

    private static void DrawWrappedLeft(Graphics g, string text, Font font, Brush brush, float startX, float width, ref float y, bool dryRun)
    {
        var size = g.MeasureString(text, font, (int)Math.Max(40, width));
        var h = Math.Max(font.GetHeight(g), size.Height);
        if (!dryRun)
        {
            using var fmt = new StringFormat { Alignment = StringAlignment.Near };
            g.DrawString(text, font, brush, new RectangleF(startX, y, width, h + 2), fmt);
        }
        y += h + 1.5f;
    }

    private static void DrawPair(Graphics g, string leftText, string rightText, Font font, Brush brush, float startX, float width, ref float y, StringFormat left, StringFormat right, bool dryRun, float? forcedHeight = null)
    {
        var h = forcedHeight ?? (font.GetHeight(g) + 2f);
        if (!dryRun)
        {
            g.DrawString(leftText, font, brush, new RectangleF(startX, y, width * 0.66f, h), left);
            g.DrawString(rightText, font, brush, new RectangleF(startX, y, width, h), right);
        }
        y += h;
    }

    private static string Enc(string? text) => WebUtility.HtmlEncode(text ?? string.Empty);
}
