using System.Text.Json;

namespace ClaudeUsageWidget;

/// <summary>
/// User preferences, persisted to %APPDATA%\ClaudeUsageWidget\settings.json.
/// Load never throws: a missing or unreadable file yields defaults.
/// </summary>
public sealed class WidgetSettings
{
    public bool NotifyOnBlockReset { get; set; } = true;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "ClaudeUsageWidget",
        "settings.json");

    public static WidgetSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                return JsonSerializer.Deserialize<WidgetSettings>(File.ReadAllText(FilePath), JsonOptions)
                       ?? new WidgetSettings();
            }
        }
        catch (Exception)
        {
            // Corrupt or unreadable settings: fall back to defaults.
        }
        return new WidgetSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, JsonOptions));
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (Exception)
        {
            // Preferences are best-effort; the in-memory value still applies for this session.
        }
    }
}
