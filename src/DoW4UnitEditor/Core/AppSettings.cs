using System.Text.Json;

namespace DoW4UnitEditor.Core;

/// <summary>
/// Portable settings: everything lives next to the .exe (no registry, no AppData).
/// </summary>
public sealed class AppSettings
{
    public string GameFolder { get; set; }
    public string ProfilePath { get; set; }

    public static string AppFolder => AppContext.BaseDirectory;
    public static string SettingsPath => Path.Combine(AppFolder, "settings.json");
    public static string CachePath => Path.Combine(AppFolder, "data_cache.jsonl.gz");
    public static string ProfilesFolder => Path.Combine(AppFolder, "profiles");
    public static string AutosavePath => Path.Combine(ProfilesFolder, "_autosave.txt");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath)) ?? new AppSettings();
        }
        catch { /* broken settings file -> start fresh */ }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { /* read-only folder: settings are just not remembered */ }
    }

    public static bool LooksLikeGameFolder(string folder) =>
        !string.IsNullOrEmpty(folder) && File.Exists(Path.Combine(folder, "version.txt"))
        && Directory.Exists(Path.Combine(folder, "Addressables"));
}
