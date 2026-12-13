using System.Text.Json;

namespace RoNCT.Core.Configuration;

/// <summary>
/// Reads and writes config.json next to the executable. Corrupt files fall
/// back to defaults instead of throwing: a broken config must never stop the
/// app from starting (the file may also be edited by hand by users).
/// </summary>
public static class ConfigStore
{
    public const string FileName = "config.json";

    public static string ConfigPath(string baseDir) =>
        Path.Combine(baseDir, FileName);

    /// <summary>Loads the configuration, returning fresh defaults when the file is missing or unreadable.</summary>
    public static AppConfig Load(string baseDir)
    {
        var path = ConfigPath(baseDir);
        if (!File.Exists(path))
        {
            return new AppConfig();
        }

        try
        {
            return JsonSerializer.Deserialize<AppConfig>(
                File.ReadAllText(path)) ?? new AppConfig();
        }
        catch (JsonException)
        {
            return new AppConfig();
        }
    }

    public static void Save(AppConfig config, string baseDir)
    {
        Directory.CreateDirectory(baseDir);
        var json = JsonSerializer.Serialize(
            config, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(ConfigPath(baseDir), json);
    }
}
