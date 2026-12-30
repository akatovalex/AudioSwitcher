namespace AudioSwitch;

internal static class OutputMute
{
    internal static bool Toggle(Func<bool?> read,Func<bool,int> write)
    {
        if(read() is not bool before)return false;
        bool requested=!before;
        // Retry the same absolute state once. Never invert the result of a retry.
        for(int attempt=0;attempt<2;attempt++)
        {
            if(write(requested)<0)return false;
            if(read()==requested)return true;
        }
        return false;
    }
}

internal enum TransportRank { None, Paused, Playing }

internal sealed class MixerOrder
{
    private readonly Dictionary<uint,long> _lastSound=new();
    internal bool Audible(uint pid,float peak,bool muted,long now)
    {
        if(muted){_lastSound.Remove(pid);return false;}
        if(float.IsFinite(peak) && peak>.002f)_lastSound[pid]=now;
        return Recent(pid,now);
    }
    internal bool Recent(uint pid,long now)=>_lastSound.TryGetValue(pid,out var heard) && now-heard<2600;

    internal void Prune(long now)
    {
        foreach(var id in _lastSound.Where(x=>now-x.Value>=2600).Select(x=>x.Key).ToArray())
            _lastSound.Remove(id);
    }

    // Speech and other audio-only apps go to the bottom. Media sessions are
    // placed against the master card, wherever the user put that card.
    internal static int Rank(bool speakerBelow,TransportRank media,bool sounding)
    {
        int weight=media switch
        {
            TransportRank.Playing=>6,
            TransportRank.Paused=>3,
            _=>0
        };
        if(weight==0)return sounding?1:0;
        return (speakerBelow?1:-1)*(weight+(sounding?1:0));
    }
}

internal static class SeasonalPolicy
{
    internal static bool Enabled(DecorationMode mode,DateTime date)=>mode switch
    {
        DecorationMode.On=>true,
        DecorationMode.Auto=>date.Month==12 && date.Day>=15 || date.Month==1 && date.Day<=15,
        _=>false
    };
}

public sealed partial class AppSettings
{
    public bool PrioritizePlayingApps {get;set;}=true;
    public bool HideListProvider {get;set;}
    public bool HideMenuProvider {get;set;}
    public DecorationMode HolidaySnow {get;set;}=DecorationMode.Off;
    public DecorationMode ExtraLights {get;set;}
    public DecorationMode OrnamentThumbs {get;set;}
    public bool BrightGarlands {get;set;}=true;
    public bool PauseHolidayMotion {get;set;}
    public DecorationMode GarlandMotion {get;set;}=DecorationMode.Auto;
    public DecorationMode BackgroundSnow {get;set;}=DecorationMode.Auto;

    internal void NormalizeDecorations()
    {
        if(!Enum.IsDefined(GarlandMotion))GarlandMotion=DecorationMode.Auto;
        if(!Enum.IsDefined(BackgroundSnow))BackgroundSnow=DecorationMode.Auto;
        if(!Enum.IsDefined(HolidayTrees))HolidayTrees=DecorationMode.Auto;
        if(!Enum.IsDefined(HolidayLights))HolidayLights=DecorationMode.Auto;
        if(!Enum.IsDefined(HolidaySnow))HolidaySnow=DecorationMode.Off;
        if(!Enum.IsDefined(ExtraLights))ExtraLights=DecorationMode.Auto;
        if(!Enum.IsDefined(OrnamentThumbs))OrnamentThumbs=DecorationMode.Auto;
    }
}

internal static class GlassPolicy
{
    // Older builds cannot use a DWM system backdrop. Choose the WPF surface
    // before creating the window, even if the user enables translucency later.
    internal static bool PerPixelDesktop(int build)=>build<22621;
    internal static byte Alpha(double opacity)=>(byte)Math.Round(255*Math.Clamp(opacity,.25,1));
    internal static (double Background,double Content) Target(bool constant,bool menu,bool hover,
        bool captured,double background,double controls,bool uniform)
    {
        if(!constant && (menu || hover || captured))return (1,1);
        // Uniform HWND alpha already affects controls. Avoid multiplying it twice.
        return (background,uniform?Math.Min(1,controls/Math.Max(.25,background)):controls);
    }
}
