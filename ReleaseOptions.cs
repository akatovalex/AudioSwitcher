namespace AudioSwitch;
public enum AxisRule { Free, Maximum, Minimum, Exact }
public enum TimelineColor { Neutral, Scarlet, Accent }

public sealed class FrameOptions
{
    public WindowSizing Sizing {get;set;}
    public AxisRule Width {get;set;}
    public AxisRule Height {get;set;}
    public bool Locked {get;set;}
    public bool Stretch {get;set;}
    public Dictionary<string,double> FullWidths {get;set;}=new();
    internal AxisRule Rule(bool x,bool wide=false)=>x && wide?AxisRule.Free:
        Sizing==WindowSizing.Content?AxisRule.Exact:Sizing==WindowSizing.Custom?(x?Width:Height):AxisRule.Free;
    internal void Normalize()
    {
        if(!Enum.IsDefined(Sizing))Sizing=default;
        if(!Enum.IsDefined(Width))Width=default;
        if(!Enum.IsDefined(Height))Height=default;
        FullWidths=(FullWidths??new()).Where(p=>p.Key.Length is >0 and <=512 && p.Value is >0 and <=32768)
            .Take(48).ToDictionary(p=>p.Key,p=>p.Value);
    }
    internal static FrameOptions Migrate(AppSettings s)=>new()
    {
        Locked=s.GeometryLocked,
        Sizing=s.Sizing==WindowSizing.Free && s.LimitGrowth?WindowSizing.Custom:s.Sizing,
        Width=s.LimitGrowth?AxisRule.Maximum:0,Height=s.LimitGrowth?AxisRule.Maximum:0
    };
    internal static double Bound(AxisRule rule,double value,double natural,double min,double available)=>
        Math.Clamp(rule switch{AxisRule.Maximum=>Math.Min(value,natural),AxisRule.Minimum=>Math.Max(value,natural),
           AxisRule.Exact=>natural,_=>value},Math.Min(min,available),available);
}

public sealed partial class AppSettings
{
    private FrameOptions? _desktop,_player;
    public FrameOptions DesktopFrame {get=>_desktop??=FrameOptions.Migrate(this);set=>_desktop=value;}
    public FrameOptions PlayerFrame {get=>_player??=FrameOptions.Migrate(this);set=>_player=value;}
    internal FrameOptions Frame(bool mini)=>mini?PlayerFrame:DesktopFrame;
    internal bool MayScale(SurfaceMode mode)=>UnifiedScale?
        mode==SurfaceMode.Main && !DesktopFrame.Locked && !PlayerFrame.Locked:
        mode==SurfaceMode.Tray || !Frame(mode==SurfaceMode.Mini).Locked;
    public bool HideMiniLabel {get;set;}
    public bool MainWideSeek {get;set;}=true;
    public bool TrayWideSeek {get;set;}=true;
    public bool MiniWideSeek {get;set;}=true;
    public bool AllowSeekRepeat {get;set;}=true;
    public TimelineColor SeekColor {get;set;}
    public bool LogErrors {get;set;}
    public bool DetailedDiagnostics {get;set;}
    private int _mainCover=40,_trayCover=40;
    public int MainCover {get=>_mainCover;set=>_mainCover=Math.Clamp(value,32,72);}
    public int TrayCover {get=>_trayCover;set=>_trayCover=Math.Clamp(value,32,72);}
    internal int Cover(SurfaceMode mode)=>mode switch{SurfaceMode.Main=>MainCover,SurfaceMode.Tray=>TrayCover,_=>CoverSize};
    internal bool WideSeek(SurfaceMode mode)=>mode switch{SurfaceMode.Main=>MainWideSeek,SurfaceMode.Tray=>TrayWideSeek,_=>MiniWideSeek};
    internal void SetWideSeek(SurfaceMode mode,bool value)
    {
        if(mode==SurfaceMode.Mini)MiniWideSeek=value;
        else if(mode==SurfaceMode.Tray)TrayWideSeek=value;
        else MainWideSeek=value;
    }
    internal void Reset(bool all)
    {
        var d=new AppSettings{LaunchOnLogin=false};
        if(!all)
        {
            d.LaunchOnLogin=LaunchOnLogin;
            d.Favorites=Favorites;d.RenderOrder=RenderOrder;d.CaptureOrder=CaptureOrder;
            d.FavoriteApps=FavoriteApps;d.HiddenApps=HiddenApps;d.AppOrder=AppOrder;
        }
        foreach(var p in typeof(AppSettings).GetProperties())
            if(p.CanRead && p.CanWrite && p.GetIndexParameters().Length==0)p.SetValue(this,p.GetValue(d));
        NormalizeView();
    }
}
internal static class PlaybackPolicy
{
    internal static int Select(int count,int current,int preferred,int pinned,int fresh,Func<int,bool> playing,Func<int,bool> paused)
    {
        bool Valid(int i)=>i>=0 && i<count;
        if(Valid(pinned))return pinned;
        if(Valid(fresh) && playing(fresh))return fresh;
        if(Valid(preferred) && (playing(preferred)||paused(preferred)))return preferred;
        if(Valid(current) && playing(current))return current;
        for(int i=0;i<count;i++)if(playing(i))return i;
        if(Valid(current) && paused(current))return current;
        for(int i=0;i<count;i++)if(paused(i))return i;
        return Valid(current)?current:-1;
    }
    internal static bool Rewind(bool playing,bool dragging,double remaining,double total)=>
        playing && !dragging && total is >2 and <86400 && remaining is >=0 and <=0.28;
}
