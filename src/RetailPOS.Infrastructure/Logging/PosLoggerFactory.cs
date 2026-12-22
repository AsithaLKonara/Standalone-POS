using Serilog;

namespace RetailPOS.Infrastructure.Logging;

public static class PosLoggerFactory
{
    public static ILogger CreateFileLogger(string logsDirectory, int retainedDays = 30)
    {
        Directory.CreateDirectory(logsDirectory);
        var logPath = Path.Combine(logsDirectory, "retailpos-.log");

        return new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.File(
                path: logPath,
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: retainedDays,
                shared: true,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {Message:lj}{NewLine}{Exception}")
            .CreateLogger();
    }
}
