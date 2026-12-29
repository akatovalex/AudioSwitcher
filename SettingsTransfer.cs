using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AudioSwitch;

public static class SettingsStore
{
    private static readonly Regex EndpointIdRegex = new(
        @"^\{[0-9a-fA-F]{1,8}\.[0-9a-fA-F]{1,8}\.[0-9a-fA-F]{1,8}\.[0-9a-fA-F]{8}\}\.\{[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    public static bool IsValidEndpointId(string? deviceId) =>
        !string.IsNullOrEmpty(deviceId) && deviceId.Length <= 80 && EndpointIdRegex.IsMatch(deviceId) && !deviceId.EndsWith('\n');

    internal static string NormalizeMode(string? mode) =>
        mode is "Auto" or "Dynamic" or "Dark" or "Light" or "ViceCity" or "NewYear" ? mode : "Auto";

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
        try{return ReadFile(FilePath,false);}
        catch{return new AppSettings();}
    }

    private static AppSettings ReadFile(string path,bool importing)
    {
        using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(stream.Length is <=0 or >MaxSettingsFileBytes)throw new InvalidDataException("Invalid profile size");
        var bytes=new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        return Parse(bytes,importing);
    }

    internal static AppSettings Parse(byte[] bytes,bool importing)
    {
        if(bytes.Length>MaxSettingsFileBytes)throw new InvalidDataException("Profile is too large");
        int offset=bytes.AsSpan().StartsWith(System.Text.Encoding.UTF8.Preamble)?3:0;
        using var doc=JsonDocument.Parse(bytes.AsMemory(offset),new JsonDocumentOptions{MaxDepth=10});
        var root=doc.RootElement;
        if(root.ValueKind!=JsonValueKind.Object)throw new InvalidDataException("Expected a profile object");
        if(importing)
        {
            if(root.TryGetProperty("Format",out var format))
            {
                if(format.GetString()!="AudioSwitch.Settings" || root.GetProperty("Schema").GetInt32()!=1)
                    throw new InvalidDataException("Unknown profile version");
                root=root.GetProperty("Settings");
            }
            if(root.ValueKind!=JsonValueKind.Object || !root.TryGetProperty("Theme",out var theme) ||
                theme.ValueKind!=JsonValueKind.String || !root.TryGetProperty("UiScale",out var scale) ||
                scale.ValueKind!=JsonValueKind.Number || !root.TryGetProperty("Language",out var language) ||
                language.ValueKind!=JsonValueKind.String)
                throw new InvalidDataException("The file does not contain AudioSwitch preferences");
            var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var member in root.EnumerateObject())
                if(!names.Add(member.Name))throw new InvalidDataException("Duplicate preference");
        }
        var data=root.Deserialize<AppSettings>(JsonOptions)??throw new InvalidDataException("Empty profile");
        data.Scales ??= new();
        data.Displays = (data.Displays ?? new()).Where(k=>k.Key.Length <= 512 && k.Value!=null)
            .Take(48).ToDictionary(x=>x.Key,x=>x.Value);
        foreach(var scales in data.Displays.Values.Append(data.Scales))
        {
            static double? Clean(double? x)=>x is double n && double.IsFinite(n)?Math.Clamp(n,.8,1.8):null;
            scales.Common=Clean(scales.Common);scales.Mini=Clean(scales.Mini);
            scales.Main=Clean(scales.Main);scales.Tray=Clean(scales.Tray);
        }
        data.MiniHeight = LayoutOrder.ValidMiniHeight(data.MiniHeight);
        data.LastTab = data.LastTab is "Mixer" or "Output" or "Input" ? data.LastTab : "Mixer";
        data.UiScale = double.IsFinite(data.UiScale)
            ? Math.Clamp(Math.Round(data.UiScale, 2), 0.8, 1.8)
            : 1.2;
        data.Theme = NormalizeMode(data.Theme);
        data.IconStyle = IconPixels.Parse(data.IconStyle).ToString();
        data.NormalizeView();

        var cleanFavorites = new Dictionary<string, FavoriteEntry>(StringComparer.OrdinalIgnoreCase);
        if (data.Favorites != null)
        {
            foreach (var (id, entry) in data.Favorites)
            {
                if (cleanFavorites.Count >= MaxFavoritesCount)
                    break;
                if (!IsValidEndpointId(id) || entry == null)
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
        data.SavedWidth=Length(data.SavedWidth);
        data.SavedHeight=Length(data.SavedHeight);
        data.PlayerWidth=Length(data.PlayerWidth);
        data.PlayerHeight=Length(data.PlayerHeight);
        data.MiniDisplay=Display(data.MiniDisplay);
        data.NormalDisplay=Display(data.NormalDisplay);
        if(data.LastTrayTab is not ("Mini" or "Audio" or "Microphones" or "Mixer"))data.LastTrayTab="Mixer";
        return data;

        static double Length(double value)=>value>=0 && value<=32768?value:0;
        static SavedDisplay? Display(SavedDisplay? display)
        {
            if(display?.Id is not { Length:<=512 } || !double.IsFinite(display.X) || !double.IsFinite(display.Y))return null;
            display.X=Math.Clamp(display.X,0,1);display.Y=Math.Clamp(display.Y,0,1);
            if(!display.HasTile)display.TileWidth=display.TileHeight=0;
            return display;
        }
    }

    internal static byte[] ExportBytes(AppSettings settings)
    {
        // Last window visibility describes this Windows session, not a portable preference.
        var data=JsonSerializer.SerializeToNode(settings,JsonOptions)!.AsObject();
        data.Remove(nameof(AppSettings.LastWindowVisible));
        var profile=new {Format="AudioSwitch.Settings",Schema=1,Settings=data};
        var bytes=JsonSerializer.SerializeToUtf8Bytes(profile,JsonOptions);
        if(bytes.Length>MaxSettingsFileBytes)throw new InvalidDataException("Profile is too large");
        return bytes;
    }

    internal static void Export(string path,AppSettings settings)
    {
        if(!path.EndsWith(".json",StringComparison.OrdinalIgnoreCase) ||
           string.Equals(Path.GetFullPath(path),Path.GetFullPath(FilePath),StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Select a separate JSON file");
        WriteAtomic(path,ExportBytes(settings));
    }

    internal static AppSettings Import(string path,AppSettings current)
    {
        var settings=ReadFile(path,true);
        // A portable profile cannot change Windows login registration or enable logging.
        settings.LastWindowVisible=current.LastWindowVisible;
        settings.LaunchOnLogin=current.LaunchOnLogin;
        settings.LogErrors=current.LogErrors;
        settings.DetailedDiagnostics=current.DetailedDiagnostics;
        return settings;
    }

    internal static void SaveChecked(AppSettings settings)
    {
        var bytes=JsonSerializer.SerializeToUtf8Bytes(settings,JsonOptions);
        if(bytes.Length>MaxSettingsFileBytes)throw new InvalidDataException("Profile is too large");
        WriteAtomic(FilePath,bytes);
    }

    internal static void Backup(AppSettings settings)=>WriteAtomic(
        Path.Combine(Path.GetDirectoryName(FilePath)!,"before-import.json"),ExportBytes(settings));

    public static void Save(AppSettings settings)
    {
        try{SaveChecked(settings);}
        catch(Exception ex){System.Diagnostics.Trace.TraceError(ex.ToString());}
    }

    private static void WriteAtomic(string path,byte[] bytes)
    {
        string? tempPath=null;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            tempPath=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            using (var stream=new FileStream(tempPath,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk:true);
            }
            File.Move(tempPath,path,overwrite:true);
        }
        finally
        {
            if(tempPath!=null)try{File.Delete(tempPath);}catch{}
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
            if (IsValidEndpointId(id) && seen.Add(id))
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
