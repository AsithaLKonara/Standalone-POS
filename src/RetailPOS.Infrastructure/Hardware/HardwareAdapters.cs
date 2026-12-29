using System.Globalization;
using System.IO.Ports;
using System.Net;
using System.Net.Sockets;
using RetailPOS.Core.DTOs;
using RetailPOS.Core.Interfaces;

namespace RetailPOS.Infrastructure.Hardware;

/// <summary>
/// Shared raw byte transport for ESC/POS thermal printers and raw print targets.
/// Supports TCP/IP (<c>tcp://host:port</c>, <c>host:port</c>, or IPv4), serial COM ports,
/// Windows raw device paths (<c>\\.\USB001</c>, <c>LPT1</c>), UNC printer shares (<c>\\server\share</c>),
/// and local/UNC file spool targets.
/// </summary>
public static class RawReceiptTransport
{
    public const int DefaultTcpPort = 9100;
    private static readonly TimeSpan TcpTimeout = TimeSpan.FromSeconds(10);

    public static async Task SendAsync(string target, byte[] data, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(target))
            throw new InvalidOperationException("Receipt printer target is not configured.");

        ArgumentNullException.ThrowIfNull(data);

        var trimmed = target.Trim();
        if (trimmed.StartsWith("win:", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Windows GDI printer targets ('win:...') cannot use raw byte transport.");

        if (TryParseTcpTarget(trimmed, out var host, out var port))
        {
            await SendTcpAsync(host, port, data, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (TryParseSerialPort(trimmed, out var portName))
        {
            await SendSerialAsync(portName, data, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (IsRawDeviceTarget(trimmed))
        {
            await Task.Run(() =>
            {
                using var fs = new FileStream(trimmed, FileMode.Open, FileAccess.Write, FileShare.ReadWrite, 4096, useAsync: false);
                fs.Write(data, 0, data.Length);
                fs.Flush();
            }, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (IsUncShareOnly(trimmed))
        {
            await Task.Run(() =>
            {
                using var fs = new FileStream(trimmed, FileMode.Create, FileAccess.Write, FileShare.ReadWrite, 4096, useAsync: false);
                fs.Write(data, 0, data.Length);
                fs.Flush();
            }, cancellationToken).ConfigureAwait(false);
            return;
        }

        var dir = Path.GetDirectoryName(trimmed);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        await File.WriteAllBytesAsync(trimmed, data, cancellationToken).ConfigureAwait(false);
    }

    private static async Task SendTcpAsync(string host, int port, byte[] data, CancellationToken cancellationToken)
    {
        using var client = new TcpClient();
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TcpTimeout);

        try
        {
            await client.ConnectAsync(host, port, timeoutCts.Token).ConfigureAwait(false);
            await using var stream = client.GetStream();
            await stream.WriteAsync(data, timeoutCts.Token).ConfigureAwait(false);
            await stream.FlushAsync(timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"Timed out connecting or sending print data to '{host}:{port}'.", ex);
        }
    }

    private static Task SendSerialAsync(string portName, byte[] data, CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            using var port = new SerialPort(portName, 9600, Parity.None, 8, StopBits.One)
            {
                WriteTimeout = 5000
            };
            port.Open();
            port.Write(data, 0, data.Length);
        }, cancellationToken);
    }

    private static bool TryParseTcpTarget(string target, out string host, out int port)
    {
        host = string.Empty;
        port = DefaultTcpPort;

        if (target.StartsWith("tcp://", StringComparison.OrdinalIgnoreCase))
        {
            if (!Uri.TryCreate(target, UriKind.Absolute, out var uri) || string.IsNullOrWhiteSpace(uri.Host))
                throw new InvalidOperationException($"Invalid TCP printer target '{target}'. Expected 'tcp://host:port'.");

            host = uri.Host;
            port = uri.IsDefaultPort || uri.Port < 0 ? DefaultTcpPort : uri.Port;
            if (port is < 1 or > 65535)
                throw new InvalidOperationException($"Invalid TCP printer port '{port}' in target '{target}'.");

            return true;
        }

        if (target.IndexOfAny(new[] { '\\', '/' }) >= 0)
            return false;

        // Bracketed IPv6 host:port, e.g. [::1]:9100
        if (target.StartsWith('['))
        {
            var closeBracket = target.IndexOf(']');
            if (closeBracket > 1 && closeBracket + 1 < target.Length && target[closeBracket + 1] == ':')
            {
                var ipv6Host = target[1..closeBracket];
                var portSpan = target[(closeBracket + 2)..];
                if (IPAddress.TryParse(ipv6Host, out _) &&
                    int.TryParse(portSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedIpv6Port) &&
                    parsedIpv6Port is >= 1 and <= 65535)
                {
                    host = ipv6Host;
                    port = parsedIpv6Port;
                    return true;
                }
            }
            return false;
        }

        var colonIndex = target.IndexOf(':');
        if (colonIndex > 0 && colonIndex == target.LastIndexOf(':'))
        {
            var candidateHost = target[..colonIndex].Trim();
            var candidatePort = target[(colonIndex + 1)..].Trim();

            // Exclude single-letter Windows drive specs (e.g. C:) and serial/parallel device names (COM3:, LPT1:)
            if (candidateHost.Length > 1 &&
                !IsComOrLptName(candidateHost) &&
                int.TryParse(candidatePort, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedPort) &&
                parsedPort is >= 1 and <= 65535)
            {
                host = candidateHost;
                port = parsedPort;
                return true;
            }
        }

        if (target.Count(c => c == '.') == 3 &&
            IPAddress.TryParse(target, out var ip) &&
            ip.AddressFamily == AddressFamily.InterNetwork)
        {
            host = target;
            port = DefaultTcpPort;
            return true;
        }

        return false;
    }

    private static bool TryParseSerialPort(string target, out string portName)
    {
        portName = target.TrimEnd(':');
        return portName.StartsWith("COM", StringComparison.OrdinalIgnoreCase) &&
               portName.Length > 3 &&
               portName[3..].All(char.IsAsciiDigit);
    }

    private static bool IsComOrLptName(string value)
    {
        if (value.StartsWith("COM", StringComparison.OrdinalIgnoreCase) && value.Length > 3 && value[3..].All(char.IsAsciiDigit))
            return true;
        if (value.StartsWith("LPT", StringComparison.OrdinalIgnoreCase) && value.Length > 3 && value[3..].All(char.IsAsciiDigit))
            return true;
        return string.Equals(value, "PRN", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsRawDeviceTarget(string target)
    {
        if (target.StartsWith(@"\\.\", StringComparison.Ordinal) ||
            target.StartsWith(@"\\?\", StringComparison.Ordinal))
            return true;

        var stripped = target.TrimEnd(':');
        return (stripped.StartsWith("LPT", StringComparison.OrdinalIgnoreCase) && stripped.Length > 3 && stripped[3..].All(char.IsAsciiDigit)) ||
               string.Equals(stripped, "PRN", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsUncShareOnly(string target)
    {
        if (!target.StartsWith(@"\\", StringComparison.Ordinal) ||
            target.StartsWith(@"\\.\", StringComparison.Ordinal) ||
            target.StartsWith(@"\\?\", StringComparison.Ordinal))
            return false;

        var remainder = target[2..].TrimEnd('\\', '/');
        var segments = remainder.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 2)
            throw new InvalidOperationException($"Invalid UNC printer path '{target}'. Expected '\\\\server\\share'.");

        return segments.Length == 2;
    }
}

/// <summary>
/// Receipt printer adapter that formats ESC/POS bytes and sends them to a configured
/// raw target (TCP/IP, COM port, USB raw device, UNC printer share, or spool file).
/// </summary>
public sealed class EscPosReceiptPrinter : IReceiptPrinter
{
    private readonly string _outputTarget;

    public EscPosReceiptPrinter(string outputTarget)
    {
        _outputTarget = outputTarget;
    }

    public async Task PrintReceiptAsync(Receipt receipt, CancellationToken cancellationToken = default)
    {
        var bytes = EscPosReceiptFormatter.BuildEscPosBytes(receipt);
        await RawReceiptTransport.SendAsync(_outputTarget, bytes, cancellationToken).ConfigureAwait(false);
    }

    public Task<bool> TestConnectionAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(!string.IsNullOrWhiteSpace(_outputTarget));
}

/// <summary>
/// Parses ASCII weight lines emitted by common RS232/USB-serial weighing scales
/// (e.g., "ST,GS,+  1.250 kg" or "1.250"). Supports manual weight entry fallback.
/// </summary>
public static class ScaleProtocolParser
{
    public static bool TryParseWeight(string rawLine, int decimalPlaces, out decimal weight)
    {
        weight = 0m;
        if (string.IsNullOrWhiteSpace(rawLine))
            return false;

        // Extract first numeric token (optional +/- sign, digits, optional decimal)
        var span = rawLine.AsSpan();
        var start = -1;
        var end = -1;
        for (var i = 0; i < span.Length; i++)
        {
            var c = span[i];
            if (start == -1 && (char.IsDigit(c) || c == '+' || c == '-'))
            {
                if ((c == '+' || c == '-') && i + 1 < span.Length && !char.IsDigit(span[i + 1]) && span[i + 1] != ' ')
                    continue;
                start = i;
            }
            else if (start != -1 && !(char.IsDigit(c) || c == '.' || c == ' ' && end == -1))
            {
                end = i;
                break;
            }
        }

        if (start == -1) return false;
        if (end == -1) end = span.Length;

        var token = span[start..end].ToString().Replace(" ", string.Empty, StringComparison.Ordinal);
        if (!decimal.TryParse(token, System.Globalization.NumberStyles.AllowLeadingSign | System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out var parsed))
            return false;

        if (parsed < 0) return false;
        weight = Math.Round(parsed, Math.Clamp(decimalPlaces, 0, 3), MidpointRounding.AwayFromZero);
        return true;
    }
}

public sealed class NullWeighingScale : IWeighingScale
{
    public Task<decimal> ReadWeightAsync(CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("No weighing scale is connected. Please enter weight manually.");
}

/// <summary>
/// Formats 2x20 VFD customer pole display frames (line 1: item name, line 2: price/total).
/// </summary>
public static class PoleDisplayFormatter
{
    public const int LineWidth = 20;

    public static string FormatItemFrame(string itemName, decimal price, string currencySymbol = "Rs.")
    {
        var line1 = TruncateOrPad(itemName, LineWidth);
        var line2 = TruncateOrPad($"{currencySymbol} {price:N2}", LineWidth);
        return line1 + line2;
    }

    public static string FormatTotalFrame(decimal total, string currencySymbol = "Rs.")
    {
        var line1 = TruncateOrPad("TOTAL", LineWidth);
        var line2 = TruncateOrPad($"{currencySymbol} {total:N2}", LineWidth);
        return line1 + line2;
    }

    private static string TruncateOrPad(string text, int width)
    {
        var clean = (text ?? string.Empty).Trim();
        return clean.Length >= width ? clean[..width] : clean.PadRight(width);
    }
}

public sealed class MemoryCustomerDisplay : ICustomerDisplay
{
    public string LastFrame { get; private set; } = string.Empty;

    public Task ShowItemAsync(string name, decimal price, CancellationToken cancellationToken = default)
    {
        LastFrame = PoleDisplayFormatter.FormatItemFrame(name, price);
        return Task.CompletedTask;
    }

    public Task ShowTotalAsync(decimal total, CancellationToken cancellationToken = default)
    {
        LastFrame = PoleDisplayFormatter.FormatTotalFrame(total);
        return Task.CompletedTask;
    }

    public Task ClearAsync(CancellationToken cancellationToken = default)
    {
        LastFrame = new string(' ', PoleDisplayFormatter.LineWidth * 2);
        return Task.CompletedTask;
    }
}
