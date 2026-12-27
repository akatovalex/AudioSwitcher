using System.Windows.Threading;
using Windows.Media.Control;
using Session=Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using Status=Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;
using RepeatMode=Windows.Media.MediaPlaybackAutoRepeatMode;

namespace AudioSwitch;

// One coordinator per process. A loop belongs to a Windows session, never to the selected view.
internal sealed partial class MediaSession
{
    private readonly Dictionary<Session,TrackLoop> _loops=new();
    private readonly HashSet<Session> _changingRepeat=new();
    private readonly DispatcherTimer _timer=new(DispatcherPriority.Normal){Interval=TimeSpan.FromMilliseconds(100)};
    private bool _allowRepeat=true;
    private static bool NativeRepeat(Session? session)
    {
        try{return session?.GetPlaybackInfo()?.Controls?.IsRepeatEnabled==true;}catch{return false;}
    }
    private static bool NativeTrack(Session? session)
    {
        try{return session?.GetPlaybackInfo()?.AutoRepeatMode==RepeatMode.Track;}catch{return false;}
    }
    internal void SetRepeatPolicy(bool enabled)
    {
        _allowRepeat=enabled;
        if(!enabled)foreach(var s in _loops.Keys.ToArray())EndLoop(s);
    }
    internal void SyncRepeat(MediaStrip strip)
    {
        bool on=_session is {} s && (Hub._loops.ContainsKey(s) || NativeTrack(s));
        strip.ShowRepeat(on,NativeRepeat(_session),strip.AllowFallback && Timeline()!=null);
    }
    private void UpdateRepeat(Session session)
    {
        if(_session==session)foreach(var view in _views.ToArray())SyncRepeat(view);
        if(_channels.TryGetValue(session,out var lane))
            foreach(var view in lane._views.ToArray())lane.SyncRepeat(view);
    }
    internal void ToggleRepeat(bool allowFallback)
    {
        if(_session is {} target)Hub.ChangeRepeat(target,allowFallback);
    }
    private async void ChangeRepeat(Session session,bool allow)
    {
        if(_disposed || !_available.ContainsKey(session) || !_changingRepeat.Add(session))return;
        try
        {
            if(_loops.ContainsKey(session)){EndLoop(session);return;}
            bool enable=!NativeTrack(session);
            bool accepted=false;
            if(NativeRepeat(session) || !enable)
            {
                try{accepted=await session.TryChangeAutoRepeatModeAsync(enable?RepeatMode.Track:RepeatMode.None);}
                catch(Exception ex){Diagnostics.Log.Write("Native repeat",ex);}
            }
            if(_disposed || !_available.ContainsKey(session))return;
            if(!accepted && enable && allow && _allowRepeat && ReadTimeline(session)!=null && !NativeTrack(session))
            {
                var state=new TrackLoop();
                _loops.Add(session,state);
                try{session.MediaPropertiesChanged+=LoopMetadataChanged;}catch{}
                CheckIdentity(session,state);
                if(!_timer.IsEnabled){_timer.Tick+=TickLoops;_timer.Start();}
            }
        }
        catch(Exception ex){Diagnostics.Log.Write("Change repeat",ex);}
        finally
        {
            _changingRepeat.Remove(session);
            if(!_disposed){UpdateRepeat(session);ReleaseIfIdle();}
        }
    }
    private void LoopMetadataChanged(Session session,MediaPropertiesChangedEventArgs args)=>Post(()=>{
        if(_loops.TryGetValue(session,out var state))CheckIdentity(session,state);
    });
    private bool Active(Session s,TrackLoop state)=>!_disposed && _loops.TryGetValue(s,out var current) && current==state;
    private async void CheckIdentity(Session s,TrackLoop state)
    {
        int ticket=++state.Read;
        state.Checking=true;
        try
        {
            var props=await s.TryGetMediaPropertiesAsync();
            if(!Active(s,state) || ticket!=state.Read || props==null)return;
            if(!state.Matches(Clean(props.Title),Clean(props.Artist),Clean(props.AlbumTitle),props.TrackNumber))EndLoop(s);
        }
        catch(Exception ex){Diagnostics.Log.Write("Read repeat metadata",ex);}
        finally{if(ticket==state.Read)state.Checking=false;}
    }
    private void EndLoop(Session s)
    {
        if(!_loops.Remove(s))return;
        try{s.MediaPropertiesChanged-=LoopMetadataChanged;}catch{}
        if(_loops.Count==0){_timer.Stop();_timer.Tick-=TickLoops;}
        if(!_disposed)
        {
            UpdateRepeat(s);
            // Do not modify the session registry during enumeration.
            Post(ReleaseIfIdle);
        }
    }
    private void TickLoops(object? sender,EventArgs args)
    {
        int delay=850;
        foreach(var (session,state) in _loops.ToArray())
        {
            if(!Active(session,state))continue;
            var status=State(session);
            if(status is Status.Closed or Status.Stopped || NativeTrack(session)){EndLoop(session);continue;}
            if(status!=Status.Playing || state.Seeking || ReadTimeline(session) is not {} range)continue;
            double remaining=(range.End-range.Position)/1e7;
            delay=Math.Min(delay,remaining<=1.5?75:remaining<=5?300:750);
            if(!state.Ready(Environment.TickCount64))continue;
            bool dragging=(_session==session && _views.Any(v=>v.SeekBar.IsMouseCaptured)) ||
                (_channels.TryGetValue(session,out var channel) && channel._views.Any(v=>v.SeekBar.IsMouseCaptured));
            if(PlaybackPolicy.Rewind(true,dragging,remaining,(range.End-range.Start)/1e7))
                Rewind(session,state,range.Target(0));
        }
        if(_timer.Interval.TotalMilliseconds!=delay)_timer.Interval=TimeSpan.FromMilliseconds(delay);
    }
    private async void Rewind(Session s,TrackLoop state,long position)
    {
        state.Seeking=true;
        state.LastSeek=Environment.TickCount64;
        try
        {
            if(!await s.TryChangePlaybackPositionAsync(position) && Active(s,state))EndLoop(s);
        }
        catch(Exception ex)
        {
            if(Active(s,state))EndLoop(s);
            Diagnostics.Log.Write("Repeat seek",ex);
        }
        finally{state.Seeking=false;}
    }
}
