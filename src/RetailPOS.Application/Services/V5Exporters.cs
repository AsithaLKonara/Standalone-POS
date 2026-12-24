using System.Text;
using System.Text.Json;
using RetailPOS.Core.ValueObjects;

namespace RetailPOS.Application.Services;

public sealed record FiscalInvoicePayload(
    string SupplierName,
    string SupplierTin,
    string? BuyerName,
    string? BuyerTin,
    string TaxInvoiceSerial,
    string ReceiptNumber,
    string DateOfSupply,
    long ExclVatMinor,
    long VatMinor,
    long GrossMinor,
    string Currency,
    string JournalHashAnchor);

public interface IFiscalComplianceExporter
{
    string ExportJsonBundle(IReadOnlyList<FiscalInvoicePayload> invoices, DateTime exportedAtUtc);
}

/// <summary>
/// Produces IRD / RAMIS-ready structured JSON bundles with TIN, monthly serials,
/// Excl-VAT / VAT 18% / Gross breakdown, and tamper-evident Electronic Journal hash anchor.
/// </summary>
public sealed class RamisComplianceExporter : IFiscalComplianceExporter
{
    public string ExportJsonBundle(IReadOnlyList<FiscalInvoicePayload> invoices, DateTime exportedAtUtc)
    {
        var bundle = new
        {
            SchemaVersion = "IRD-RAMIS-1.0",
            ExportedAtUtc = exportedAtUtc.ToUniversalTime().ToString("O"),
            InvoiceCount = invoices.Count,
            TotalExclVatLkr = Money.FromMinorUnits(invoices.Sum(i => i.ExclVatMinor)),
            TotalVatLkr = Money.FromMinorUnits(invoices.Sum(i => i.VatMinor)),
            TotalGrossLkr = Money.FromMinorUnits(invoices.Sum(i => i.GrossMinor)),
            Invoices = invoices
        };
        return JsonSerializer.Serialize(bundle, new JsonSerializerOptions { WriteIndented = true });
    }
}

/// <summary>
/// Print-ready offline HTML report generator (opens in browser / Print-to-PDF with zero extra libraries).
/// </summary>
public static class HtmlReportExporter
{
    public static string BuildTableReportHtml(
        string storeName,
        string? storeTin,
        string reportTitle,
        string subtitle,
        IReadOnlyList<string> headers,
        IEnumerable<IReadOnlyList<string?>> rows,
        IReadOnlyList<(string Label, string Value)>? summaryItems = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"/>");
        sb.AppendLine($"<title>{Enc(reportTitle)} - {Enc(storeName)}</title>");
        sb.AppendLine("<style>body{font-family:'Segoe UI',Arial,sans-serif;margin:28px;color:#171717;}h1{margin:0;font-size:20px;}");
        sb.AppendLine(".meta{color:#52525b;font-size:12px;margin-bottom:16px;}table{width:100%;border-collapse:collapse;font-size:12px;}");
        sb.AppendLine("th{background:#f4f4f5;text-align:left;padding:8px;border-bottom:2px solid #d4d4d8;}td{padding:7px 8px;border-bottom:1px solid #e4e4e7;}");
        sb.AppendLine(".summary{margin-top:16px;padding:12px;background:#f8fafc;border:1px solid #e4e4e7;display:inline-block;min-width:260px;}");
        sb.AppendLine("@media print{body{margin:10px;}}</style></head><body>");
        sb.AppendLine($"<h1>{Enc(storeName)}</h1>");
        if (!string.IsNullOrWhiteSpace(storeTin))
            sb.AppendLine($"<div class=\"meta\">TIN: {Enc(storeTin)}</div>");
        sb.AppendLine($"<h2 style=\"font-size:16px;margin:10px 0 2px;\">{Enc(reportTitle)}</h2>");
        sb.AppendLine($"<div class=\"meta\">{Enc(subtitle)} · Generated {DateTime.Now:yyyy-MM-dd HH:mm}</div>");
        sb.AppendLine("<table><thead><tr>");
        foreach (var h in headers) sb.Append($"<th>{Enc(h)}</th>");
        sb.AppendLine("</tr></thead><tbody>");
        foreach (var row in rows)
        {
            sb.Append("<tr>");
            foreach (var cell in row) sb.Append($"<td>{Enc(cell)}</td>");
            sb.AppendLine("</tr>");
        }
        sb.AppendLine("</tbody></table>");

        if (summaryItems is { Count: > 0 })
        {
            sb.AppendLine("<div class=\"summary\">");
            foreach (var (lbl, val) in summaryItems)
                sb.AppendLine($"<div><strong>{Enc(lbl)}:</strong> {Enc(val)}</div>");
            sb.AppendLine("</div>");
        }
        sb.AppendLine("</body></html>");
        return sb.ToString();
    }

    public static void WriteHtmlFile(string filePath, string html) =>
        File.WriteAllText(filePath, html, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

    private static string Enc(string? text) => System.Net.WebUtility.HtmlEncode(text ?? string.Empty);
}

public sealed record CsvProductRow(
    int RowNumber,
    string Sku,
    string ProductName,
    string? Barcode,
    string CategoryName,
    string UnitCode,
    decimal CostPrice,
    decimal SellingPrice,
    decimal ReorderLevel);

public sealed record CsvImportValidationResult(
    IReadOnlyList<CsvProductRow> ValidRows,
    IReadOnlyList<string> Errors);

/// <summary>
/// Dry-run validated CSV bulk product importer (columns: SKU,ProductName,Barcode,Category,Unit,CostPrice,SellingPrice,ReorderLevel).
/// </summary>
public static class CsvProductImportService
{
    public static CsvImportValidationResult ParseAndValidate(string csvContent, ISet<string>? existingSkus = null, ISet<string>? existingBarcodes = null)
    {
        var valid = new List<CsvProductRow>();
        var errors = new List<string>();
        var seenSkus = new HashSet<string>(existingSkus ?? new HashSet<string>(), StringComparer.OrdinalIgnoreCase);
        var seenBarcodes = new HashSet<string>(existingBarcodes ?? new HashSet<string>(), StringComparer.OrdinalIgnoreCase);

        var lines = (csvContent ?? string.Empty)
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries);

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (string.IsNullOrEmpty(line)) continue;
            // Skip header row
            if (i == 0 && line.StartsWith("SKU", StringComparison.OrdinalIgnoreCase)) continue;

            var cols = SplitCsvLine(line);
            var rowNo = i + 1;
            if (cols.Count < 7)
            {
                errors.Add($"Row {rowNo}: Expected at least 7 columns (SKU,ProductName,Barcode,Category,Unit,CostPrice,SellingPrice[,ReorderLevel]).");
                continue;
            }

            var sku = cols[0].Trim();
            var name = cols[1].Trim();
            var barcode = string.IsNullOrWhiteSpace(cols[2]) ? null : cols[2].Trim();
            var category = string.IsNullOrWhiteSpace(cols[3]) ? "General" : cols[3].Trim();
            var unit = string.IsNullOrWhiteSpace(cols[4]) ? "PCS" : cols[4].Trim().ToUpperInvariant();

            if (string.IsNullOrEmpty(sku) || string.IsNullOrEmpty(name))
            {
                errors.Add($"Row {rowNo}: SKU and ProductName are required.");
                continue;
            }
            if (!seenSkus.Add(sku))
            {
                errors.Add($"Row {rowNo}: Duplicate SKU '{sku}'.");
                continue;
            }
            if (barcode is not null && !seenBarcodes.Add(barcode))
            {
                errors.Add($"Row {rowNo}: Duplicate barcode '{barcode}'.");
                continue;
            }
            if (!decimal.TryParse(cols[5].Trim(), out var cost) || cost < 0)
            {
                errors.Add($"Row {rowNo}: Invalid CostPrice '{cols[5]}'.");
                continue;
            }
            if (!decimal.TryParse(cols[6].Trim(), out var sell) || sell < 0)
            {
                errors.Add($"Row {rowNo}: Invalid SellingPrice '{cols[6]}'.");
                continue;
            }

            decimal reorder = 0m;
            if (cols.Count >= 8 && !string.IsNullOrWhiteSpace(cols[7]) && !decimal.TryParse(cols[7].Trim(), out reorder))
            {
                errors.Add($"Row {rowNo}: Invalid ReorderLevel '{cols[7]}'.");
                continue;
            }

            valid.Add(new CsvProductRow(rowNo, sku, name, barcode, category, unit, cost, sell, Math.Max(0m, reorder)));
        }

        return new CsvImportValidationResult(valid, errors);
    }

    private static List<string> SplitCsvLine(string line)
    {
        var result = new List<string>();
        var current = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (c == '"')
            {
                if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                {
                    current.Append('"');
                    i++;
                }
                else
                {
                    inQuotes = !inQuotes;
                }
            }
            else if (c == ',' && !inQuotes)
            {
                result.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }
        result.Add(current.ToString());
        return result;
    }
}
