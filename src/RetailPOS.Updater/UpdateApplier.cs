using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using RetailPOS.Updater.Verification;

namespace RetailPOS.Updater;

public sealed record UpdateApplyResult(int ExitCode, string Message, string? RollbackDirectory = null);

public static class UpdateApplier
{
    public static bool IsTargetProcessRunning(string processName = "XONIT.RetailPOS", int? parentPid = null)
    {
        if (parentPid.HasValue)
        {
            try
            {
                using var proc = Process.GetProcessById(parentPid.Value);
                return !proc.HasExited;
            }
            catch (ArgumentException)
            {
                return false;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
            catch
            {
                return false;
            }
        }

        try
        {
            return Process.GetProcessesByName(processName).Length > 0;
        }
        catch
        {
            return false;
        }
    }

    public static bool WaitForTargetProcessExit(string processName = "XONIT.RetailPOS", int timeoutMs = 15000, int? parentPid = null)
    {
        var clampedTimeoutMs = Math.Max(0, timeoutMs);

        if (parentPid.HasValue)
        {
            try
            {
                using var proc = Process.GetProcessById(parentPid.Value);
                if (proc.HasExited)
                    return true;
                return proc.WaitForExit(clampedTimeoutMs);
            }
            catch (ArgumentException)
            {
                // Process has already exited.
                return true;
            }
            catch (InvalidOperationException)
            {
                return true;
            }
            catch
            {
                // Fall back to polling below if OS prevents WaitForExit on the handle.
            }
        }

        var deadline = Environment.TickCount64 + clampedTimeoutMs;
        while (IsTargetProcessRunning(processName, parentPid))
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
        bool skipProcessCheck = false,
        int? parentPid = null)
    {
        if (!skipProcessCheck && IsTargetProcessRunning(parentPid: parentPid))
        {
            var targetDesc = parentPid.HasValue
                ? $"parent process (PID {parentPid.Value})"
                : "XONIT.RetailPOS";
            return new UpdateApplyResult(4, $"ABORTED: {targetDesc} is currently running. Please close it before updating.");
        }

        Console.WriteLine("[1/3] Verifying SHA-256 hash and RSA digital signature...");

        var manifest = JsonSerializer.Deserialize<UpdateManifest>(
            File.ReadAllText(manifestPath),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidOperationException("Invalid update manifest JSON.");
        var packageHash = PackageVerifier.ComputeSha256HashFromFile(packagePath);
        var publicKeyPem = File.ReadAllText(publicKeyPath);

        if (!PackageVerifier.VerifyHash(packageHash, manifest.Sha256))
            return new UpdateApplyResult(2, "ABORTED: Package SHA-256 hash mismatch.");

        if (!PackageVerifier.VerifySignatureFromHash(packageHash, manifest.Signature, publicKeyPem))
            return new UpdateApplyResult(3, "ABORTED: Package digital signature verification failed.");

        var stamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff");
        var rollbackDir = Path.Combine(Path.GetTempPath(), $"xonit_rollback_{stamp}_{Guid.NewGuid().ToString("N")[..6]}");
        var dbBackupDir = Path.Combine(rollbackDir, "db");
        var appBackupDir = Path.Combine(rollbackDir, "app");
        Directory.CreateDirectory(dbBackupDir);
        Directory.CreateDirectory(appBackupDir);

        var succeeded = false;
        try
        {
            Console.WriteLine("[2/3] Backing up database and current application files...");
            var backedUpDbFiles = BackupDatabaseWithWalSidecars(dbPath, dbBackupDir);
            var (preExistingFiles, preExistingDirs) = BackupDirectoryRecursive(installDir, appBackupDir);

            try
            {
                Console.WriteLine($"[3/3] Installing XONIT Retail POS v{manifest.LatestVersion}...");
                ExtractZipSafely(packagePath, installDir);
                EnsureDatabasePermissionsForStandardUsers(dbPath);
                succeeded = true;
                return new UpdateApplyResult(0, $"SUCCESS: Updated to version {manifest.LatestVersion}.");
            }
            catch (Exception ex)
            {
                DeleteAddedEntries(installDir, preExistingFiles, preExistingDirs);
                RestoreDirectoryRecursive(appBackupDir, installDir);
                RestoreDatabaseWithWalSidecars(dbPath, dbBackupDir, backedUpDbFiles, installDir);
                EnsureDatabasePermissionsForStandardUsers(dbPath);
                return new UpdateApplyResult(5, $"ROLLED BACK: Update failed ({ex.Message}). Previous files and database were restored.", rollbackDir);
            }
        }
        finally
        {
            if (succeeded)
            {
                TryDeleteDirectory(rollbackDir);
            }
            PruneStaleRollbackDirectories(TimeSpan.FromDays(7), excludeDir: rollbackDir);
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
            var normalizedEntryName = entry.FullName
                .Replace('\\', Path.DirectorySeparatorChar)
                .Replace('/', Path.DirectorySeparatorChar);

            if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\') || string.IsNullOrEmpty(entry.Name))
            {
                var dirPath = Path.GetFullPath(Path.Combine(fullDestRoot, normalizedEntryName));
                if (!dirPath.StartsWith(fullDestRoot, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"Unsafe zip directory entry detected: {entry.FullName}");
                Directory.CreateDirectory(dirPath);
                continue;
            }

            var targetPath = Path.GetFullPath(Path.Combine(fullDestRoot, normalizedEntryName));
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
        if (!File.Exists(dbPath))
            return copied;

        var dbFileName = Path.GetFileName(dbPath);
        var backupDbPath = Path.Combine(backupDir, dbFileName);

        if (IsSqliteDatabaseFile(dbPath))
        {
            try
            {
                SqliteConnection.ClearAllPools();
                var srcConnStr = new SqliteConnectionStringBuilder
                {
                    DataSource = dbPath,
                    Mode = SqliteOpenMode.ReadWrite,
                    Pooling = false
                }.ToString();
                var dstConnStr = new SqliteConnectionStringBuilder
                {
                    DataSource = backupDbPath,
                    Mode = SqliteOpenMode.ReadWriteCreate,
                    Pooling = false
                }.ToString();

                using (var source = new SqliteConnection(srcConnStr))
                using (var destination = new SqliteConnection(dstConnStr))
                {
                    source.Open();
                    destination.Open();
                    source.BackupDatabase(destination);
                }

                SqliteConnection.ClearAllPools();
                copied.Add(dbFileName);
                return copied;
            }
            catch (SqliteException)
            {
                SqliteConnection.ClearAllPools();
                if (File.Exists(backupDbPath))
                {
                    try { File.Delete(backupDbPath); } catch { }
                }
            }
        }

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

    private static void RestoreDatabaseWithWalSidecars(
        string dbPath,
        string backupDir,
        IReadOnlyList<string> backedUpFiles,
        string? installDir = null)
    {
        var dbDir = Path.GetDirectoryName(dbPath);
        if (string.IsNullOrWhiteSpace(dbDir)) return;
        Directory.CreateDirectory(dbDir);

        SqliteConnection.ClearAllPools();
        DeleteWalSidecars(dbPath, installDir);

        var dbFileName = Path.GetFileName(dbPath);
        var backupDbPath = Path.Combine(backupDir, dbFileName);

        if (backedUpFiles.Count > 0 && IsSqliteDatabaseFile(backupDbPath))
        {
            try
            {
                if (File.Exists(dbPath) && !IsSqliteDatabaseFile(dbPath))
                    File.Delete(dbPath);

                var srcConnStr = new SqliteConnectionStringBuilder
                {
                    DataSource = backupDbPath,
                    Mode = SqliteOpenMode.ReadOnly,
                    Pooling = false
                }.ToString();
                var dstConnStr = new SqliteConnectionStringBuilder
                {
                    DataSource = dbPath,
                    Mode = SqliteOpenMode.ReadWriteCreate,
                    Pooling = false
                }.ToString();

                using (var source = new SqliteConnection(srcConnStr))
                using (var destination = new SqliteConnection(dstConnStr))
                {
                    source.Open();
                    destination.Open();
                    source.BackupDatabase(destination);
                }

                SqliteConnection.ClearAllPools();
                return;
            }
            catch (SqliteException)
            {
                SqliteConnection.ClearAllPools();
            }
        }

        foreach (var name in backedUpFiles)
        {
            var src = Path.Combine(backupDir, name);
            if (File.Exists(src))
                File.Copy(src, Path.Combine(dbDir, name), overwrite: true);
        }
    }

    private static void DeleteWalSidecars(string dbPath, string? installDir)
    {
        foreach (var suffix in new[] { "-wal", "-shm" })
        {
            var sidecar = dbPath + suffix;
            if (File.Exists(sidecar))
                File.Delete(sidecar);

            if (!string.IsNullOrWhiteSpace(installDir))
            {
                var installSidecar = Path.Combine(installDir, Path.GetFileName(dbPath) + suffix);
                if (!string.Equals(Path.GetFullPath(installSidecar), Path.GetFullPath(sidecar), StringComparison.OrdinalIgnoreCase) &&
                    File.Exists(installSidecar))
                {
                    File.Delete(installSidecar);
                }
            }
        }
    }

    private static bool IsSqliteDatabaseFile(string path)
    {
        if (!File.Exists(path)) return false;
        var info = new FileInfo(path);
        if (info.Length < 100) return false;

        ReadOnlySpan<byte> expectedHeader = "SQLite format 3\0"u8;
        Span<byte> header = stackalloc byte[16];
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (fs.Read(header) < 16) return false;
        return header.SequenceEqual(expectedHeader);
    }

    private static (HashSet<string> Files, HashSet<string> Directories) BackupDirectoryRecursive(string sourceDir, string backupDir)
    {
        var comparer = OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
        var preExistingFiles = new HashSet<string>(comparer);
        var preExistingDirs = new HashSet<string>(comparer);
        if (!Directory.Exists(sourceDir))
            return (preExistingFiles, preExistingDirs);

        foreach (var dir in Directory.EnumerateDirectories(sourceDir, "*", SearchOption.AllDirectories))
            preExistingDirs.Add(Path.GetRelativePath(sourceDir, dir));

        foreach (var file in Directory.EnumerateFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(sourceDir, file);
            preExistingFiles.Add(rel);
            var dest = Path.Combine(backupDir, rel);
            var parent = Path.GetDirectoryName(dest);
            if (!string.IsNullOrWhiteSpace(parent)) Directory.CreateDirectory(parent);
            File.Copy(file, dest, overwrite: true);
        }

        return (preExistingFiles, preExistingDirs);
    }

    private static void DeleteAddedEntries(
        string targetDir,
        IReadOnlySet<string> preExistingFiles,
        IReadOnlySet<string> preExistingDirs)
    {
        if (!Directory.Exists(targetDir)) return;

        foreach (var file in Directory.EnumerateFiles(targetDir, "*", SearchOption.AllDirectories).ToList())
        {
            var rel = Path.GetRelativePath(targetDir, file);
            if (!preExistingFiles.Contains(rel))
            {
                try { File.Delete(file); } catch { }
            }
        }

        foreach (var dir in Directory.EnumerateDirectories(targetDir, "*", SearchOption.AllDirectories)
            .OrderByDescending(d => d.Length)
            .ToList())
        {
            var rel = Path.GetRelativePath(targetDir, dir);
            if (!preExistingDirs.Contains(rel))
            {
                try
                {
                    if (!Directory.EnumerateFileSystemEntries(dir).Any())
                        Directory.Delete(dir);
                }
                catch { }
            }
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

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch
        {
        }
    }

    private static void PruneStaleRollbackDirectories(TimeSpan maxAge, string? excludeDir = null)
    {
        try
        {
            var tempRoot = Path.GetTempPath();
            var cutoffUtc = DateTime.UtcNow - maxAge;
            var excludedFullPath = string.IsNullOrWhiteSpace(excludeDir) ? null : Path.GetFullPath(excludeDir);

            foreach (var dir in Directory.EnumerateDirectories(tempRoot, "xonit_rollback_*"))
            {
                try
                {
                    if (excludedFullPath is not null &&
                        string.Equals(Path.GetFullPath(dir), excludedFullPath, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (Directory.GetLastWriteTimeUtc(dir) < cutoffUtc ||
                        Directory.GetCreationTimeUtc(dir) < cutoffUtc)
                    {
                        Directory.Delete(dir, recursive: true);
                    }
                }
                catch
                {
                }
            }
        }
        catch
        {
        }
    }

    private static void EnsureDatabasePermissionsForStandardUsers(string dbPath)
    {
        if (string.IsNullOrWhiteSpace(dbPath))
            return;

        var dbDir = Path.GetDirectoryName(dbPath);
        foreach (var suffix in new[] { "", "-wal", "-shm", "-journal" })
        {
            try
            {
                var path = dbPath + suffix;
                if (!File.Exists(path)) continue;
                var attrs = File.GetAttributes(path);
                if ((attrs & FileAttributes.ReadOnly) != 0)
                    File.SetAttributes(path, attrs & ~FileAttributes.ReadOnly);
            }
            catch
            {
            }
        }

        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(dbDir) || !Directory.Exists(dbDir))
            return;

        try
        {
            var dirAttrs = File.GetAttributes(dbDir);
            if ((dirAttrs & FileAttributes.ReadOnly) != 0)
                File.SetAttributes(dbDir, dirAttrs & ~FileAttributes.ReadOnly);
        }
        catch
        {
        }

        try
        {
            var icaclsPath = Path.Combine(Environment.SystemDirectory, "icacls.exe");
            if (!File.Exists(icaclsPath))
                return;

            var targetDir = Path.GetFullPath(dbDir).TrimEnd(Path.DirectorySeparatorChar);
            // If dbPath is inside C:\ProgramData\XONIT\RetailPOS\Database, repair the parent RetailPOS root recursively.
            var parent = Path.GetDirectoryName(targetDir);
            if (!string.IsNullOrWhiteSpace(parent) &&
                string.Equals(Path.GetFileName(targetDir), "Database", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(Path.GetFileName(parent), "RetailPOS", StringComparison.OrdinalIgnoreCase))
            {
                targetDir = parent.TrimEnd(Path.DirectorySeparatorChar);
            }

            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = icaclsPath,
                Arguments = $"\"{targetDir}\" /grant \"*S-1-5-32-545:(OI)(CI)F\" /T /C /Q",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            if (process is not null && !process.WaitForExit(10_000))
            {
                try { process.Kill(entireProcessTree: true); } catch { }
            }
        }
        catch
        {
        }
    }
}
