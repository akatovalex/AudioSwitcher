using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace AudioSwitch;

public static class ThemeManager
{
    private static string _requestedMode = "Auto";
    private static bool _subscribed;
    private static DecorationMode _trees, _lights, _snow = DecorationMode.Off, _extra, _ornaments;
    private static DecorationMode _garlandMotion = DecorationMode.Auto, _backgroundSnow = DecorationMode.Auto;
    private static bool _motionPaused, _brightGarlands=true;
    private static System.Windows.Threading.DispatcherTimer? _decorationTimer;

    public static bool DecorationEnabled(DecorationMode mode, DateTime date) => SeasonalPolicy.Enabled(mode,date);

    internal static void SetDecorations(AppSettings s) =>
        SetDecorations(s.HolidayTrees,s.HolidayLights,s.HolidaySnow,s.ExtraLights,s.OrnamentThumbs,
            s.GarlandMotion,s.BackgroundSnow,HolidayMotionPolicy.Paused(s),s.BrightGarlands);

    public static void SetDecorations(DecorationMode trees,DecorationMode lights,
        DecorationMode snow=DecorationMode.Off,DecorationMode extra=DecorationMode.Auto,
        DecorationMode ornaments=DecorationMode.Auto,DecorationMode garlandMotion=DecorationMode.Auto,
        DecorationMode backgroundSnow=DecorationMode.Auto,bool pauseMotion=false,bool brightGarlands=true)
    {
        _brightGarlands=brightGarlands;
        (_garlandMotion,_backgroundSnow,_motionPaused)=(garlandMotion,backgroundSnow,pauseMotion);
        (_trees,_lights,_snow,_extra,_ornaments)=(trees,lights,snow,extra,ornaments);
        RefreshDecorations();
    }

    private static void RefreshDecorations()
    {
        var resources = Application.Current.Resources;
        var now = DateTime.Now;
        void Set(string key, object value)
        {
            if (!Equals(resources[key], value)) resources[key] = value;
        }
        // Use the local calendar even when a theme or decoration has been selected manually.
        Set("AutoSeekBrush",resources[TimelinePalette.Resolve(TimelineColor.Auto,now)]);
        Set("HolidayTreesEnabled", DecorationEnabled(_trees, now));
        bool upper=DecorationEnabled(_lights,now), lower=DecorationEnabled(_extra,now);
        Set("HolidayLightsEnabled",upper);
        bool visible=!SystemParameters.HighContrast;
        bool balls=visible && DecorationEnabled(_ornaments,now);
        Set("HolidayTreeVisibility",visible && DecorationEnabled(_trees,now)?Visibility.Visible:Visibility.Collapsed);
        Set("HolidaySnowEnabled",DecorationEnabled(_snow,now));
        Set("ExtraLightsEnabled",lower);
        Set("BrightGarlands",_brightGarlands);
        var motion=HolidayMotionPolicy.Resolve(_garlandMotion,_backgroundSnow,now,upper,lower,
            _motionPaused,SystemParameters.HighContrast,SystemParameters.ClientAreaAnimation);
        Set("GarlandMotionEnabled",motion.Lights);
        Set("BackgroundSnowEnabled",motion.Snow);
        Set("BackgroundSnowVisibility",HolidayMotionPolicy.ShowSnow(_backgroundSnow,now,SystemParameters.HighContrast)
            ? Visibility.Visible : Visibility.Collapsed);
        Set("HolidayTrimVisibility",visible?Visibility.Visible:Visibility.Collapsed);
        Set("OrnamentVisibility",balls?Visibility.Visible:Visibility.Collapsed);
        Set("PlainThumbVisibility",balls?Visibility.Collapsed:Visibility.Visible);
    }

    public static event Action? ThemeChanged;

    public static void Initialize(string? mode)
    {
        _requestedMode = NormalizeMode(mode);
        ApplyResolvedTheme();
        if (_decorationTimer == null)
        {
            _decorationTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
            _decorationTimer.Tick += (_, _) => RefreshDecorations();
            _decorationTimer.Start();
        }

        if (!_subscribed)
        {
            SystemEvents.UserPreferenceChanged += OnSystemPreferenceChanged;
            SystemParameters.StaticPropertyChanged += OnMotionPreferenceChanged;
            _subscribed = true;
        }
    }

    public static void SetTheme(string? mode)
    {
        _requestedMode = NormalizeMode(mode);
        ApplyResolvedTheme();
    }

    public static void RefreshIfSystemDriven()
    {
        if (_requestedMode is "Auto" or "Dynamic")
            ApplyResolvedTheme();
    }

    public static void Shutdown()
    {
        _decorationTimer?.Stop();
        _decorationTimer = null;
        if (_subscribed)
        {
            SystemEvents.UserPreferenceChanged -= OnSystemPreferenceChanged;
            SystemParameters.StaticPropertyChanged -= OnMotionPreferenceChanged;
            _subscribed = false;
        }
    }

    public static string NormalizeMode(string? mode) => SettingsStore.NormalizeMode(mode);

    public static Brush GetBrush(string key) =>
        Application.Current.Resources[key] as Brush ?? Brushes.Transparent;

    private static void OnMotionPreferenceChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SystemParameters.HighContrast) or nameof(SystemParameters.ClientAreaAnimation)
            or null or "")
            Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
            {
                if(!_subscribed)return;
                RefreshDecorations();
                if(e.PropertyName is nameof(SystemParameters.HighContrast) or null or "")ThemeChanged?.Invoke();
            }));
    }

    private static void OnSystemPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (_requestedMode is not ("Auto" or "Dynamic")) return;
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.Desktop)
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

    private static Color ReadWindowsDynamicAccentColor()
    {
        try
        {
            using var accentKey = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent", writable: false);
            if (accentKey?.GetValue("AccentColorMenu") is int abgrMenu)
                return FromAbgr(unchecked((uint)abgrMenu));
        }
        catch { }

        try
        {
            using var dwmKey = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\DWM", writable: false);
            if (dwmKey?.GetValue("AccentColor") is int abgrDwm)
                return FromAbgr(unchecked((uint)abgrDwm));
        }
        catch { }

        try
        {
            if (DwmGetColorizationColor(out uint argb, out _) == 0)
            {
                return Color.FromRgb(
                    (byte)((argb >> 16) & 0xFF),
                    (byte)((argb >> 8) & 0xFF),
                    (byte)(argb & 0xFF));
            }
        }
        catch { }

        return Color.FromRgb(0x10, 0xB9, 0x81);
    }

    private static Color FromAbgr(uint abgr) => Color.FromRgb(
        (byte)(abgr & 0xFF),
        (byte)((abgr >> 8) & 0xFF),
        (byte)((abgr >> 16) & 0xFF));

    private static void ApplyResolvedTheme()
    {
        switch (_requestedMode)
        {
            case "Dynamic":
                ApplyDynamicPalette();
                break;
            case "Light":
                ApplyLightPalette();
                break;
            case "NewYear":
                ApplyNewYearPalette();
                break;
            case "ViceCity":
                ApplyViceCityPalette();
                break;
            case "Dark":
                ApplyDarkPalette();
                break;
            default:
                if (IsWindowsLightTheme())
                    ApplyLightPalette();
                else
                    ApplyDarkPalette();
                break;
        }

        var output=IconAssets.GetAccentColor();
        var card=(GetBrush("CardBgBrush") as SolidColorBrush)?.Color ?? Colors.Black;
        bool light=card.R+card.G+card.B>384;
        SetBrush("SeekBrush",light ? "#6B727B" : "#BDC3CB");
        RgbToHsl(output,out var baseHue,out var saturation,out var brightness);
        var signal=HslToRgb(baseHue-.065,Math.Max(saturation,.45),brightness);
        SetBrushColor("AppSignalBrush",Color.FromArgb(100,signal.R,signal.G,signal.B));

        // In a dynamic palette two blues can differ greatly in brightness alone.
        static (int,int,int) Rgb(Color c) => (c.R,c.G,c.B);
        bool Visible(Color c) => SignalMath.Distinct(Rgb(c),Rgb(output)) &&
            SignalMath.Distinct(Rgb(c),Rgb(signal)) && SignalMath.Contrast(Rgb(c),Rgb(card))>=3;
        if (!Visible(IconAssets.GetMicColor()))
        {
            foreach (int offset in new[]{150,120,210,90,240,180})
            {
                double hue=baseHue+offset/360d;
                var other=HslToRgb(hue,.8,light ? .30 : .72);
                if (!Visible(other)) continue;
                SetBrushColor("CommsAccentBrush",other);
                SetBrushColor("CommsSoftBgBrush",HslToRgb(hue,.42,light ? .91 : .18));
                break;
            }
        }
        RefreshDecorations();
        ThemeChanged?.Invoke();
    }

    private static void ApplyDynamicPalette()
    {
        Color rawAccent = ReadWindowsDynamicAccentColor();
        RgbToHsl(rawAccent, out double h, out double s, out double l);
        double sat = Math.Clamp(s, 0.28, 0.88);
        bool light = IsWindowsLightTheme();

        if (light)
        {
            ApplyLightPalette();

            Color accent = HslToRgb(h, sat, Math.Clamp(l, 0.34, 0.46));
            Color accentText = HslToRgb(h, Math.Min(0.95, sat + 0.05), 0.32);
            Color softBg = HslToRgb(h, sat * 0.55, 0.91);
            Color softBorder = HslToRgb(h, sat * 0.55, 0.72);

            SetBrushColor("WindowBgBrush", HslToRgb(h, sat * 0.18, 0.955));
            SetBrushColor("WindowBorderBrush", HslToRgb(h, sat * 0.22, 0.83));
            SetBrushColor("TopBarBgBrush", HslToRgb(h, sat * 0.12, 0.985));
            SetBrushColor("TopBarBorderBrush", HslToRgb(h, sat * 0.18, 0.89));
            SetBrushColor("PillTrackBgBrush", HslToRgb(h, sat * 0.22, 0.92));
            SetBrushColor("CardBorderBrush", HslToRgb(h, sat * 0.18, 0.88));
            SetBrushColor("CardHoverBgBrush", HslToRgb(h, sat * 0.22, 0.965));
            SetBrushColor("CardHoverBorderBrush", HslToRgb(h, sat * 0.35, 0.78));
            SetBrushColor("CardActiveBgBrush", HslToRgb(h, sat * 0.50, 0.93));
            SetBrushColor("CardActiveBorderBrush", softBorder);
            SetBrushColor("HoverSurfaceBrush", HslToRgb(h, sat * 0.24, 0.915));
            SetBrushColor("SliderThumbStrokeBrush", accent);

            SetBrushColor("AccentBrush", accent);
            SetBrushColor("AccentSoftBgBrush", softBg);
            SetBrushColor("AccentSoftBorderBrush", softBorder);
            SetBrushColor("AccentTextBrush", accentText);
            SetBrushColor("MeterBarBrush", Color.FromArgb(0x55, accent.R, accent.G, accent.B));

            SetBrushColor("StarAccentBrush", HslToRgb(h, sat * 0.30, 0.46));
            SetBrushColor("StarHoverBrush", HslToRgb(h, sat * 0.38, 0.36));
        }
        else
        {
            ApplyDarkPalette();

            Color accent = HslToRgb(h, sat, Math.Clamp(l, 0.54, 0.66));
            Color accentText = HslToRgb(h, sat, 0.72);
            Color softBg = HslToRgb(h, sat * 0.45, 0.15);
            Color softBorder = HslToRgb(h, sat * 0.55, 0.31);

            SetBrushColor("WindowBgBrush", HslToRgb(h, sat * 0.24, 0.075));
            SetBrushColor("WindowBorderBrush", HslToRgb(h, sat * 0.26, 0.18));
            SetBrushColor("TopBarBgBrush", HslToRgb(h, sat * 0.26, 0.095));
            SetBrushColor("TopBarBorderBrush", HslToRgb(h, sat * 0.24, 0.15));
            SetBrushColor("PillTrackBgBrush", HslToRgb(h, sat * 0.24, 0.125));
            SetBrushColor("PillActiveBgBrush", HslToRgb(h, sat * 0.34, 0.21));
            SetBrushColor("CardBgBrush", HslToRgb(h, sat * 0.24, 0.11));
            SetBrushColor("CardBorderBrush", HslToRgb(h, sat * 0.24, 0.17));
            SetBrushColor("CardHoverBgBrush", HslToRgb(h, sat * 0.28, 0.145));
            SetBrushColor("CardHoverBorderBrush", HslToRgb(h, sat * 0.34, 0.24));
            SetBrushColor("CardActiveBgBrush", softBg);
            SetBrushColor("CardActiveBorderBrush", softBorder);
            SetBrushColor("OfflineCardBgBrush", HslToRgb(h, sat * 0.20, 0.085));
            SetBrushColor("OfflineCardBorderBrush", HslToRgb(h, sat * 0.20, 0.145));
            SetBrushColor("SubCardBgBrush", HslToRgb(h, sat * 0.22, 0.10));
            SetBrushColor("SubCardBorderBrush", HslToRgb(h, sat * 0.22, 0.16));
            SetBrushColor("PopupBgBrush", HslToRgb(h, sat * 0.26, 0.115));
            SetBrushColor("PopupBorderBrush", HslToRgb(h, sat * 0.34, 0.23));
            SetBrushColor("HoverSurfaceBrush", HslToRgb(h, sat * 0.28, 0.17));
            SetBrushColor("DividerBrush", HslToRgb(h, sat * 0.22, 0.18));
            SetBrushColor("SliderTrackBrush", HslToRgb(h, sat * 0.22, 0.19));

            SetBrushColor("AccentBrush", accent);
            SetBrushColor("AccentSoftBgBrush", softBg);
            SetBrushColor("AccentSoftBorderBrush", softBorder);
            SetBrushColor("AccentTextBrush", accentText);
            SetBrushColor("MeterBarBrush", Color.FromArgb(0x66, accent.R, accent.G, accent.B));

            SetBrushColor("StarAccentBrush", HslToRgb(h, sat * 0.28, 0.60));
            SetBrushColor("StarHoverBrush", HslToRgb(h, sat * 0.36, 0.72));
        }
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
        SetBrush("MeterBarBrush", "#6610B981");

        SetBrush("CommsAccentBrush", "#38BDF8");
        SetBrush("CommsSoftBgBrush", "#122330");

        SetBrush("StarAccentBrush", "#8E9AAB");
        SetBrush("StarHoverBrush", "#B6C2D1");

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
        SetBrush("MeterBarBrush", "#55059669");

        SetBrush("CommsAccentBrush", "#0284C7");
        SetBrush("CommsSoftBgBrush", "#E0F2FE");

        SetBrush("StarAccentBrush", "#64748B");
        SetBrush("StarHoverBrush", "#475569");

        SetBrush("DangerSoftBgBrush", "#FEE2E2");
        SetBrush("DangerAccentBrush", "#DC2626");
    }

    private static void ApplyNewYearPalette()
    {
        ApplyDarkPalette();
        SetBrush("WindowBgBrush","#0A1E22");
        SetBrush("WindowBorderBrush","#285052");
        SetBrush("TopBarBgBrush","#0A1E22");
        SetBrush("PillTrackBgBrush","#132F33");
        SetBrush("PillActiveBgBrush","#29483F");
        SetBrush("CardBgBrush","#112D30");
        SetBrush("CardBorderBrush","#234649");
        SetBrush("CardHoverBgBrush","#203637");
        SetBrush("CardHoverBorderBrush","#41665C");
        SetBrush("CardActiveBgBrush","#203630");
        SetBrush("CardActiveBorderBrush","#3C6656");
        SetBrush("OfflineCardBgBrush","#10262A");
        SetBrush("OfflineCardBorderBrush","#1D393F");
        SetBrush("SubCardBgBrush","#10282D");
        SetBrush("SubCardBorderBrush","#1C393D");
        SetBrush("PopupBgBrush","#10282D");
        SetBrush("PopupBorderBrush","#315558");
        SetBrush("BadgeBgBrush","#233B3F");
        SetBrush("DividerBrush","#2C474A");
        SetBrush("HoverSurfaceBrush","#204041");
        SetBrush("SliderTrackBrush","#2B4B4C");
        SetBrush("SliderThumbFillBrush","#DDDAD1");
        SetBrush("ScrollThumbBrush","#477275");
        SetBrush("TextPrimaryBrush","#E9E5DB");
        SetBrush("TextSecondaryBrush","#C7DCD6");
        SetBrush("TextMutedBrush","#A2C1BF");
        SetBrush("TextSubtleBrush","#86A8A6");
        SetBrush("AccentBrush","#76BAA0");
        SetBrush("AccentSoftBgBrush","#184A3C");
        SetBrush("AccentSoftBorderBrush","#2C715A");
        SetBrush("AccentTextBrush","#B0D8C4");
        SetBrush("MeterBarBrush","#6676BAA0");
        SetBrush("CommsAccentBrush","#D69CA5");
        SetBrush("CommsSoftBgBrush","#432937");
        SetBrush("StarAccentBrush","#D0AF79");
        SetBrush("StarHoverBrush","#E1C99A");
        SetBrush("DangerSoftBgBrush","#4A2432");
        SetBrush("DangerAccentBrush","#DF8996");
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
        SetBrush("MeterBarBrush", "#7700F0FF");

        SetBrush("CommsAccentBrush", "#FF6EC7");
        SetBrush("CommsSoftBgBrush", "#421647");

        SetBrush("StarAccentBrush", "#9D7AC7");
        SetBrush("StarHoverBrush", "#C4A5EB");

        SetBrush("DangerSoftBgBrush", "#45142C");
        SetBrush("DangerAccentBrush", "#FF4D6D");
    }

    private static void SetBrush(string key, string hex) =>
        SetBrushColor(key, (Color)ColorConverter.ConvertFromString(hex));

    private static void SetBrushColor(string key, Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        Application.Current.Resources[key] = brush;
    }

    private static void RgbToHsl(Color c, out double h, out double s, out double l)
    {
        double r = c.R / 255.0;
        double g = c.G / 255.0;
        double b = c.B / 255.0;

        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        l = (max + min) / 2.0;

        if (Math.Abs(max - min) < 1e-6)
        {
            h = 0;
            s = 0;
            return;
        }

        double d = max - min;
        s = l > 0.5 ? d / (2.0 - max - min) : d / (max + min);

        if (max == r)
            h = (g - b) / d + (g < b ? 6.0 : 0.0);
        else if (max == g)
            h = (b - r) / d + 2.0;
        else
            h = (r - g) / d + 4.0;

        h /= 6.0;
    }

    private static Color HslToRgb(double h, double s, double l)
    {
        h = ((h % 1.0) + 1.0) % 1.0;
        s = Math.Clamp(s, 0.0, 1.0);
        l = Math.Clamp(l, 0.0, 1.0);

        if (s < 1e-6)
        {
            byte v = (byte)Math.Round(l * 255.0);
            return Color.FromRgb(v, v, v);
        }

        double q = l < 0.5 ? l * (1.0 + s) : l + s - l * s;
        double p = 2.0 * l - q;

        double r = HueToRgb(p, q, h + 1.0 / 3.0);
        double g = HueToRgb(p, q, h);
        double b = HueToRgb(p, q, h - 1.0 / 3.0);

        return Color.FromRgb(
            (byte)Math.Clamp(Math.Round(r * 255.0), 0, 255),
            (byte)Math.Clamp(Math.Round(g * 255.0), 0, 255),
            (byte)Math.Clamp(Math.Round(b * 255.0), 0, 255));
    }

    private static double HueToRgb(double p, double q, double t)
    {
        if (t < 0) t += 1;
        if (t > 1) t -= 1;
        if (t < 1.0 / 6.0) return p + (q - p) * 6.0 * t;
        if (t < 0.5) return q;
        if (t < 2.0 / 3.0) return p + (q - p) * (2.0 / 3.0 - t) * 6.0;
        return p;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetColorizationColor(out uint pcrColorization, [MarshalAs(UnmanagedType.Bool)] out bool pfOpaqueBlend);
}