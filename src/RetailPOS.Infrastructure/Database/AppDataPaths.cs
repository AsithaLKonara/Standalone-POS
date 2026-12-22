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
