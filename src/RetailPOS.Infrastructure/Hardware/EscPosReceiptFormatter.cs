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

        sb.AppendLine(Center(receipt.StoreName, width));
        if (!string.IsNullOrWhiteSpace(receipt.StoreAddress))
            sb.AppendLine(Center(receipt.StoreAddress, width));
        if (!string.IsNullOrWhiteSpace(receipt.StorePhone))
            sb.AppendLine(Center(receipt.StorePhone, width));
        if (receipt.IsReprint)
            sb.AppendLine(Center("*** REPRINT ***", width));

        sb.AppendLine(sep);
        sb.AppendLine($"Receipt: {receipt.ReceiptNumber}");
        sb.AppendLine($"Date:    {receipt.SaleTimeLocal:yyyy-MM-dd HH:mm}");
        sb.AppendLine($"Cashier: {receipt.CashierName}");
        sb.AppendLine(sep);

        foreach (var line in receipt.Lines)
        {
            sb.AppendLine(line.ProductName);
            var left = $"  {Quantity.Format(line.QuantityMilli)} {line.UnitCode} x {Money.FromMinorUnits(line.UnitPriceMinor):N2}";
            var right = $"{Money.FromMinorUnits(line.LineTotalMinor):N2}";
            sb.AppendLine(PadColumns(left, right, width));
            if (line.DiscountMinor > 0)
                sb.AppendLine(PadColumns("  Discount", $"-{Money.FromMinorUnits(line.DiscountMinor):N2}", width));
        }

        sb.AppendLine(sep);
        sb.AppendLine(PadColumns("Subtotal", Money.FromMinorUnits(receipt.SubtotalMinor).ToString("N2"), width));
        if (receipt.TotalDiscountMinor > 0)
            sb.AppendLine(PadColumns("Discounts", $"-{Money.FromMinorUnits(receipt.TotalDiscountMinor):N2}", width));
        sb.AppendLine(PadColumns("TOTAL", Money.Format(receipt.TotalMinor), width));
        sb.AppendLine(sep);

        foreach (var p in receipt.Payments)
            sb.AppendLine(PadColumns(p.Method.ToString(), Money.FromMinorUnits(p.AmountMinor).ToString("N2"), width));

        if (receipt.ChangeMinor > 0)
            sb.AppendLine(PadColumns("Change", Money.FromMinorUnits(receipt.ChangeMinor).ToString("N2"), width));

        sb.AppendLine(sep);
        sb.AppendLine(Center(receipt.FooterMessage, width));
        return sb.ToString();
    }

    public static byte[] BuildEscPosBytes(Receipt receipt)
    {
        var bytes = new List<byte>();
        // ESC @ (Initialize printer)
        bytes.AddRange(new byte[] { 0x1B, 0x40 });
        bytes.AddRange(Encoding.ASCII.GetBytes(FormatPlainText(receipt)));
        // Feed 4 lines + GS V 66 0 (partial cut)
        bytes.AddRange(new byte[] { 0x0A, 0x0A, 0x0A, 0x0A, 0x1D, 0x56, 0x42, 0x00 });
        return bytes.ToArray();
    }

    private static string Center(string text, int width)
    {
        if (text.Length >= width) return text[..width];
        var pad = (width - text.Length) / 2;
        return new string(' ', pad) + text;
    }

    private static string PadColumns(string left, string right, int width)
    {
        var space = width - left.Length - right.Length;
        return space >= 1 ? left + new string(' ', space) + right : $"{left} {right}";
    }
}
