using System.Diagnostics;
using RetailPOS.Updater;

// XONIT Retail POS — Standalone Signed Update Runner
// Usage: RetailPOS.Updater <manifest.json> <package.zip> <publicKey.pem> <installDir> <dbPath> [--skip-process-check] [--restart]
if (args.Length < 5)
{
    Console.WriteLine("Usage: RetailPOS.Updater <manifest.json> <package.zip> <publicKey.pem> <installDir> <dbPath> [--skip-process-check] [--restart]");
    return 1;
}

var flags = args.Skip(5).ToHashSet(StringComparer.OrdinalIgnoreCase);
var skipProcessCheck = flags.Contains("--skip-process-check");
var shouldRestart = flags.Contains("--restart");

try
{
    var result = UpdateApplier.ApplyUpdate(args[0], args[1], args[2], args[3], args[4], skipProcessCheck);
    WriteLastUpdateResult(args[4], args[0], result);
    if (result.ExitCode == 0)
    {
        Console.WriteLine(result.Message);
        if (shouldRestart)
        {
            var exePath = Path.Combine(args[3], "XONIT.RetailPOS.exe");
            if (File.Exists(exePath))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = exePath,
                    WorkingDirectory = args[3],
                    UseShellExecute = true
                });
            }
        }
    }
    else
    {
        Console.Error.WriteLine(result.Message);
    }
    return result.ExitCode;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"FAILED: {ex.Message}");
    return 99;
}

static void WriteLastUpdateResult(string dbPath, string manifestPath, UpdateApplyResult result)
{
    try
    {
        var dbDir = Path.GetDirectoryName(dbPath);
        if (string.IsNullOrWhiteSpace(dbDir)) return;
        var rootDir = Directory.GetParent(dbDir)?.FullName ?? dbDir;
        var updatesDir = Path.Combine(rootDir, "Updates");
        Directory.CreateDirectory(updatesDir);

        string toVersion = "unknown";
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(manifestPath));
            if (doc.RootElement.TryGetProperty("latestVersion", out var v))
                toVersion = v.GetString() ?? toVersion;
        }
        catch { }

        var status = result.ExitCode switch
        {
            0 => "succeeded",
            5 => "rolled-back",
            _ => "failed"
        };

        var payload = System.Text.Json.JsonSerializer.Serialize(new
        {
            ToVersion = toVersion,
            Status = status,
            result.Message,
            ExecutedAtUtc = DateTime.UtcNow
        });
        File.WriteAllText(Path.Combine(updatesDir, "last_update_result.json"), payload);
    }
    catch { }
}
