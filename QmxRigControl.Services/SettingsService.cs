using System.Text.Json;

namespace QmxRigControl.Services;

/// <summary>
/// Loads and saves <see cref="AppSettings"/> as JSON. Writes are atomic (temp file then replace) and
/// keep the previous file as settings.json.bak, so a crash mid-save can never lose settings (P4).
/// A missing or unreadable file gives defaults and is reported through <see cref="LastError"/>,
/// never thrown at startup (P6).
/// </summary>
public sealed class SettingsService(string filePath)
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public string FilePath { get; } = filePath;
    public string BackupPath => FilePath + ".bak";

    /// <summary>Why the last Load fell back to defaults, or null.</summary>
    public string? LastError { get; private set; }

    public static SettingsService ForCurrentUser() => new(AppPaths.SettingsFile);

    public AppSettings Load()
    {
        LastError = null;
        if (!File.Exists(FilePath))
            return new AppSettings();
        try
        {
            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), JsonOptions) ?? new AppSettings();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            LastError = $"Could not read {FilePath}: {ex.Message}. Using defaults; the file was left untouched.";
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        string dir = Path.GetDirectoryName(FilePath) ?? ".";
        Directory.CreateDirectory(dir);
        string temp = FilePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, JsonOptions));
        if (File.Exists(FilePath))
            File.Replace(temp, FilePath, BackupPath);
        else
            File.Move(temp, FilePath);
    }
}

public static class SettingsServiceExtensions
{
    /// <summary>Save, and report instead of throw (background/teardown paths — P6).</summary>
    public static bool TrySave(this SettingsService service, AppSettings settings)
    {
        try { service.Save(settings); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}
