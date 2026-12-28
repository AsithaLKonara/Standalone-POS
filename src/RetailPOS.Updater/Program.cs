using System.Diagnostics;
using RetailPOS.Updater;

// XONIT Retail POS — Standalone Signed Update Runner
// Usage: RetailPOS.Updater <manifest.json> <package.zip> <publicKey.pem> <installDir> <dbPath> [--skip-process-check] [--wait-for-exit] [--restart] [--parent-pid <pid>] [--from-version <ver>]
if (args.Length < 5)
{
    Console.WriteLine("Usage: RetailPOS.Updater <manifest.json> <package.zip> <publicKey.pem> <installDir> <dbPath> [--skip-process-check] [--wait-for-exit] [--restart] [--parent-pid <pid>] [--from-version <ver>]");
    return 1;
}

var flags = args.Skip(5).ToHashSet(StringComparer.OrdinalIgnoreCase);
var skipProcessCheck = flags.Contains("--skip-process-check");
var shouldRestart = flags.Contains("--restart");
var shouldWaitForExit = flags.Contains("--wait-for-exit") || shouldRestart;

int? parentPid = null;
string? fromVersion = null;
for (var i = 5; i < args.Length; i++)
{
    if (string.Equals(args[i], "--parent-pid", StringComparison.OrdinalIgnoreCase))
    {
        if (i + 1 < args.Length && int.TryParse(args[i + 1], out var parsedPid) && parsedPid > 0)
        {
            parentPid = parsedPid;
            i++;
        }
    }
    else if (args[i].StartsWith("--parent-pid=", StringComparison.OrdinalIgnoreCase))
    {
        var rawPid = args[i]["--parent-pid=".Length..];
        if (int.TryParse(rawPid, out var parsedPid) && parsedPid > 0)
        {
            parentPid = parsedPid;
        }
    }
    else if (string.Equals(args[i], "--from-version", StringComparison.OrdinalIgnoreCase))
    {
        if (i + 1 < args.Length && !string.IsNullOrWhiteSpace(args[i + 1]))
        {
            fromVersion = args[i + 1].Trim();
            i++;
        }
    }
    else if (args[i].StartsWith("--from-version=", StringComparison.OrdinalIgnoreCase))
    {
        var rawFrom = args[i]["--from-version=".Length..].Trim();
        if (!string.IsNullOrWhiteSpace(rawFrom))
        {
            fromVersion = rawFrom;
        }
    }
}

var installDir = args[3].Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
var dbPath = args[4].Trim();

void LogLine(string message)
{
    Console.WriteLine(message);
    try
    {
        var dbDir = Path.GetDirectoryName(dbPath);
        var rootDir = string.IsNullOrWhiteSpace(dbDir) ? Path.GetTempPath() : (Directory.GetParent(dbDir)?.FullName ?? dbDir);
        var logDir = Path.Combine(rootDir, "Updates");
        Directory.CreateDirectory(logDir);
        File.AppendAllText(Path.Combine(logDir, "updater.log"), $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}");
    }
    catch { }
}

Console.Title = "XONIT Retail POS — Software Updater";
LogLine("============================================");
LogLine("   XONIT Retail POS — Software Updater");
LogLine("============================================");
LogLine($"InstallDir: {installDir}");

try
{
    if (!skipProcessCheck && shouldWaitForExit && UpdateApplier.IsTargetProcessRunning(parentPid: parentPid))
    {
        LogLine("Waiting for XONIT Retail POS to close...");
        if (!UpdateApplier.WaitForTargetProcessExit("XONIT.RetailPOS", timeoutMs: 15000, parentPid: parentPid))
        {
            var abortResult = new UpdateApplyResult(4, "ABORTED: Target process did not exit within the wait timeout.");
            WriteLastUpdateResult(dbPath, args[0], abortResult, fromVersion);
            LogLine(abortResult.Message);
            return 4;
        }
    }

    var result = UpdateApplier.ApplyUpdate(args[0], args[1], args[2], installDir, dbPath, skipProcessCheck, parentPid);
    WriteLastUpdateResult(dbPath, args[0], result, fromVersion);
    if (result.ExitCode == 0)
    {
        LogLine(result.Message);
        if (shouldRestart)
        {
            var exePath = Path.Combine(installDir, "XONIT.RetailPOS.exe");
            if (File.Exists(exePath))
            {
                LogLine($"Restarting XONIT Retail POS ({exePath})...");
                Process.Start(new ProcessStartInfo
                {
                    FileName = exePath,
                    WorkingDirectory = installDir,
                    UseShellExecute = true
                });
                Thread.Sleep(600);
            }
            else
            {
                LogLine($"WARNING: Executable not found at {exePath}");
                Thread.Sleep(4000);
            }
        }
    }
    else
    {
        LogLine(result.Message);
        Thread.Sleep(4000);
    }
    return result.ExitCode;
}
catch (Exception ex)
{
    LogLine($"FAILED: {ex.Message}");
    Thread.Sleep(4000);
    return 99;
}

static void WriteLastUpdateResult(string dbPath, string manifestPath, UpdateApplyResult result, string? fromVersion = null)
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
            if (doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object)
            {
                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    if (string.Equals(prop.Name, "latestVersion", StringComparison.OrdinalIgnoreCase) &&
                        prop.Value.ValueKind == System.Text.Json.JsonValueKind.String)
                    {
                        var val = prop.Value.GetString();
                        if (!string.IsNullOrWhiteSpace(val))
                            toVersion = val.Trim();
                        break;
                    }
                }
            }
        }
        catch { }

        var status = result.ExitCode switch
        {
            0 => "succeeded",
            5 => "rolled-back",
            _ => "failed"
        };

        var payload = System.Text.Json.JsonSerializer.Serialize(
            new
            {
                FromVersion = string.IsNullOrWhiteSpace(fromVersion) ? null : fromVersion.Trim(),
                ToVersion = toVersion,
                Status = status,
                result.Message,
                ExecutedAtUtc = DateTime.UtcNow
            },
            new System.Text.Json.JsonSerializerOptions
            {
                DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
            });
        File.WriteAllText(Path.Combine(updatesDir, "last_update_result.json"), payload);
    }
    catch { }
}
