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
