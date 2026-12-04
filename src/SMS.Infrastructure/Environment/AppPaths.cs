using SMS.Application.Abstractions;

namespace SMS.Infrastructure.Environment;

/// <summary>
/// Installed mode : %ProgramData%\SchoolManagementSystem  (the installer creates it and grants Users modify rights).
/// Portable mode  : &lt;exe folder&gt;\Data  (selected when a file named portable.flag sits next to the exe).
/// The production database is never stored in the installation folder.
/// </summary>
public sealed class AppPaths : IAppPaths
{
    public const string InstalledFolderName = "SchoolManagementSystem";
    public const string PortableMarkerFile = "portable.flag";

    public AppPaths(string root, bool isPortable)
    {
        Root = root;
        IsPortable = isPortable;
    }

    public static AppPaths Resolve()
    {
        var exeDir = AppContext.BaseDirectory;
        if (File.Exists(Path.Combine(exeDir, PortableMarkerFile)))
            return new AppPaths(Path.Combine(exeDir, "Data"), isPortable: true);

        var programData = System.Environment.GetFolderPath(System.Environment.SpecialFolder.CommonApplicationData);
        return new AppPaths(Path.Combine(programData, InstalledFolderName), isPortable: false);
    }

    public bool IsPortable { get; }
    public string Root { get; }
    public string Database => Path.Combine(Root, "Database");
    public string DatabaseFile => Path.Combine(Database, "sms.db");
    public string Backups => Path.Combine(Root, "Backups");
    public string Logs => Path.Combine(Root, "Logs");
    public string Reports => Path.Combine(Root, "Reports");
    public string Exports => Path.Combine(Root, "Exports");
    public string Attachments => Path.Combine(Root, "Attachments");

    public void EnsureCreated()
    {
        foreach (var dir in new[] { Root, Database, Backups, Logs, Reports, Exports, Attachments })
        {
            try
            {
                Directory.CreateDirectory(dir);
                var probe = Path.Combine(dir, $".write-test-{Guid.NewGuid():N}");
                File.WriteAllText(probe, "x");
                File.Delete(probe);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                throw new InvalidOperationException(
                    $"The application cannot read and write the data folder '{dir}'. " +
                    "Check the folder permissions or reinstall the application. " + ex.Message, ex);
            }
        }
    }
}
