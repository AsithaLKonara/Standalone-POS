using System.IO.Compression;
using System.Text.Json;
using RetailPOS.Updater.Verification;

// XONIT Retail POS — Standalone Signed Update Runner
// Usage: RetailPOS.Updater <manifest.json> <package.zip> <publicKey.pem> <installDir> <dbPath>
if (args.Length < 5)
{
    Console.WriteLine("Usage: RetailPOS.Updater <manifest.json> <package.zip> <publicKey.pem> <installDir> <dbPath>");
    return 1;
}

var manifestPath = args[0];
var packagePath = args[1];
var publicKeyPath = args[2];
var installDir = args[3];
var dbPath = args[4];

try
{
    var manifest = JsonSerializer.Deserialize<UpdateManifest>(File.ReadAllText(manifestPath))
        ?? throw new InvalidOperationException("Invalid update manifest JSON.");
    var packageBytes = File.ReadAllBytes(packagePath);
    var publicKeyPem = File.ReadAllText(publicKeyPath);

    if (!PackageVerifier.VerifyPackageHash(packageBytes, manifest.Sha256))
    {
        Console.Error.WriteLine("ABORTED: Package SHA-256 hash mismatch.");
        return 2;
    }

    if (!PackageVerifier.VerifySignature(packageBytes, manifest.Signature, publicKeyPem))
    {
        Console.Error.WriteLine("ABORTED: Package digital signature verification failed.");
        return 3;
    }

    var stamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss");
    var rollbackDir = Path.Combine(Path.GetTempPath(), $"xonit_rollback_{stamp}");
    Directory.CreateDirectory(rollbackDir);

    // Back up database before applying update
    if (File.Exists(dbPath))
    {
        File.Copy(dbPath, Path.Combine(rollbackDir, Path.GetFileName(dbPath)), overwrite: true);
    }

    // Extract verified package
    ZipFile.ExtractToDirectory(packagePath, installDir, overwriteFiles: true);
    Console.WriteLine($"SUCCESS: Updated to version {manifest.LatestVersion}.");
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"FAILED: {ex.Message}");
    return 99;
}
