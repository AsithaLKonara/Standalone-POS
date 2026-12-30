using System.Diagnostics;

namespace RetailPOS.Infrastructure.Database;

/// <summary>
/// Resolves runtime storage locations. On Windows this maps to C:\ProgramData\XONIT\RetailPOS\,
/// never inside Program Files.
/// </summary>
public sealed class AppDataPaths
{
    public string RootDirectory { get; }
    public string DatabaseDirectory => Path.Combine(RootDirectory, "Database");
    public string DatabasePath => Path.Combine(DatabaseDirectory, "retailpos.db");
    public string BackupsDirectory => Path.Combine(RootDirectory, "Backups");
    public string DailyBackupsDirectory => Path.Combine(BackupsDirectory, "daily");
    public string ManualBackupsDirectory => Path.Combine(BackupsDirectory, "manual");
    public string LogsDirectory => Path.Combine(RootDirectory, "Logs");
    public string ConfigDirectory => Path.Combine(RootDirectory, "Config");
    public string UpdatesDirectory => Path.Combine(RootDirectory, "Updates");

    public AppDataPaths(string? rootDirectory = null)
    {
        RootDirectory = string.IsNullOrWhiteSpace(rootDirectory)
            ? GetDefaultRootDirectory()
            : rootDirectory;
    }

    public void EnsureDirectoriesExist()
    {
        Directory.CreateDirectory(DatabaseDirectory);
        Directory.CreateDirectory(DailyBackupsDirectory);
        Directory.CreateDirectory(ManualBackupsDirectory);
        Directory.CreateDirectory(LogsDirectory);
        Directory.CreateDirectory(ConfigDirectory);
        Directory.CreateDirectory(UpdatesDirectory);
    }

    /// <summary>
    /// Best-effort Windows ACL repair granting BUILTIN\Users (SID *S-1-5-32-545) Full Control
    /// recursively so SQLite WAL never hits Error 8 (attempt to write a readonly database).
    /// </summary>
    public static bool TryRepairWindowsPermissions(string directoryPath)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(directoryPath))
            return false;

        try
        {
            if (!Directory.Exists(directoryPath))
                return false;

            var icaclsPath = Path.Combine(Environment.SystemDirectory, "icacls.exe");
            if (!File.Exists(icaclsPath))
                return false;

            var normalized = Path.GetFullPath(directoryPath).TrimEnd(Path.DirectorySeparatorChar);
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = icaclsPath,
                Arguments = $"\"{normalized}\" /grant \"*S-1-5-32-545:(OI)(CI)F\" /T /C /Q",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });

            if (process is null)
                return false;

            if (!process.WaitForExit(10_000))
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                return false;
            }

            return process.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private static string GetDefaultRootDirectory()
    {
        if (OperatingSystem.IsWindows())
        {
            var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            return Path.Combine(programData, "XONIT", "RetailPOS");
        }

        var localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localData))
        {
            localData = Path.GetTempPath();
        }
        return Path.Combine(localData, "XONIT", "RetailPOS");
    }
}
