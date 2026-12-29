using System.Text;
using RetailPOS.Core.DTOs;
using RetailPOS.Core.Enums;
using RetailPOS.Core.ValueObjects;

namespace RetailPOS.Infrastructure.Hardware;

public static class EscPosReceiptFormatter
{
    public static string FormatPlainText(Receipt receipt)
    {
        var width = receipt.PaperWidth == PaperWidth.Mm58 ? 32 : 48;
        var sb = new StringBuilder();
        var sep = new string('-', width);
        var dblSep = new string('=', width);

        // Business Header
        if (receipt.IsTaxInvoice)
            sb.AppendLine(Center("TAX INVOICE", width));

        sb.AppendLine(Center(receipt.StoreName.ToUpperInvariant(), width));

        if (!string.IsNullOrWhiteSpace(receipt.StoreTagline))
            sb.AppendLine(Center(receipt.StoreTagline, width));

        if (!string.IsNullOrWhiteSpace(receipt.StoreAddress))
        {
            foreach (var addrLine in receipt.StoreAddress.Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries))
                sb.AppendLine(Center(addrLine.Trim(), width));
        }

        if (!string.IsNullOrWhiteSpace(receipt.StorePhone))
            sb.AppendLine(Center($"Tel: {receipt.StorePhone.Trim()}", width));

        var contactParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(receipt.StoreEmail)) contactParts.Add(receipt.StoreEmail.Trim());
        if (!string.IsNullOrWhiteSpace(receipt.StoreWebsite)) contactParts.Add(receipt.StoreWebsite.Trim());
        if (contactParts.Count > 0)
            sb.AppendLine(Center(string.Join(" | ", contactParts), width));

        var regParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(receipt.StoreRegistrationNo)) regParts.Add($"BRN: {receipt.StoreRegistrationNo.Trim()}");
        if (!string.IsNullOrWhiteSpace(receipt.StoreTin)) regParts.Add($"TIN: {receipt.StoreTin.Trim()}");
        if (regParts.Count > 0)
            sb.AppendLine(Center(string.Join("  ", regParts), width));

        if (receipt.IsReprint)
            sb.AppendLine(Center("*** REPRINT COPY ***", width));

        // Bill Metadata
        sb.AppendLine(dblSep);
        sb.AppendLine(PadColumns($"Bill #: {receipt.ReceiptNumber}", $"POS: {receipt.TerminalId}", width));
        if (!string.IsNullOrWhiteSpace(receipt.TaxInvoiceSerial))
            sb.AppendLine($"Tax Serial: {receipt.TaxInvoiceSerial}");
        sb.AppendLine($"Date:       {receipt.SaleTimeLocal:yyyy-MM-dd  HH:mm:ss}");
        sb.AppendLine($"Cashier:    {receipt.CashierName}");

        if (!string.IsNullOrWhiteSpace(receipt.CustomerName))
        {
            sb.AppendLine($"Customer:   {receipt.CustomerName}");
            if (!string.IsNullOrWhiteSpace(receipt.CustomerPhone))
                sb.AppendLine($"Phone:      {receipt.CustomerPhone}");
            if (!string.IsNullOrWhiteSpace(receipt.CustomerTin))
                sb.AppendLine($"Buyer TIN:  {receipt.CustomerTin}");
        }

        // Itemized Lines
        sb.AppendLine(sep);
        sb.AppendLine(PadColumns("ITEM / QTY x PRICE", "AMOUNT", width));
        sb.AppendLine(sep);

        long totalQtyMilli = 0;
        for (var idx = 0; idx < receipt.Lines.Count; idx++)
        {
            var line = receipt.Lines[idx];
            totalQtyMilli += line.QuantityMilli;
            var nameHeader = !string.IsNullOrWhiteSpace(line.Sku) && width >= 44
                ? $"{idx + 1}. {line.ProductName} [{line.Sku}]"
                : $"{idx + 1}. {line.ProductName}";
            sb.AppendLine(Truncate(nameHeader, width));

            var left = $"   {Quantity.Format(line.QuantityMilli)} {line.UnitCode} x {Money.FromMinorUnits(line.UnitPriceMinor):N2}";
            var right = Money.FromMinorUnits(line.LineTotalMinor).ToString("N2");
            sb.AppendLine(PadColumns(left, right, width));

            if (line.DiscountMinor > 0)
                sb.AppendLine(PadColumns("   Item Discount", $"-{Money.FromMinorUnits(line.DiscountMinor):N2}", width));
        }

        // Totals Summary
        sb.AppendLine(sep);
        sb.AppendLine(PadColumns($"Items: {receipt.Lines.Count}   Total Qty: {Quantity.Format(totalQtyMilli)}", string.Empty, width).TrimEnd());
        sb.AppendLine(PadColumns("Subtotal", Money.FromMinorUnits(receipt.SubtotalMinor).ToString("N2"), width));
        if (receipt.TotalDiscountMinor > 0)
            sb.AppendLine(PadColumns(receipt.DiscountDisplayLabel, $"-{Money.FromMinorUnits(receipt.TotalDiscountMinor):N2}", width));
        if (receipt.TaxTotalMinor > 0)
            sb.AppendLine(PadColumns("VAT / Tax (Incl.)", Money.FromMinorUnits(receipt.TaxTotalMinor).ToString("N2"), width));
        if (receipt.CardSurchargeMinor > 0)
            sb.AppendLine(PadColumns("Card Fee / Surcharge", $"+{Money.FromMinorUnits(receipt.CardSurchargeMinor):N2}", width));

        sb.AppendLine(dblSep);
        sb.AppendLine(PadColumns("GRAND TOTAL", Money.Format(receipt.TotalMinor), width));
        sb.AppendLine(dblSep);

        // Payments
        foreach (var p in receipt.Payments)
        {
            var label = string.IsNullOrWhiteSpace(p.Reference) ? p.Method.ToString() : $"{p.Method} ({p.Reference})";
            sb.AppendLine(PadColumns(label, Money.FromMinorUnits(p.AmountMinor).ToString("N2"), width));
        }
        sb.AppendLine(PadColumns("Total Paid", Money.FromMinorUnits(receipt.PaidMinor).ToString("N2"), width));
        if (receipt.ChangeMinor > 0)
            sb.AppendLine(PadColumns("CHANGE DUE", Money.Format(receipt.ChangeMinor), width));

        // Savings Highlight
        if (receipt.TotalDiscountMinor > 0)
        {
            sb.AppendLine(sep);
            sb.AppendLine(Center($"*** YOU SAVED {Money.Format(receipt.TotalDiscountMinor)} ***", width));
        }

        // Footer & Return Policy
        sb.AppendLine(sep);
        if (!string.IsNullOrWhiteSpace(receipt.FooterMessage))
        {
            foreach (var fLine in receipt.FooterMessage.Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries))
                sb.AppendLine(Center(fLine.Trim(), width));
        }
        if (!string.IsNullOrWhiteSpace(receipt.ReturnPolicy))
        {
            foreach (var pLine in WrapText(receipt.ReturnPolicy.Trim(), width))
                sb.AppendLine(Center(pLine, width));
        }
        sb.AppendLine(Center("Powered by XONIT Retail POS", width));
        return sb.ToString();
    }

    public static byte[] BuildEscPosBytes(Receipt receipt)
    {
        var bytes = new List<byte>();
        bytes.AddRange(new byte[] { 0x1B, 0x40 });
        bytes.AddRange(Encoding.ASCII.GetBytes(FormatPlainText(receipt)));
        bytes.AddRange(new byte[] { 0x0A, 0x0A, 0x0A, 0x0A, 0x1D, 0x56, 0x42, 0x00 });
        return bytes.ToArray();
    }

    private static string Center(string text, int width)
    {
        if (text.Length >= width) return text[..width];
        var pad = (width - text.Length) / 2;
        return new string(' ', pad) + text;
    }

    private static string Truncate(string text, int width) =>
        text.Length <= width ? text : text[..(width - 1)] + "…";

    private static string PadColumns(string left, string right, int width)
    {
        var space = width - left.Length - right.Length;
        return space >= 1 ? left + new string(' ', space) + right : $"{left} {right}";
    }

    private static IEnumerable<string> WrapText(string text, int width)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var line = new StringBuilder();
        foreach (var w in words)
        {
            if (line.Length + w.Length + (line.Length > 0 ? 1 : 0) > width && line.Length > 0)
            {
                yield return line.ToString();
                line.Clear();
            }
            if (line.Length > 0) line.Append(' ');
            line.Append(w);
        }
        if (line.Length > 0) yield return line.ToString();
    }
}
