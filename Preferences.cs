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
    public SavedDisplay? MiniDisplay { get; set; }
    public bool RememberTray { get; set; } = true;
    public string LastTrayTab { get; set; } = "Mixer";
    public bool HighlightActivity { get; set; } = true;
    public bool SignalMeters { get; set; } = true;
    public bool ReduceLoad { get; set; }
    public bool MiniVolume { get; set; } = true;
    public bool MediaSeek { get; set; }

    internal bool NeedPeaks => SignalMeters || HighlightActivity;
    internal string TrayStart() => RememberTray && LastTrayTab is "Audio" or "Microphones" ? LastTrayTab : "Mixer";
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
    internal static bool Similar(int a,int b,int c,int x,int y,int z) =>
        2*(a-x)*(a-x)+4*(b-y)*(b-y)+(c-z)*(c-z) < 11200;
}

internal readonly record struct SeekRange(long Start,long End,long Min,long Max,long Position)
{
    public bool Valid => Start>=0 && End>Start && End-Start<=TimeSpan.TicksPerDay*30L &&
        Max>Min && Min>=Start && Max<=End && Position>=Start && Position<=End;
    public long Target(double fraction) => Math.Clamp(Start+(long)((End-Start)*Math.Clamp(fraction,0,1)),Min,Max);
    public double Fraction => Valid ? (Position-Start)/(double)(End-Start) : 0;
}

internal static class MediaIdentity
{
    internal static bool Matches(string source,string? id,string? path)
    {
        if (string.IsNullOrWhiteSpace(source)) return false;
        if (string.Equals(source,id,StringComparison.OrdinalIgnoreCase)) return true;
        return source.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) && path!=null &&
            (source.Equals(path,StringComparison.OrdinalIgnoreCase) ||
            source.Equals(System.IO.Path.GetFileName(path),StringComparison.OrdinalIgnoreCase));
    }
    internal static uint Merge(uint? found,uint candidate) =>
        found.HasValue && found!=candidate ? 0 : candidate;
}
