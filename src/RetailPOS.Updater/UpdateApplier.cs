using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using RetailPOS.Updater.Verification;

namespace RetailPOS.Updater;

public sealed record UpdateApplyResult(int ExitCode, string Message, string? RollbackDirectory = null);

public static class UpdateApplier
{
    public static bool IsTargetProcessRunning(string processName = "XONIT.RetailPOS")
    {
        try
        {
            return Process.GetProcessesByName(processName).Length > 0;
        }
        catch
        {
            return false;
        }
    }

    public static bool WaitForTargetProcessExit(string processName = "XONIT.RetailPOS", int timeoutMs = 15000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (IsTargetProcessRunning(processName))
        {
            if (Environment.TickCount64 >= deadline)
                return false;
            Thread.Sleep(300);
        }
        return true;
    }

    public static UpdateApplyResult ApplyUpdate(
        string manifestPath,
        string packagePath,
        string publicKeyPath,
        string installDir,
        string dbPath,
        bool skipProcessCheck = false)
    {
        if (!skipProcessCheck && IsTargetProcessRunning())
            return new UpdateApplyResult(4, "ABORTED: XONIT.RetailPOS is currently running. Please close it before updating.");

        Console.WriteLine("[1/3] Verifying SHA-256 hash and RSA digital signature...");

        var manifest = JsonSerializer.Deserialize<UpdateManifest>(File.ReadAllText(manifestPath))
            ?? throw new InvalidOperationException("Invalid update manifest JSON.");
        var packageBytes = File.ReadAllBytes(packagePath);
        var publicKeyPem = File.ReadAllText(publicKeyPath);

        if (!PackageVerifier.VerifyPackageHash(packageBytes, manifest.Sha256))
            return new UpdateApplyResult(2, "ABORTED: Package SHA-256 hash mismatch.");

        if (!PackageVerifier.VerifySignature(packageBytes, manifest.Signature, publicKeyPem))
            return new UpdateApplyResult(3, "ABORTED: Package digital signature verification failed.");

        var stamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff");
        var rollbackDir = Path.Combine(Path.GetTempPath(), $"xonit_rollback_{stamp}");
        var dbBackupDir = Path.Combine(rollbackDir, "db");
        var appBackupDir = Path.Combine(rollbackDir, "app");
        Directory.CreateDirectory(dbBackupDir);
        Directory.CreateDirectory(appBackupDir);

        Console.WriteLine("[2/3] Backing up database and current application files...");
        var backedUpDbFiles = BackupDatabaseWithWalSidecars(dbPath, dbBackupDir);
        BackupDirectoryRecursive(installDir, appBackupDir);

        try
        {
            Console.WriteLine($"[3/3] Installing XONIT Retail POS v{manifest.LatestVersion}...");
            ExtractZipSafely(packagePath, installDir);
            return new UpdateApplyResult(0, $"SUCCESS: Updated to version {manifest.LatestVersion}.", rollbackDir);
        }
        catch (Exception ex)
        {
            RestoreDirectoryRecursive(appBackupDir, installDir);
            RestoreDatabaseWithWalSidecars(dbPath, dbBackupDir, backedUpDbFiles);
            return new UpdateApplyResult(5, $"ROLLED BACK: Update failed ({ex.Message}). Previous files and database were restored.", rollbackDir);
        }
    }

    public static void ExtractZipSafely(string zipPath, string destinationDir)
    {
        Directory.CreateDirectory(destinationDir);
        var fullDestRoot = Path.GetFullPath(destinationDir);
        if (!fullDestRoot.EndsWith(Path.DirectorySeparatorChar))
            fullDestRoot += Path.DirectorySeparatorChar;

        using var archive = ZipFile.OpenRead(zipPath);
        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name) && entry.FullName.EndsWith('/'))
            {
                var dirPath = Path.GetFullPath(Path.Combine(fullDestRoot, entry.FullName));
                if (!dirPath.StartsWith(fullDestRoot, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"Unsafe zip directory entry detected: {entry.FullName}");
                Directory.CreateDirectory(dirPath);
                continue;
            }

            var targetPath = Path.GetFullPath(Path.Combine(fullDestRoot, entry.FullName));
            if (!targetPath.StartsWith(fullDestRoot, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Zip-slip entry detected: {entry.FullName}");

            var targetParent = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrWhiteSpace(targetParent))
                Directory.CreateDirectory(targetParent);

            // Never fail trying to overwrite the currently running updater binary itself on Windows.
            var currentExe = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(currentExe) &&
                string.Equals(Path.GetFullPath(targetPath), Path.GetFullPath(currentExe), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            entry.ExtractToFile(targetPath, overwrite: true);
        }
    }

    private static List<string> BackupDatabaseWithWalSidecars(string dbPath, string backupDir)
    {
        var copied = new List<string>();
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            var src = dbPath + suffix;
            if (!File.Exists(src)) continue;
            var name = Path.GetFileName(src);
            File.Copy(src, Path.Combine(backupDir, name), overwrite: true);
            copied.Add(name);
        }
        return copied;
    }

    private static void RestoreDatabaseWithWalSidecars(string dbPath, string backupDir, IReadOnlyList<string> backedUpFiles)
    {
        var dbDir = Path.GetDirectoryName(dbPath);
        if (string.IsNullOrWhiteSpace(dbDir)) return;
        foreach (var name in backedUpFiles)
        {
            var src = Path.Combine(backupDir, name);
            if (File.Exists(src))
                File.Copy(src, Path.Combine(dbDir, name), overwrite: true);
        }
    }

    private static void BackupDirectoryRecursive(string sourceDir, string backupDir)
    {
        if (!Directory.Exists(sourceDir)) return;
        foreach (var file in Directory.EnumerateFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(sourceDir, file);
            var dest = Path.Combine(backupDir, rel);
            var parent = Path.GetDirectoryName(dest);
            if (!string.IsNullOrWhiteSpace(parent)) Directory.CreateDirectory(parent);
            File.Copy(file, dest, overwrite: true);
        }
    }

    private static void RestoreDirectoryRecursive(string backupDir, string targetDir)
    {
        if (!Directory.Exists(backupDir)) return;
        foreach (var file in Directory.EnumerateFiles(backupDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(backupDir, file);
            var dest = Path.Combine(targetDir, rel);
            var parent = Path.GetDirectoryName(dest);
            if (!string.IsNullOrWhiteSpace(parent)) Directory.CreateDirectory(parent);
            File.Copy(file, dest, overwrite: true);
        }
    }
}
