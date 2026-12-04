using Serilog;
using Serilog.Events;

namespace SMS.Infrastructure.Environment;

public static class LoggingSetup
{
    /// <summary>
    /// Daily rolling file log, 30 days kept. EF Core / framework chatter is limited to warnings so SQL parameter values are not written.
    /// Callers must never log passwords, hashes, or personal data.
    /// </summary>
    public static ILogger CreateLogger(string logsDirectory) =>
        new LoggerConfiguration()
            .MinimumLevel.Information()
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            .WriteTo.File(
                Path.Combine(logsDirectory, "sms-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 30,
                shared: false,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {Message:lj}{NewLine}{Exception}")
            .CreateLogger();
}
