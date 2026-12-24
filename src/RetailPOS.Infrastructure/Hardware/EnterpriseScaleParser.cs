using System.Globalization;

namespace RetailPOS.Infrastructure.Hardware;

public sealed record ScaleReading(bool IsValid, bool IsStable, decimal GrossWeightKg, decimal NetWeightKg, string Protocol, string? Error = null);

/// <summary>
/// Multi-protocol enterprise retail scale parser (Mettler Toledo MT-SICS, CAS, Digi, and generic ASCII).
/// Supports stability detection and tare weight deduction.
/// </summary>
public static class EnterpriseScaleParser
{
    public static ScaleReading Parse(string rawLine, string protocol = "AUTO", decimal tareKg = 0m, int decimalPlaces = 3)
    {
        if (string.IsNullOrWhiteSpace(rawLine))
            return new ScaleReading(false, false, 0m, 0m, protocol, "Empty scale reading.");

        var trimmed = rawLine.Trim();
        var upper = trimmed.ToUpperInvariant();
        var detectedProtocol = protocol.ToUpperInvariant();

        if (detectedProtocol == "AUTO")
        {
            if (upper.StartsWith("S S") || upper.StartsWith("S D") || upper.StartsWith("S +") || upper.StartsWith("S -"))
                detectedProtocol = "MT-SICS";
            else if (upper.StartsWith("ST,") || upper.StartsWith("US,"))
                detectedProtocol = "CAS";
            else
                detectedProtocol = "DIGI/ASCII";
        }

        // Stability flags: MT-SICS "S S" = stable, "S D" = dynamic; CAS "ST," = stable, "US," = unstable
        var isStable = true;
        if (detectedProtocol == "MT-SICS" && upper.StartsWith("S D"))
            isStable = false;
        else if (detectedProtocol == "CAS" && upper.StartsWith("US,"))
            isStable = false;

        if (!ScaleProtocolParser.TryParseWeight(trimmed, decimalPlaces, out var gross))
            return new ScaleReading(false, false, 0m, 0m, detectedProtocol, $"Could not parse weight from '{trimmed}'.");

        var net = Math.Max(0m, Math.Round(gross - Math.Max(0m, tareKg), Math.Clamp(decimalPlaces, 0, 3), MidpointRounding.AwayFromZero));
        return new ScaleReading(true, isStable, gross, net, detectedProtocol);
    }

    public static string GetRequestWeightCommand(string protocol) =>
        protocol.ToUpperInvariant() switch
        {
            "MT-SICS" => "S\r\n",
            "CAS" => "W\r",
            "DIGI" => "\x05",
            _ => "W\r\n"
        };
}
