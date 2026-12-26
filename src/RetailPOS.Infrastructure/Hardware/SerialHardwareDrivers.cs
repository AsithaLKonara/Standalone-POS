using System.IO.Ports;
using System.Text;
using RetailPOS.Core.Interfaces;

namespace RetailPOS.Infrastructure.Hardware;

public sealed class SerialDeviceOptions
{
    public string PortName { get; set; } = "COM3";
    public int BaudRate { get; set; } = 9600;
    public int DataBits { get; set; } = 8;
    public Parity Parity { get; set; } = Parity.None;
    public StopBits StopBits { get; set; } = StopBits.One;
    public int ReadTimeoutMs { get; set; } = 1500;
    public int DecimalPlaces { get; set; } = 3;
    public string Protocol { get; set; } = "AUTO"; // AUTO | MT-SICS | CAS | DIGI
}

/// <summary>
/// Live RS-232 / USB-Serial weighing scale driver supporting MT-SICS, CAS, Digi, and generic ASCII formats.
/// Non-blocking and timeout-safe: throws a friendly InvalidOperationException if disconnected so POS falls back to manual entry.
/// </summary>
public sealed class SerialWeighingScale : IWeighingScale
{
    private readonly SerialDeviceOptions _options;

    public SerialWeighingScale(SerialDeviceOptions options)
    {
        _options = options;
    }

    public Task<decimal> ReadWeightAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            if (string.IsNullOrWhiteSpace(_options.PortName))
                throw new InvalidOperationException("Scale COM port is not configured.");

            using var port = new SerialPort(
                _options.PortName.Trim(),
                _options.BaudRate,
                _options.Parity,
                _options.DataBits,
                _options.StopBits)
            {
                ReadTimeout = _options.ReadTimeoutMs,
                WriteTimeout = _options.ReadTimeoutMs,
                NewLine = "\r\n",
                Encoding = Encoding.ASCII
            };

            try
            {
                port.Open();
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Could not open scale port '{_options.PortName}': {ex.Message}. Enter weight manually.", ex);
            }

            try
            {
                port.DiscardInBuffer();

                // Poll command for MT-SICS ("S") or CAS ("W"); continuous scales stream directly
                if (string.Equals(_options.Protocol, "MT-SICS", StringComparison.OrdinalIgnoreCase))
                    port.Write("S\r\n");
                else if (string.Equals(_options.Protocol, "CAS", StringComparison.OrdinalIgnoreCase))
                    port.Write("W\r");

                var deadline = DateTime.UtcNow.AddMilliseconds(_options.ReadTimeoutMs);
                while (DateTime.UtcNow < deadline && !cancellationToken.IsCancellationRequested)
                {
                    var line = port.ReadLine();
                    if (ScaleProtocolParser.TryParseWeight(line, _options.DecimalPlaces, out var weight))
                        return weight;
                }

                throw new TimeoutException($"No stable weight reading received from '{_options.PortName}'. Enter weight manually.");
            }
            catch (TimeoutException)
            {
                throw new InvalidOperationException($"Scale '{_options.PortName}' timed out. Enter weight manually.");
            }
        }, cancellationToken);
    }

    public static string[] GetAvailablePorts() => SerialPort.GetPortNames();
}

/// <summary>
/// Live 2x20 VFD customer pole display driver over RS-232 / USB-Serial COM port.
/// </summary>
public sealed class SerialPoleDisplay : ICustomerDisplay
{
    private readonly SerialDeviceOptions _options;

    public SerialPoleDisplay(SerialDeviceOptions options)
    {
        _options = options;
    }

    public Task ShowItemAsync(string name, decimal price, CancellationToken cancellationToken = default) =>
        SendFrameAsync(PoleDisplayFormatter.FormatItemFrame(name, price), cancellationToken);

    public Task ShowTotalAsync(decimal total, CancellationToken cancellationToken = default) =>
        SendFrameAsync(PoleDisplayFormatter.FormatTotalFrame(total), cancellationToken);

    public Task ClearAsync(CancellationToken cancellationToken = default) =>
        SendRawAsync(new byte[] { 0x0C }, cancellationToken); // FF clear display

    private Task SendFrameAsync(string frame40Chars, CancellationToken cancellationToken)
    {
        var bytes = new List<byte> { 0x0C }; // clear before writing
        bytes.AddRange(Encoding.ASCII.GetBytes(frame40Chars));
        return SendRawAsync(bytes.ToArray(), cancellationToken);
    }

    private Task SendRawAsync(byte[] payload, CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            if (string.IsNullOrWhiteSpace(_options.PortName))
                return;

            using var port = new SerialPort(
                _options.PortName.Trim(),
                _options.BaudRate,
                _options.Parity,
                _options.DataBits,
                _options.StopBits)
            {
                WriteTimeout = _options.ReadTimeoutMs
            };

            try
            {
                port.Open();
                port.Write(payload, 0, payload.Length);
            }
            catch
            {
                // Pole display is optional; never block checkout if unplugged
            }
        }, cancellationToken);
    }
}
