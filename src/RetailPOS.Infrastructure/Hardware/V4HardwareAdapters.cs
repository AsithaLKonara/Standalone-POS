using System.Text;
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
    public static string BuildTsplCommand(BarcodeLabelRequest request, int copies = 1)
    {
        var safeCopies = Math.Clamp(copies, 1, 500);
        var cleanName = request.ProductName.Replace("\"", "'", StringComparison.Ordinal);
        var priceText = Money.Format(request.UnitPriceMinor, request.CurrencySymbol);

        var sb = new StringBuilder();
        sb.AppendLine("SIZE 50 mm, 30 mm");
        sb.AppendLine("GAP 2 mm, 0 mm");
        sb.AppendLine("DIRECTION 1");
        sb.AppendLine("CLS");
        sb.AppendLine($"TEXT 16,12,\"2\",0,1,1,\"{Truncate(cleanName, 24)}\"");
        sb.AppendLine($"TEXT 16,42,\"1\",0,1,1,\"SKU: {request.Sku}\"");
        sb.AppendLine($"BARCODE 16,66,\"128\",64,1,0,2,2,\"{request.Barcode}\"");
        sb.AppendLine($"TEXT 16,160,\"3\",0,1,1,\"{priceText}\"");
        sb.AppendLine($"PRINT {safeCopies},1");
        return sb.ToString();
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];
}

public sealed class TsplLabelPrinter : ILabelPrinter
{
    private readonly string _outputTarget;

    public TsplLabelPrinter(string outputTarget) => _outputTarget = outputTarget;

    public async Task PrintLabelAsync(BarcodeLabelRequest label, int copies = 1, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_outputTarget))
            throw new InvalidOperationException("Label printer target is not configured.");

        var cmd = BarcodeLabelFormatter.BuildTsplCommand(label, copies);
        var dir = Path.GetDirectoryName(_outputTarget);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        await File.WriteAllTextAsync(_outputTarget, cmd, Encoding.ASCII, cancellationToken).ConfigureAwait(false);
    }

    public Task<bool> TestConnectionAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(!string.IsNullOrWhiteSpace(_outputTarget));
}
