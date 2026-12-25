namespace QmxRigControl.Services;

/// <summary>
/// Where QmxRigControl keeps its settings: the operating system's per-user app-data folder, never
/// Documents (which OneDrive/iCloud may sync) — STACK-DOTNET.md. Windows %APPDATA%\QmxRigControl;
/// macOS ~/Library/Application Support/QmxRigControl; Linux ~/.config/QmxRigControl.
/// </summary>
public static class AppPaths
{
    public const string FolderName = "QmxRigControl";
    public const string SettingsFileName = "settings.json";

    public static string SettingsFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.Create),
        FolderName);

    public static string SettingsFile => Path.Combine(SettingsFolder, SettingsFileName);

    /// <summary>The log database (decision C): beside the settings, never in Documents, because a
    /// cloud-synced folder can copy a SQLite file half-written.</summary>
    public static string LogDatabaseFile => Path.Combine(SettingsFolder, "log", "qmxrigcontrol-log.sqlite");

    /// <summary>Where people look for files: the ADIF journal and exports. Documents/QmxRigControl/Logs,
    /// or the settings folder when the system has no Documents folder (.NET returns "" for it on some
    /// Linux systems — standard 1.4.0).</summary>
    public static string LogFilesFolder
    {
        get
        {
            string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            return string.IsNullOrEmpty(docs)
                ? Path.Combine(SettingsFolder, "Logs")
                : Path.Combine(docs, FolderName, "Logs");
        }
    }
}
