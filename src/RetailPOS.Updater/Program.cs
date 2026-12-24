using RetailPOS.Updater;

// XONIT Retail POS — Standalone Signed Update Runner
// Usage: RetailPOS.Updater <manifest.json> <package.zip> <publicKey.pem> <installDir> <dbPath> [--skip-process-check]
if (args.Length < 5)
{
    Console.WriteLine("Usage: RetailPOS.Updater <manifest.json> <package.zip> <publicKey.pem> <installDir> <dbPath> [--skip-process-check]");
    return 1;
}

var skipProcessCheck = args.Length > 5 && string.Equals(args[5], "--skip-process-check", StringComparison.OrdinalIgnoreCase);

try
{
    var result = UpdateApplier.ApplyUpdate(args[0], args[1], args[2], args[3], args[4], skipProcessCheck);
    if (result.ExitCode == 0)
        Console.WriteLine(result.Message);
    else
        Console.Error.WriteLine(result.Message);
    return result.ExitCode;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"FAILED: {ex.Message}");
    return 99;
}
