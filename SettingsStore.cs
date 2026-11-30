using System.IO;
using System.Text.Json;

namespace AudioSwitch;

public sealed class FavoriteEntry
{
    public string Title { get; set; } = string.Empty;
    public string Subtitle { get; set; } = string.Empty;
    public EDataFlow Flow { get; set; }
}

public sealed class AppSettings
{
    public int? WindowX { get; set; }
    public int? WindowY { get; set; }
    public string LastTab { get; set; } = "Mixer";
    public double UiScale { get; set; } = 1.0;
    public Dictionary<string, FavoriteEntry> Favorites { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public static class SettingsStore
{
    private const long MaxSettingsFileBytes = 512 * 1024;
    private const int MaxFavoritesCount = 100;

    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AudioSwitch",
        "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        MaxDepth = 8
    };

    public static AppSettings Load()
    {
        try
        {
            var fi = new FileInfo(FilePath);
            if (!fi.Exists || fi.Length > MaxSettingsFileBytes)
                return new AppSettings();

            string json = File.ReadAllText(FilePath);
            var data = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            if (data == null)
                return new AppSettings();

            data.LastTab = data.LastTab is "Mixer" or "Output" or "Input" ? data.LastTab : "Mixer";
            data.UiScale = double.IsFinite(data.UiScale)
                ? Math.Clamp(Math.Round(data.UiScale, 2), 0.8, 1.8)
                : 1.0;

            var cleanFavorites = new Dictionary<string, FavoriteEntry>(StringComparer.OrdinalIgnoreCase);
            if (data.Favorites != null)
            {
                foreach (var (id, entry) in data.Favorites)
                {
                    if (cleanFavorites.Count >= MaxFavoritesCount)
                        break;
                    if (!AudioManager.IsValidEndpointId(id) || entry == null)
                        continue;

                    cleanFavorites[id] = new FavoriteEntry
                    {
                        Title = Truncate(entry.Title, 128),
                        Subtitle = Truncate(entry.Subtitle, 128),
                        Flow = entry.Flow == EDataFlow.eCapture ? EDataFlow.eCapture : EDataFlow.eRender
                    };
                }
            }

            data.Favorites = cleanFavorites;
            return data;
        }
        catch
        {
            return new AppSettings();
        }
    }

    public static void Save(AppSettings settings)
    {
        try
        {
            string? dir = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            string tempPath = FilePath + ".tmp";
            File.WriteAllText(tempPath, JsonSerializer.Serialize(settings, JsonOptions));
            File.Move(tempPath, FilePath, overwrite: true);
        }
        catch { }
    }

    private static string Truncate(string? value, int maxLen)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        return value.Length <= maxLen ? value : value[..maxLen];
    }
}