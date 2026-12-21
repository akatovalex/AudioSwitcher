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

public sealed partial class AppSettings
{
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
    public bool MiniShowPercent { get; set; }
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
    internal static OutputLabels For(bool mini,AppSettings settings)
    {
        bool name=!mini || settings.MiniShowDeviceName;
        bool percent=!mini || settings.MiniShowPercent;
        return new(name,name && percent,!name && percent);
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
