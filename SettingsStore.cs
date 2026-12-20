using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace AudioSwitch;

public static class SettingsStore
{
    private const long MaxSettingsFileBytes = 512 * 1024;
    private const int MaxFavoritesCount = 100;
    private const int MaxOrderEntries = 100;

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
            using var stream = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > MaxSettingsFileBytes) return new AppSettings();
            byte[] bytes = new byte[(int)stream.Length];
            stream.ReadExactly(bytes);
            var data = JsonSerializer.Deserialize<AppSettings>(bytes, JsonOptions);
            if (data == null)
                return new AppSettings();

            data.Scales ??= new();
            data.Displays = (data.Displays ?? new()).Where(k=>k.Key.Length <= 512 && k.Value!=null)
                .Take(48).ToDictionary(x=>x.Key,x=>x.Value);
            data.MiniHeight = LayoutOrder.ValidMiniHeight(data.MiniHeight);
            data.LastTab = data.LastTab is "Mixer" or "Output" or "Input" ? data.LastTab : "Mixer";
            data.UiScale = double.IsFinite(data.UiScale)
                ? Math.Clamp(Math.Round(data.UiScale, 2), 0.8, 1.8)
                : 1.0;
            data.Theme = ThemeManager.NormalizeMode(data.Theme);
            data.IconStyle = IconPixels.Parse(data.IconStyle).ToString();
            data.Language = string.Equals(data.Language, "EN", StringComparison.OrdinalIgnoreCase) ? "EN" : "RU";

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
            data.RenderOrder = SanitizeEndpointList(data.RenderOrder);
            data.CaptureOrder = SanitizeEndpointList(data.CaptureOrder);
            data.FavoriteApps = SanitizeAppKeyList(data.FavoriteApps);
            data.HiddenApps = SanitizeAppKeyList(data.HiddenApps);
            data.AppOrder = SanitizeAppKeyList(data.AppOrder);
            return data;
        }
        catch
        {
            return new AppSettings();
        }
    }

    public static void Save(AppSettings settings)
    {
        string? tempPath = null;
        try
        {
            string? dir = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(settings, JsonOptions);
            if (bytes.Length > MaxSettingsFileBytes) return;
            tempPath = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            File.Move(tempPath, FilePath, overwrite: true);
        }
        catch (Exception ex) { System.Diagnostics.Trace.TraceError(ex.ToString()); }
        finally
        {
            if (tempPath != null) { try { File.Delete(tempPath); } catch { } }
        }
    }

    private static List<string> SanitizeEndpointList(List<string>? source)
    {
        var result = new List<string>();
        if (source == null) return result;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string id in source)
        {
            if (result.Count >= MaxOrderEntries) break;
            if (AudioManager.IsValidEndpointId(id) && seen.Add(id))
                result.Add(id);
        }
        return result;
    }

    private static List<string> SanitizeAppKeyList(List<string>? source)
    {
        var result = new List<string>();
        if (source == null) return result;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string raw in source)
        {
            if (result.Count >= MaxOrderEntries) break;
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string clean = Truncate(raw.Trim().ToLowerInvariant(), 96);
            if (seen.Add(clean))
                result.Add(clean);
        }
        return result;
    }

    private static string Truncate(string? value, int maxLen)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        return value.Length <= maxLen ? value : value[..maxLen];
    }
}

public static class StartupManager
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppValueName = "AudioSwitch";

    public static bool CanRegister => GetSafeExePath() != null;

    // Only an absent preference is migrated. Never rewrite a registered path
    // or override a subsequent change made in Windows at every launch.
    internal static void Initialize(AppSettings settings)
    {
        if (settings.LaunchOnLogin.HasValue || !CanRegister) return;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
            if (BlockedByWindows()) settings.LaunchOnLogin=false;
            else if (key?.GetValue(AppValueName)!=null) settings.LaunchOnLogin=IsEnabled();
            else settings.LaunchOnLogin = SetEnabled(true);
            SettingsStore.Save(settings);
        }
        catch (Exception) { }
    }

    internal static bool BlockedByWindows()
    {
        try
        {
            using var approved=Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run");
            return approved?.GetValue(AppValueName) is byte[] {Length:>0} state && state[0] is 3 or 7;
        }
        catch (Exception) {return false;}
    }

    public static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            if (key?.GetValue(AppValueName) is not string raw || string.IsNullOrWhiteSpace(raw))
                return false;

            string trimmed = raw.Trim();
            string? currentExe = GetSafeExePath();
            if (currentExe == null)
                return false;

            return string.Equals(trimmed, $"\"{currentExe}\" --tray", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, $"\"{currentExe}\"", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public static bool SetEnabled(bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            if (key == null) return false;

            if (!enable)
            {
                key.DeleteValue(AppValueName, throwOnMissingValue: false);
                return true;
            }

            string? exePath = GetSafeExePath();
            if (exePath == null) return false;

            key.SetValue(AppValueName, $"\"{exePath}\" --tray", RegistryValueKind.String);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string? GetSafeExePath()
    {
        string? path = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(path)) return null;
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal)) return null;
        if (!path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return null;
        if (Path.GetFileName(path).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase)) return null;
        if (!File.Exists(path)) return null;
        return Path.GetFullPath(path);
    }
}