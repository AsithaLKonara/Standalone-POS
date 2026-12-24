using System.Text;

namespace RetailPOS.Application.Services;

/// <summary>
/// RFC-4180 CSV exporter (UTF-8 with BOM for clean Excel opening).
/// </summary>
public static class CsvExportService
{
    public static string BuildCsv(IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string?>> rows)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", headers.Select(Escape)));
        foreach (var row in rows)
            sb.AppendLine(string.Join(",", row.Select(Escape)));
        return sb.ToString();
    }

    public static void WriteCsvFile(string filePath, IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string?>> rows)
    {
        var content = BuildCsv(headers, rows);
        File.WriteAllText(filePath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }

    public static string Escape(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;
        if (value.Contains('"') || value.Contains(',') || value.Contains('\n') || value.Contains('\r'))
            return $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
        return value;
    }
}
