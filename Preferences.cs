namespace AudioSwitch;

public enum SurfaceMode { Main, Tray, Mini }

public sealed class SurfaceScales
{
    public double? Common { get; set; }
    public double? Main { get; set; }
    public double? Tray { get; set; }
    public double? Mini { get; set; }
    internal double? Read(bool common, SurfaceMode mode) => common ? Common :
        mode == SurfaceMode.Tray ? Tray : mode == SurfaceMode.Mini ? Mini : Main;
    internal void Write(bool common, SurfaceMode mode, double scale)
    {
        if (common) Common = scale;
        else if (mode == SurfaceMode.Tray) Tray = scale;
        else if (mode == SurfaceMode.Mini) Mini = scale;
        else Main = scale;
    }
}

public sealed class SavedDisplay
{
    public string Id { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    // Keep the complete tile, including the case where it spans a whole
    // axis. Fractions are relative to the work area, not the virtual desktop.
    public double TileWidth { get; set; }
    public double TileHeight { get; set; }
    public int EdgeX { get; set; }
    public int EdgeY { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasTile => TileWidth is >0 and <=1 && TileHeight is >0 and <=1;

    internal static int Edge(int offset,int span,int size,int tolerance) =>
        size>=span ? 0 : Math.Abs((long)offset)<=tolerance ? -1 :
        Math.Abs((long)offset+size-span)<=tolerance ? 1 : 0;
    internal static int Location(int edge,double fraction,int start,int span,int size) =>
        Origin(edge==-1 ? 0 : edge==1 ? 1 : fraction,start,span-size);
    internal static int Extent(double proportion,int span,int min) =>
        Math.Clamp((int)Math.Round(span*proportion),Math.Min(min,span),span);
    internal static double Ratio(int position,int min,int range) =>
        range <= 0 ? 0 : Math.Clamp((position-(double)min)/range,0,1);
    internal static int Origin(double fraction,int min,int range) =>
        min + (int)Math.Round(Math.Clamp(double.IsFinite(fraction) ? fraction : 0,0,1)*Math.Max(0,range));
}

public enum DecorationMode { Auto, On, Off }

public sealed partial class AppSettings
{
    public DecorationMode HolidayTrees { get; set; }
    public DecorationMode HolidayLights { get; set; }
    public bool? LaunchOnLogin { get; set; }
    public bool UnifiedScale { get; set; } = true;
    public bool ScaleByDisplay { get; set; }
    public SurfaceScales Scales { get; set; } = new();
    public Dictionary<string,SurfaceScales> Displays { get; set; } = new();
    public SavedDisplay? NormalDisplay { get; set; }
    public bool MiniMaximized { get; set; }
    public SavedDisplay? MiniDisplay { get; set; }
    public bool RememberTray { get; set; } = true;
    public string LastTrayTab { get; set; } = "Mixer";
    public bool HighlightActivity { get; set; }
    public bool SignalMeters { get; set; } = true;
    public bool ReduceLoad { get; set; }
    public bool MiniShowDeviceName { get; set; }
    public bool MiniSignalMeter { get; set; } = true;
    public bool MiniTitleAbove { get; set; } = true;
    public bool StandardTitleAbove { get; set; }
    public bool ScrollMediaTitle { get; set; } = true;
    internal bool TitleAbove(bool mini) => mini ? MiniTitleAbove : StandardTitleAbove;
    internal bool SignalMetersFor(bool mini) => SignalMeters && (!mini || MiniSignalMeter);
    internal bool NeedPeaksFor(bool mini) => SignalMetersFor(mini) || HighlightActivity;
    public bool MediaSeek { get; set; } = true;
    public bool HideSeekUntilHover { get; set; } = true;

    internal bool NeedPeaks => SignalMeters || HighlightActivity;
    internal string TrayStart() => RememberTray && LastTrayTab is "Audio" or "Microphones" or "Mini" ? LastTrayTab : "Mixer";
    internal double ScaleFor(SurfaceMode mode, string display)
    {
        var global = UnifiedScale ? UiScale : Scales.Read(false,mode) ?? UiScale;
        if (ScaleByDisplay && Displays.TryGetValue(display,out var profile))
            global = profile.Read(UnifiedScale,mode) ?? (!UnifiedScale && Scales.Read(false,mode)==null ? profile.Common : null) ?? global;
        return ValidScale(global);
    }
    internal static double ValidScale(double value) => double.IsFinite(value) ? Math.Clamp(Math.Round(value,2),.8,1.8) : 1;
    internal void SetScale(SurfaceMode mode,string display,double value)
    {
        value=ValidScale(value);
        if (ScaleByDisplay && display.Length>0)
        {
            if (!Displays.TryGetValue(display,out var profile))
            {
                if (Displays.Count>=48) Displays.Remove(Displays.Keys.First());
                Displays[display]=profile=new();
            }
            profile.Write(UnifiedScale,mode,value);
        }
        else if (UnifiedScale) UiScale=value;
        else Scales.Write(false,mode,value);
    }
}

internal static class SignalMath
{
    internal const double BlendMs = 72;
    internal static double Blend(double from,double to,double ms) =>
        from + (to-from)*Math.Clamp(ms/BlendMs,0,1);
    internal static bool Distinct((int R,int G,int B) a,(int R,int G,int B) b)
    {
        if (Similar(a.R,a.G,a.B,b.R,b.G,b.B)) return false;
        static double? Hue((int R,int G,int B) c)
        {
            int max=Math.Max(c.R,Math.Max(c.G,c.B));
            double diff=max-Math.Min(c.R,Math.Min(c.G,c.B));
            if (diff<24) return null;
            double h=max==c.R ? (c.G-c.B)/diff : max==c.G ? 2+(c.B-c.R)/diff : 4+(c.R-c.G)/diff;
            return (h+6)%6*60;
        }
        if (Hue(a) is not double x || Hue(b) is not double y) return true;
        double gap=Math.Abs(x-y);
        return Math.Min(gap,360-gap)>=36;
    }

    internal static double Contrast((int R,int G,int B) a,(int R,int G,int B) b)
    {
        static double Linear(double n) => n<=10 ? n/3294.6 : Math.Pow((n/255+.055)/1.055,2.4);
        static double Light((int R,int G,int B) c) => .05+.2126*Linear(c.R)+.7152*Linear(c.G)+.0722*Linear(c.B);
        var x=Light(a);
        var y=Light(b);
        return Math.Max(x,y)/Math.Min(x,y);
    }

    internal static bool Similar(int a,int b,int c,int x,int y,int z) =>
        2*(a-x)*(a-x)+4*(b-y)*(b-y)+(c-z)*(c-z) < 11200;
}

internal readonly record struct SeekRange(long Start,long End,long Min,long Max,long Position)
{
    public bool Valid => Start>=0 && End>Start && End-Start<=TimeSpan.TicksPerDay*30L &&
        Max>Min && Min>=Start && Max<=End && Position>=Start && Position<=End;
    public long Target(double fraction) => Math.Clamp(Start+(long)((End-Start)*Math.Clamp(fraction,0,1)),Min,Max);
    internal string Preview(double fraction) => Format(Target(fraction)-Start);
    internal static string Format(long ticks)
    {
        var t=TimeSpan.FromTicks(Math.Max(0,ticks));
        return t.TotalHours>=1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }
    public double Fraction => Valid ? (Position-Start)/(double)(End-Start) : 0;
}

internal readonly record struct OutputLabels(bool Name, bool HeaderPercent, bool InlinePercent)
{
    internal static OutputLabels For(SurfaceMode mode,AppSettings settings)
    {
        var percent=settings.Percent(mode);
        return new(mode!=SurfaceMode.Mini || settings.MiniShowDeviceName,percent==PercentMode.Above,percent==PercentMode.Right);
    }
}

// One complete copy rolls out as its twin reaches the same starting position.
internal static class TitleMotion
{
    public const double Gap=28;
    public const double PauseSeconds=5;
    public const double Speed=16;
    internal static double TravelSeconds(double distance) => distance/Speed;

    internal static double Distance(bool enabled,double textWidth,double viewport) =>
        enabled && double.IsFinite(textWidth) && viewport>=1 && textWidth-viewport>=1 ? textWidth+Gap : 0;
}

public enum PercentMode { Above, Right, Off }
public enum EmptyPlayer { Auto, Dynamic, Fixed, Controls }
public enum TabView { Both, Icons, Text, Auto }
public enum ContentDock { Auto, Top, Center, Bottom }
public enum WindowSizing { Free, Content, Custom }

public sealed class GlassOptions
{
    public bool Enabled { get; set; }
    public bool Constant {get;set;}
    private int _opacity=90, _blur=30, _controls=90;
    public int Controls {get=>_controls;set=>_controls=Math.Clamp(value,55,100);}
    public int Opacity { get=>_opacity; set=>_opacity=Math.Clamp(value,25,100); }
    public int Blur { get=>_blur; set=>_blur=Math.Clamp(value,0,100); }
}

public sealed partial class AppSettings
{
    private int _cover=60;
    public int CoverSize { get=>_cover; set=>_cover=Math.Clamp(value,44,72); }
    public EmptyPlayer EmptyHeight { get; set; }
    public PercentMode MainPercent { get; set; }
    public PercentMode TrayPercent { get; set; }
    private PercentMode? _miniPercent;
    private bool? _legacyPercent;

    // Defer migration until both legacy fields have been read, regardless of JSON order.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? MiniShowPercent { get=>null; set=>_legacyPercent=value; }
    public PercentMode MiniPercent
    {
        get=>_miniPercent ?? (_legacyPercent switch {
            false=>PercentMode.Off, true when !MiniShowDeviceName=>PercentMode.Right, _=>PercentMode.Above });
        set=>_miniPercent=value;
    }
    public TabView MainTabs { get; set; }
    public TabView TrayTabs { get; set; }
    public bool LimitGrowth { get; set; }
    public bool GeometryLocked { get; set; }
    private WindowSizing? _legacySizing;
    public WindowSizing Sizing
    {
        get=>_legacySizing??(LimitGrowth?WindowSizing.Free:WindowSizing.Content);
        set=>_legacySizing=value;
    }
    public ContentDock Alignment { get; set; }
    public double SavedWidth { get; set; }
    public double SavedHeight { get; set; }
    public double PlayerWidth { get; set; }
    public double PlayerHeight { get; set; }
    public GlassOptions MainGlass { get; set; }=new();
    public GlassOptions TrayGlass { get; set; }=new();
    public GlassOptions MiniGlass { get; set; }=new();
    internal GlassOptions Glass(SurfaceMode mode)=>mode switch
    {
        SurfaceMode.Mini=>MiniGlass, SurfaceMode.Tray=>TrayGlass, _=>MainGlass
    };
    internal PercentMode Percent(SurfaceMode mode)=>mode switch
    {
        SurfaceMode.Mini=>MiniPercent, SurfaceMode.Tray=>TrayPercent, _=>MainPercent
    };
    internal bool CapSize=>!GeometryLocked && (Sizing==WindowSizing.Content || LimitGrowth);
    internal bool FollowContent=>!GeometryLocked && Sizing==WindowSizing.Content;
    internal void NormalizeView()
    {
        MainGlass??=new(); MiniGlass??=new(); TrayGlass??=new();
        if(!Enum.IsDefined(EmptyHeight)) EmptyHeight=default;
        if(!Enum.IsDefined(Alignment)) Alignment=default;
        if(!Enum.IsDefined(Sizing)) Sizing=WindowSizing.Content;
        if(!Enum.IsDefined(MainTabs)) MainTabs=default;
        if(!Enum.IsDefined(TrayTabs)) TrayTabs=default;
        if(!Enum.IsDefined(MainPercent)) MainPercent=default;
        if(!Enum.IsDefined(TrayPercent)) TrayPercent=default;
        MiniPercent=Enum.IsDefined(MiniPercent) ? MiniPercent : default;
        DesktopFrame.Normalize(); PlayerFrame.Normalize();
        NormalizePlayers();
        NormalizeDecorations();
        if(!Enum.IsDefined(SeekColor))SeekColor=TimelineColor.Auto;
        if(!Enum.IsDefined(LoudnessButton))LoudnessButton=LoudnessPosition.Right;
        Language=Language?.ToUpperInvariant() switch {"EN"=>"EN","RU"=>"RU",_=>"Auto"};
    }
    internal static string ResolveLanguage(string? preference,string system)
    {
        var code=preference?.ToUpperInvariant();
        return code is "EN" or "RU" ? code : system.Equals("ru",StringComparison.OrdinalIgnoreCase) ? "RU" : "EN";
    }
}

internal static class ViewPolicy
{
    internal static bool Reserve(EmptyPlayer mode,bool edge)=>mode is EmptyPlayer.Fixed or EmptyPlayer.Controls ||
        (mode==EmptyPlayer.Auto && edge);
    internal static ContentDock Dock(ContentDock value,bool reverse)=> value==ContentDock.Auto ?
        reverse ? ContentDock.Bottom : ContentDock.Top : value;
    internal static bool CompactTabs(TabView view,double available,double need,bool compact) =>
        view==TabView.Icons || (view==TabView.Auto && available < need+(compact?10:0));
    internal static bool NearEdge(int x,int y,int w,int h,int areaW,int areaH,double dpi)
    {
        double tolerance=Math.Ceiling(8*dpi);
        return Math.Min(Math.Min(Math.Abs((double)x),Math.Abs((double)y)),
            Math.Min(Math.Abs((double)areaW-x-w),Math.Abs((double)areaH-y-h)))<=tolerance;
    }
    internal static double Height(bool mini,bool active,bool edge,bool cover,bool above,bool seek,AppSettings s,SurfaceMode mode=SurfaceMode.Mini,PlayerLayout? layout=null,bool large=false)
    {
        if(!s.MediaCommands || layout?.Hidden==true) return 0;
        if(!mini && mode==SurfaceMode.Mini)mode=SurfaceMode.Main;
        bool reserve=mini && Reserve(s.EmptyHeight,edge);
        if(mini && !active && !reserve)return 0;
        bool top=reserve?(layout?.Above??s.MiniTitleAbove):above;
        double row=PlayerMetrics.Row(mini,top,layout?.OneLine??true,large);
        double timeline=(reserve?s.MediaSeek:seek)?18:0;
        double square=(reserve?s.MediaArtwork:cover)?s.Cover(mode):0;
        return s.WideSeek(mode)?Math.Max(row,square)+timeline:Math.Max(row+timeline,square);
    }
}
