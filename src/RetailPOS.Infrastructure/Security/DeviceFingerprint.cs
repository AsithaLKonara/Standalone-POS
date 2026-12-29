using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace RetailPOS.Infrastructure.Security;

public sealed record DeviceFingerprintInfo(string Fingerprint, bool IsLowEntropyFallback);

/// <summary>
/// Computes a stable, hardware/OS-bound Device Code (format: XDEV-XXXX-XXXX-XXXX-XXXX)
/// so copying the POS folder or SQLite database to another computer invalidates the license.
/// </summary>
public static class DeviceFingerprint
{
    private static readonly object SyncLock = new();
    private static string? _cachedDeviceCode;
    private static bool _cachedIsLowEntropyFallback;

    public static bool LastProbeUsedLowEntropyFallback { get; private set; }

    public static string GetCurrentDeviceCode()
    {
        lock (SyncLock)
        {
            ProbeAndCacheLocked(logger: null);
            return _cachedDeviceCode!;
        }
    }

    public static DeviceFingerprintInfo GetDeviceFingerprintInfo(Serilog.ILogger? logger = null)
    {
        lock (SyncLock)
        {
            ProbeAndCacheLocked(logger);
            return new DeviceFingerprintInfo(_cachedDeviceCode!, _cachedIsLowEntropyFallback);
        }
    }

    private static void ProbeAndCacheLocked(Serilog.ILogger? logger)
    {
        if (_cachedDeviceCode is null)
        {
            var (raw, isLowEntropyFallback) = CollectRawHardwareIdentifiers();
            _cachedDeviceCode = FormatFromRawSeed(raw);
            _cachedIsLowEntropyFallback = isLowEntropyFallback;
            LastProbeUsedLowEntropyFallback = isLowEntropyFallback;

            if (isLowEntropyFallback)
            {
                const string warningMessage =
                    "DeviceFingerprint: OS hardware identifiers were unavailable; falling back to low-entropy host/OS attributes (MachineName|OSDescription|OSArchitecture).";
                Trace.TraceWarning(warningMessage);
                logger?.Warning("{Message}", warningMessage);
            }
        }
        else
        {
            LastProbeUsedLowEntropyFallback = _cachedIsLowEntropyFallback;
            if (_cachedIsLowEntropyFallback && logger is not null)
            {
                logger.Warning("DeviceFingerprint: cached device code was derived using low-entropy host/OS fallback attributes.");
            }
        }
    }

    public static string FormatFromRawSeed(string rawSeed)
    {
        var normalized = (rawSeed ?? string.Empty).Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(normalized))
            normalized = "UNKNOWN-DEVICE";

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"XONIT-POS-DEVICE:{normalized}"));
        var hex = Convert.ToHexString(hash)[..16]; // 64-bit readable device code (16 hex chars)
        return $"XDEV-{hex[..4]}-{hex[4..8]}-{hex[8..12]}-{hex[12..16]}";
    }

    public static string NormalizeDeviceCode(string code)
    {
        if (string.IsNullOrWhiteSpace(code))
            return string.Empty;

        var clean = code.Trim().ToUpperInvariant().Replace(" ", string.Empty, StringComparison.Ordinal);
        return clean;
    }

    private static (string RawSeed, bool IsLowEntropyFallback) CollectRawHardwareIdentifiers()
    {
        var parts = new List<string>();

        if (OperatingSystem.IsWindows())
        {
            TryAdd(parts, "WIN-GUID", ReadWindowsMachineGuid());

            // Run all 3 WMI/CIM queries in a single PowerShell call so cold-boot HDD PCs
            // don't hit per-call timeouts and produce a different partial Device Code after restart.
            var (sysUuid, cpuId, boardSn) = ReadWindowsCimIdentifiers();
            TryAdd(parts, "SYS-UUID", sysUuid);
            TryAdd(parts, "CPU-ID", cpuId);
            TryAdd(parts, "BOARD-SN", boardSn);
        }
        else if (OperatingSystem.IsMacOS())
        {
            TryAdd(parts, "MAC-UUID", ReadMacPlatformUuid());
        }
        else
        {
            TryAdd(parts, "LINUX-ID", ReadLinuxMachineId());
        }

        // Fallback if OS commands are blocked by policy
        var isLowEntropyFallback = parts.Count == 0;
        if (isLowEntropyFallback)
        {
            TryAdd(parts, "HOST", Environment.MachineName);
            TryAdd(parts, "OS", RuntimeInformation.OSDescription);
            TryAdd(parts, "ARCH", RuntimeInformation.OSArchitecture.ToString());
        }

        return (string.Join("|", parts), isLowEntropyFallback);
    }

    private static void TryAdd(List<string> parts, string label, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        var clean = value.Trim();
        if (clean.Equals("None", StringComparison.OrdinalIgnoreCase)
            || clean.Equals("Default string", StringComparison.OrdinalIgnoreCase)
            || clean.Equals("To be filled by O.E.M.", StringComparison.OrdinalIgnoreCase))
            return;
        parts.Add($"{label}={clean}");
    }

    private static string? ReadWindowsMachineGuid()
    {
        // Use reg.exe so RetailPOS.Infrastructure stays cross-platform without Microsoft.Win32.Registry package
        var output = RunCommand("reg", @"query HKLM\SOFTWARE\Microsoft\Cryptography /v MachineGuid");
        if (string.IsNullOrWhiteSpace(output)) return null;

        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (line.StartsWith("MachineGuid", StringComparison.OrdinalIgnoreCase))
            {
                var tokens = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                return tokens.Length >= 3 ? tokens[^1] : null;
            }
        }
        return null;
    }

    private static string? ReadMacPlatformUuid()
    {
        var output = RunCommand("ioreg", "-rd1 -c IOPlatformExpertDevice");
        if (string.IsNullOrWhiteSpace(output)) return null;

        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (line.Contains("IOPlatformUUID", StringComparison.Ordinal))
            {
                var lastQuote = line.LastIndexOf('"');
                var prevQuote = lastQuote > 0 ? line.LastIndexOf('"', lastQuote - 1) : -1;
                if (prevQuote >= 0 && lastQuote > prevQuote)
                    return line[(prevQuote + 1)..lastQuote];
            }
        }
        return null;
    }

    private static string? ReadLinuxMachineId()
    {
        foreach (var path in new[] { "/etc/machine-id", "/var/lib/dbus/machine-id" })
        {
            if (File.Exists(path))
            {
                var text = File.ReadAllText(path).Trim();
                if (!string.IsNullOrEmpty(text)) return text;
            }
        }
        return null;
    }

    private static (string? SysUuid, string? CpuId, string? BoardSn) ReadWindowsCimIdentifiers()
    {
        const string script =
            "$u=(Get-CimInstance Win32_ComputerSystemProduct).UUID;" +
            "$c=(Get-CimInstance Win32_Processor | Select-Object -First 1).ProcessorId;" +
            "$b=(Get-CimInstance Win32_BaseBoard).SerialNumber;" +
            "Write-Output \"UUID=$u\"; Write-Output \"CPU=$c\"; Write-Output \"BOARD=$b\"";

        var output = RunCommand("powershell", $"-NoProfile -NonInteractive -Command \"{script}\"", timeoutMs: 12000);
        if (string.IsNullOrWhiteSpace(output))
        {
            // One retry on cold boot if WMI service was still starting up
            output = RunCommand("powershell", $"-NoProfile -NonInteractive -Command \"{script}\"", timeoutMs: 15000);
        }
        if (string.IsNullOrWhiteSpace(output))
            return (null, null, null);

        string? sysUuid = null, cpuId = null, boardSn = null;
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (line.StartsWith("UUID=", StringComparison.OrdinalIgnoreCase)) sysUuid = line[5..].Trim();
            else if (line.StartsWith("CPU=", StringComparison.OrdinalIgnoreCase)) cpuId = line[4..].Trim();
            else if (line.StartsWith("BOARD=", StringComparison.OrdinalIgnoreCase)) boardSn = line[6..].Trim();
        }
        return (sysUuid, cpuId, boardSn);
    }

    private static string? RunCommand(string fileName, string arguments, int timeoutMs = 5000) =>
        RunCommandAsync(fileName, arguments, timeoutMs).GetAwaiter().GetResult();

    private static async Task<string?> RunCommandAsync(string fileName, string arguments, int timeoutMs = 5000)
    {
        using var proc = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            }
        };

        var started = false;
        try
        {
            started = proc.Start();
            if (!started)
                return null;

            using var cts = new CancellationTokenSource(timeoutMs);
            var stdoutTask = proc.StandardOutput.ReadToEndAsync(cts.Token);
            var stderrTask = proc.StandardError.ReadToEndAsync(cts.Token);

            try
            {
                await proc.WaitForExitAsync(cts.Token).ConfigureAwait(false);
                var output = await stdoutTask.ConfigureAwait(false);
                await stderrTask.ConfigureAwait(false);
                return proc.ExitCode == 0 ? output.Trim() : null;
            }
            catch (OperationCanceledException)
            {
                try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
                try { await Task.WhenAll(stdoutTask, stderrTask).ConfigureAwait(false); } catch { }
                return null;
            }
        }
        catch
        {
            if (started)
            {
                try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
            }
            return null;
        }
    }
}
