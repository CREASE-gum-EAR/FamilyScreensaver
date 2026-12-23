namespace FamilyScreensaver.Core;

/// <summary>
/// Absolute paths for app data. Never rely on the working directory: Windows launches .scr files from
/// an unpredictable location.
/// </summary>
public static class AppPaths
{
    /// <summary>Set this environment variable to an absolute folder to use separate data (for testing).</summary>
    public const string DataDirectoryOverride = "FAMILYSCREENSAVER_DATA_DIR";

    public static string DataDirectory { get; } = ResolveDataDirectory();

    private static string ResolveDataDirectory()
    {
        string? overridden = Environment.GetEnvironmentVariable(DataDirectoryOverride);
        if (!string.IsNullOrWhiteSpace(overridden) && Path.IsPathFullyQualified(overridden))
            return overridden;
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FamilyScreensaver");
    }

    public static string LogFile => Path.Combine(DataDirectory, "log.txt");
    public static string SettingsFile => Path.Combine(DataDirectory, "settings.json");
    public static string IndexFile => Path.Combine(DataDirectory, "index.json");
    public static string MarksFile => Path.Combine(DataDirectory, "marks.json");

    /// <summary>The last good copy of each calendar.</summary>
    public static string CalendarFolder => Path.Combine(DataDirectory, "calendars");
}
