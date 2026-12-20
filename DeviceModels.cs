namespace AudioSwitch;

public enum EDataFlow { eRender = 0, eCapture = 1, eAll = 2 }
public enum ERole { eConsole = 0, eMultimedia = 1, eCommunications = 2 }
public enum AudioSessionState { Inactive = 0, Active = 1, Expired = 2 }

public enum DeviceStatus
{
    Active,
    Disabled,
    Unplugged,
    NotPresent
}

public sealed record AudioDeviceInfo
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Subtitle { get; init; }
    public bool IsDefault { get; init; }
    public bool IsDefaultCommunications { get; init; }
    public bool IsFavorite { get; init; }
    public DeviceStatus Status { get; init; }
    public bool SupportsLoudnessEq { get; init; }
    public bool IsLoudnessEqEnabled { get; init; }

    public bool IsInput { get; init; }
    public bool IsActive => Status == DeviceStatus.Active;
    public bool CanEnable => Status == DeviceStatus.Disabled;
    public bool HasSubtitle => !string.IsNullOrEmpty(Subtitle);
    // The same row sizes are bound by both windows and used before WPF creates the containers.
    public double ActiveCardHeight => HasSubtitle ? 54 : 40;
    public double OfflineCardHeight => HasSubtitle ? 50 : 36;
    public string DragTooltip => Loc.Instance.DragReorderTooltip;
    public string LoudnessTooltip => IsLoudnessEqEnabled
        ? Loc.Instance.LoudnessOnTooltip
        : Loc.Instance.LoudnessOffTooltip;
    public string CommsTooltip => Loc.Instance.CommsDeviceTooltip;
    public string DisableTooltip => Loc.Instance.DisableDeviceTooltip;
    public string EnableTooltip => Loc.Instance.EnableDeviceTooltip;
    public string FavoriteTooltip => Loc.Instance.FavoriteTooltip;
    public string StatusBadge => Status switch
    {
        DeviceStatus.Disabled => Loc.Instance.StatusDisabled,
        DeviceStatus.Unplugged => Loc.Instance.StatusOffline,
        DeviceStatus.NotPresent => Loc.Instance.StatusOffline,
        _ => string.Empty
    };
}

public sealed record DeviceGroups(
    List<AudioDeviceInfo> Active,
    List<AudioDeviceInfo> Disabled)
{
    public static DeviceGroups WithDisabled(List<AudioDeviceInfo> active, List<AudioDeviceInfo> disabled) =>
        new(active, disabled.OrderByDescending(d => d.IsFavorite)
            .ThenBy(d => d.Title, StringComparer.CurrentCultureIgnoreCase).ToList());
}

public sealed class FavoriteEntry
{
    public string Title { get; set; } = string.Empty;
    public string Subtitle { get; set; } = string.Empty;
    public EDataFlow Flow { get; set; }
}

public sealed partial class AppSettings
{
    public int? WindowX { get; set; }
    public int? MiniX { get; set; }
    public int? MiniY { get; set; }
    public bool NormalMaximized { get; set; }
    public bool TrayQuickMenu { get; set; } = true;
    public bool MediaArtwork { get; set; } = true;
    public int? WindowY { get; set; }
    public string LastTab { get; set; } = "Mixer";
    public double UiScale { get; set; } = 1.0;
    public string Theme { get; set; } = "Auto";
    public string IconStyle { get; set; } = "Ring";
    public string Language { get; set; } = "RU";
    public bool ReverseOrder { get; set; }
    public bool DeviceMenu { get; set; }
    public bool ShowMiniButton { get; set; } = true;
    public bool MiniPlayer { get; set; }
    public double? MiniHeight { get; set; }
    public bool MediaCommands { get; set; } = true;
    public bool AlwaysOnTop { get; set; } = false;
    public bool MinimizeToTrayOnClose { get; set; } = true;
    public Dictionary<string, FavoriteEntry> Favorites { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> RenderOrder { get; set; } = new();
    public List<string> CaptureOrder { get; set; } = new();
    public List<string> FavoriteApps { get; set; } = new();
    public List<string> HiddenApps { get; set; } = new();
    public List<string> AppOrder { get; set; } = new();
}
