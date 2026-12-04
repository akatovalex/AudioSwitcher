using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace AudioSwitch;

public static class ThemeManager
{
    private static string _requestedMode = "Auto";
    private static bool _subscribed;

    public static event Action? ThemeChanged;

    public static void Initialize(string? mode)
    {
        _requestedMode = NormalizeMode(mode);
        ApplyResolvedTheme();

        if (!_subscribed)
        {
            SystemEvents.UserPreferenceChanged += OnSystemPreferenceChanged;
            _subscribed = true;
        }
    }

    public static void SetTheme(string? mode)
    {
        _requestedMode = NormalizeMode(mode);
        ApplyResolvedTheme();
    }

    public static void Shutdown()
    {
        if (_subscribed)
        {
            SystemEvents.UserPreferenceChanged -= OnSystemPreferenceChanged;
            _subscribed = false;
        }
    }

    public static string NormalizeMode(string? mode) =>
        mode is "Auto" or "Dark" or "Light" or "ViceCity" ? mode : "Auto";

    public static Brush GetBrush(string key) =>
        Application.Current.Resources[key] as Brush ?? Brushes.Transparent;

    private static void OnSystemPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (_requestedMode != "Auto") return;
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color)
            Application.Current?.Dispatcher.BeginInvoke(ApplyResolvedTheme);
    }

    private static bool IsWindowsLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", writable: false);
            if (key?.GetValue("AppsUseLightTheme") is int val)
                return val != 0;
        }
        catch { }

        return false;
    }

    private static void ApplyResolvedTheme()
    {
        string resolved = _requestedMode == "Auto"
            ? (IsWindowsLightTheme() ? "Light" : "Dark")
            : _requestedMode;

        switch (resolved)
        {
            case "Light":
                ApplyLightPalette();
                break;
            case "ViceCity":
                ApplyViceCityPalette();
                break;
            default:
                ApplyDarkPalette();
                break;
        }

        ThemeChanged?.Invoke();
    }

    private static void ApplyDarkPalette()
    {
        SetBrush("WindowBgBrush", "#111114");
        SetBrush("WindowBorderBrush", "#25252C");
        SetBrush("TopBarBgBrush", "#141418");
        SetBrush("TopBarBorderBrush", "#202026");
        SetBrush("PillTrackBgBrush", "#1C1C22");
        SetBrush("PillActiveBgBrush", "#2A2A30");
        SetBrush("CardBgBrush", "#18181C");
        SetBrush("CardBorderBrush", "#24242A");
        SetBrush("CardHoverBgBrush", "#202026");
        SetBrush("CardHoverBorderBrush", "#32323A");
        SetBrush("CardActiveBgBrush", "#14221D");
        SetBrush("CardActiveBorderBrush", "#1E4637");
        SetBrush("OfflineCardBgBrush", "#131317");
        SetBrush("OfflineCardBorderBrush", "#1F1F26");
        SetBrush("SubCardBgBrush", "#16161B");
        SetBrush("SubCardBorderBrush", "#222229");
        SetBrush("PopupBgBrush", "#18181D");
        SetBrush("PopupBorderBrush", "#2C2C35");
        SetBrush("BadgeBgBrush", "#1B1B22");
        SetBrush("DividerBrush", "#262630");
        SetBrush("HoverSurfaceBrush", "#25252E");
        SetBrush("SliderTrackBrush", "#27272F");
        SetBrush("SliderThumbFillBrush", "#F4F4F5");
        SetBrush("SliderThumbStrokeBrush", "#111114");
        SetBrush("ScrollThumbBrush", "#2D2D37");

        SetBrush("TextPrimaryBrush", "#FAFAFA");
        SetBrush("TextSecondaryBrush", "#E4E4E7");
        SetBrush("TextMutedBrush", "#71717A");
        SetBrush("TextSubtleBrush", "#52525B");
        SetBrush("DotInactiveBrush", "#3F3F46");

        SetBrush("AccentBrush", "#10B981");
        SetBrush("AccentSoftBgBrush", "#142921");
        SetBrush("AccentSoftBorderBrush", "#1E4637");
        SetBrush("AccentTextBrush", "#34D399");

        SetBrush("CommsAccentBrush", "#38BDF8");
        SetBrush("CommsSoftBgBrush", "#122330");

        SetBrush("StarAccentBrush", "#F59E0B");
        SetBrush("StarHoverBrush", "#FBBF24");

        SetBrush("DangerSoftBgBrush", "#2B1B1E");
        SetBrush("DangerAccentBrush", "#F87171");
    }

    private static void ApplyLightPalette()
    {
        SetBrush("WindowBgBrush", "#F4F5F7");
        SetBrush("WindowBorderBrush", "#D4D8E0");
        SetBrush("TopBarBgBrush", "#FFFFFF");
        SetBrush("TopBarBorderBrush", "#E5E7EB");
        SetBrush("PillTrackBgBrush", "#ECEEF2");
        SetBrush("PillActiveBgBrush", "#FFFFFF");
        SetBrush("CardBgBrush", "#FFFFFF");
        SetBrush("CardBorderBrush", "#E2E6ED");
        SetBrush("CardHoverBgBrush", "#F7F8FA");
        SetBrush("CardHoverBorderBrush", "#C7CFD9");
        SetBrush("CardActiveBgBrush", "#ECFDF5");
        SetBrush("CardActiveBorderBrush", "#6EE7B7");
        SetBrush("OfflineCardBgBrush", "#F9FAFB");
        SetBrush("OfflineCardBorderBrush", "#E5E7EB");
        SetBrush("SubCardBgBrush", "#FFFFFF");
        SetBrush("SubCardBorderBrush", "#E5E7EB");
        SetBrush("PopupBgBrush", "#FFFFFF");
        SetBrush("PopupBorderBrush", "#D1D5DB");
        SetBrush("BadgeBgBrush", "#ECEEF2");
        SetBrush("DividerBrush", "#E5E7EB");
        SetBrush("HoverSurfaceBrush", "#ECEEF2");
        SetBrush("SliderTrackBrush", "#D8DCE3");
        SetBrush("SliderThumbFillBrush", "#FFFFFF");
        SetBrush("SliderThumbStrokeBrush", "#059669");
        SetBrush("ScrollThumbBrush", "#C4CAD4");

        SetBrush("TextPrimaryBrush", "#111827");
        SetBrush("TextSecondaryBrush", "#1F2937");
        SetBrush("TextMutedBrush", "#6B7280");
        SetBrush("TextSubtleBrush", "#9CA3AF");
        SetBrush("DotInactiveBrush", "#CBD5E1");

        SetBrush("AccentBrush", "#059669");
        SetBrush("AccentSoftBgBrush", "#D1FAE5");
        SetBrush("AccentSoftBorderBrush", "#6EE7B7");
        SetBrush("AccentTextBrush", "#047857");

        SetBrush("CommsAccentBrush", "#0284C7");
        SetBrush("CommsSoftBgBrush", "#E0F2FE");

        SetBrush("StarAccentBrush", "#D97706");
        SetBrush("StarHoverBrush", "#F59E0B");

        SetBrush("DangerSoftBgBrush", "#FEE2E2");
        SetBrush("DangerAccentBrush", "#DC2626");
    }

    private static void ApplyViceCityPalette()
    {
        SetBrush("WindowBgBrush", "#140A24");
        SetBrush("WindowBorderBrush", "#4C1D7A");
        SetBrush("TopBarBgBrush", "#1C0E33");
        SetBrush("TopBarBorderBrush", "#3E1966");
        SetBrush("PillTrackBgBrush", "#271247");
        SetBrush("PillActiveBgBrush", "#FF2E97");
        SetBrush("CardBgBrush", "#1F1038");
        SetBrush("CardBorderBrush", "#3C1B66");
        SetBrush("CardHoverBgBrush", "#2A154D");
        SetBrush("CardHoverBorderBrush", "#FF2E97");
        SetBrush("CardActiveBgBrush", "#2B1142");
        SetBrush("CardActiveBorderBrush", "#00F0FF");
        SetBrush("OfflineCardBgBrush", "#170C2B");
        SetBrush("OfflineCardBorderBrush", "#2E164F");
        SetBrush("SubCardBgBrush", "#1D0E35");
        SetBrush("SubCardBorderBrush", "#381A61");
        SetBrush("PopupBgBrush", "#1B0D33");
        SetBrush("PopupBorderBrush", "#FF2E97");
        SetBrush("BadgeBgBrush", "#2D1452");
        SetBrush("DividerBrush", "#3F1D6B");
        SetBrush("HoverSurfaceBrush", "#311859");
        SetBrush("SliderTrackBrush", "#3A1C66");
        SetBrush("SliderThumbFillBrush", "#FF2E97");
        SetBrush("SliderThumbStrokeBrush", "#FFF5FC");
        SetBrush("ScrollThumbBrush", "#5B2696");

        SetBrush("TextPrimaryBrush", "#FFF5FC");
        SetBrush("TextSecondaryBrush", "#F2DAFF");
        SetBrush("TextMutedBrush", "#B893D9");
        SetBrush("TextSubtleBrush", "#825CA8");
        SetBrush("DotInactiveBrush", "#53317A");

        SetBrush("AccentBrush", "#00F0FF");
        SetBrush("AccentSoftBgBrush", "#11334A");
        SetBrush("AccentSoftBorderBrush", "#00B8CC");
        SetBrush("AccentTextBrush", "#4DF7FF");

        SetBrush("CommsAccentBrush", "#FF6EC7");
        SetBrush("CommsSoftBgBrush", "#421647");

        SetBrush("StarAccentBrush", "#FFD166");
        SetBrush("StarHoverBrush", "#FFE08A");

        SetBrush("DangerSoftBgBrush", "#45142C");
        SetBrush("DangerAccentBrush", "#FF4D6D");
    }

    private static void SetBrush(string key, string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        Application.Current.Resources[key] = brush;
    }
}