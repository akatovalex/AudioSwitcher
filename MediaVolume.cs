using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace AudioSwitch;

internal sealed record AppVolume(uint Pid,string Source,string Name,int Percent);

public sealed partial class AudioManager
{
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    private static extern int GetApplicationUserModelId(nint process,ref uint length,StringBuilder id);

    private static bool MatchesSource(uint pid,string source,out string name)
    {
        name="";
        if (pid==0) return false;
        var h=OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION,false,pid);
        if (h==0) return false;
        try
        {
            var id=new StringBuilder(256);
            uint size=256;
            string? model=GetApplicationUserModelId(h,ref size,id)==0 ? id.ToString() : null;
            var exe=new StringBuilder(1024);
            int capacity=exe.Capacity;
            string? path=QueryFullProcessImageName(h,0,exe,ref capacity) ? exe.ToString() : null;
            if (!MediaIdentity.Matches(source,model,path)) return false;
            name=Path.GetFileNameWithoutExtension(path) ?? source;
            return true;
        }
        finally { CloseHandle(h); }
    }

    // Enumerate only on hover. Do not use a foreground window, display
    // title, loudest stream or list order as a guess about the media owner.
    internal AppVolume? FindMediaVolume(string source)
    {
        if (_disposed || string.IsNullOrWhiteSpace(source)) return null;
        AppVolume? result=null;
        uint? match=null;
        bool active=false;
        try
        {
            VisitSessions(_enumerator,0,false,null,null,(pid,state,volume)=>{
                if (match==0 || !MatchesSource(pid,source,out var name)) return;
                match=MediaIdentity.Merge(match,pid);
                if (active && state!=AudioSessionState.Active) return;
                if (volume.GetMasterVolume(out var scalar)!=0 || !float.IsFinite(scalar)) {match=0; return;}
                active=state==AudioSessionState.Active;
                result=new(pid,source,name,(int)Math.Round(Math.Clamp(scalar,0f,1f)*100));
            });
        }
        catch (Exception) { return null; }
        return match>0 ? result : null;
    }

    internal void QueueMediaVolume(AppVolume app,int percent)
    {
        if (!_disposed && app.Pid>0)
            _volume.Post(new VolumeTarget(null,app.Pid,false,app.Source),percent);
    }
}
