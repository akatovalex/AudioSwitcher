using AudioSwitch;
using Session=Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using Status=Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;
using RepeatMode=Windows.Media.MediaPlaybackAutoRepeatMode;

// Portable test doubles for the external session interfaces used by the repeat and presence logic.
// The release app and WPF harness do not compile this file.
namespace System.Windows.Threading
{
    internal enum DispatcherPriority { Normal }
    internal sealed class DispatcherTimer
    {
        internal DispatcherTimer(DispatcherPriority _) {}
        internal TimeSpan Interval {get;set;}
        internal bool IsEnabled {get;private set;}
        internal event EventHandler? Tick;
        internal void Start()=>IsEnabled=true;
        internal void Stop()=>IsEnabled=false;
        internal void Advance(){if(IsEnabled)Tick?.Invoke(this,EventArgs.Empty);}
    }
}
namespace Windows.Media
{
    internal enum MediaPlaybackAutoRepeatMode { None,Track }
}
namespace Windows.Media.Control
{
    internal enum GlobalSystemMediaTransportControlsSessionPlaybackStatus { Paused,Playing,Stopped,Closed,Opened,Changing }
    internal sealed class MediaPropertiesChangedEventArgs {}
    internal sealed class GlobalSystemMediaTransportControlsSession
    {
        internal event Action<Session,MediaPropertiesChangedEventArgs>? MediaPropertiesChanged;
        internal bool IsRepeatEnabled {get;init;}
        internal RepeatMode AutoRepeatMode {get;set;}
        internal Status StatusNow {get;set;}=Status.Playing;
        internal string Title {get;set;}="Track";
        internal string Artist=>"Example";
        internal string AlbumTitle=>"";
        internal int TrackNumber=>1;
        internal bool Decline {get;init;}
        internal bool CanSeek {get;set;}=true;
        internal long Position {get;set;}=999_000_000;
        internal int Calls {get;private set;}
        internal bool Listening=>MediaPropertiesChanged!=null;
        internal Session Controls=>this;
        internal Session GetPlaybackInfo()=>this;
        internal void Notify()=>MediaPropertiesChanged?.Invoke(this,new());
        internal Task<Session> TryGetMediaPropertiesAsync()=>Task.FromResult(this);
        internal Task<bool> TryChangeAutoRepeatModeAsync(RepeatMode mode)
        {
            if(!Decline)AutoRepeatMode=mode;
            return Task.FromResult(!Decline);
        }
        internal Task<bool> TryChangePlaybackPositionAsync(long target)
        {
            Calls++;
            Position=target;
            return Task.FromResult(CanSeek);
        }
    }
}
namespace AudioSwitch
{
    internal sealed class MediaStrip
    {
        internal bool IsMouseCaptured {get;set;}
        internal bool AllowFallback=>true;
        internal MediaStrip SeekBar=>this;
        internal bool Lit {get;private set;}
        internal void ShowRepeat(bool active,bool native,bool rewind)=>Lit=active;
    }
    internal sealed partial class MediaSession
    {
        private readonly Dictionary<Session,Status?> _available=new();
        private readonly Dictionary<Session,MediaSession> _channels=new();
        private readonly HashSet<MediaStrip> _views=new();
        private bool _disposed;
        private Session? _session;
        private MediaSession Hub=>this;
        private static void Post(Action a)=>a();
        private static string Clean(string s)=>s.Trim();
        private void ReleaseIfIdle(){}
        private static Status State(Session s)=>s.StatusNow;
        private SeekRange? Timeline()=>ReadTimeline(_session);
        private static SeekRange? ReadTimeline(Session? s)=>s?.CanSeek==true?
            new SeekRange(0,1_000_000_000,0,1_000_000_000,s.Position):null;

        internal static void CheckPresence(Action<bool,string> check)
        {
            var hub=new MediaSession();
            var first=new Session();
            var second=new Session();
            hub._available[first]=hub._available[second]=Status.Stopped;
            check(!hub.ObserveTrack(first,Status.Stopped,"Old title"),"Do not revive an unseen stopped player");
            check(hub.ObserveTrack(first,Status.Playing,"Song","Artist",true),"Register the exact playing source");
            foreach(var state in new Status?[]{Status.Paused,Status.Stopped,Status.Opened,Status.Changing,null})
            {
                hub._available[first]=state;
                check(hub.ObserveTrack(first,state),"Retain an open track through "+state);
                check(KeepIdleMetadata(state,"","","Song","Artist",true),"Keep last good metadata while idle");
                check(!KeepIdleMetadata(state,"Different track","","Song","Artist",true),"Accept new track metadata");
                check(!hub.ObserveTrack(second,Status.Stopped,"Stale"),"A different idle tab does not inherit playback");
            }
            for (int i=0;i<7200;i++)hub.ObserveTrack(first,Status.Stopped);
            check(hub._knownTracks.Count==1,"An idle session has bounded lifetime storage without a timeout");
            check(!hub.ObserveTrack(first,Status.Closed,"old","artist",true) && hub._knownTracks.Count==0,
                "A closed session immediately drops its track");
            hub.ObserveTrack(second,Status.Paused,"Track");
            hub._available.Remove(second);
            check(!hub.ObserveTrack(second,Status.Playing,"Late update") && hub._knownTracks.Count==0,
                "A late event cannot revive a missing session");
            check(PlaybackPolicy.Select(2,0,1,-1,-1,i=>false,i=>i==0,i=>i==1)==1,
                "An idle browser keeps its own controls beside another paused source");
            check(PlaybackPolicy.Select(2,0,1,-1,0,i=>i==0,i=>false,i=>i==1)==0,
                "A newly playing source still wins over idle");
        }

        internal static void CheckRepeat(Action<bool,string> check)
        {
            var hub=new MediaSession();
            var chrome=new Session();
            var edge=new Session{IsRepeatEnabled=true,Decline=true};
            var view=new MediaStrip();
            hub._available[chrome]=hub._available[edge]=Status.Playing;
            hub._views.Add(view);
            hub._session=chrome;
            hub.ToggleRepeat(true);
            check(view.Lit && chrome.Listening && hub._timer.IsEnabled,"Start fallback for Chrome");
            hub._session=edge;
            hub.SyncRepeat(view);
            check(!view.Lit,"Do not transfer the repeat flag to another player");
            hub.ToggleRepeat(true);
            check(view.Lit && hub._loops.Count==2 && edge.Listening,"Fallback after the other player declines native repeat");
            hub._views.Clear();hub._session=null;
            edge.StatusNow=Status.Paused;
            hub._timer.Advance();
            check(chrome.Position==0 && chrome.Calls==1 && edge.Calls==0,"Hidden player rewinds without waking a paused source");
            edge.StatusNow=Status.Playing;
            hub._timer.Advance();
            check(edge.Position==0 && chrome.Calls==1 && hub._loops.Count==2,"Two background players remain independent");
            hub._views.Add(view);hub._session=edge;hub.SyncRepeat(view);
            check(view.Lit,"Reopen a player with repeat still selected");
            chrome.Notify();
            check(hub._loops.Count==2,"A metadata refresh alone is not a song change");
            chrome.Title="Other track";chrome.Notify();
            check(!chrome.Listening && edge.Listening && hub._loops.Count==1,"Stop only the player that changed songs");
            hub.ToggleRepeat(true);
            check(!view.Lit && !edge.Listening && !hub._timer.IsEnabled,"Last loop releases the timer and subscriptions");
            var native=new Session{IsRepeatEnabled=true};
            hub._available[native]=Status.Playing;hub._session=native;hub.ToggleRepeat(true);
            check(view.Lit && native.AutoRepeatMode==RepeatMode.Track && !hub._timer.IsEnabled,"Native repeat has priority");
            hub.ToggleRepeat(true);
            check(!view.Lit && native.AutoRepeatMode==RepeatMode.None,"Release native repeat");
            hub._session=chrome;chrome.Position=999_000_000;view.IsMouseCaptured=true;
            hub.ToggleRepeat(true);hub._timer.Advance();
            check(chrome.Calls==1 && view.Lit,"Manual seeking wins");
            hub.SetRepeatPolicy(false);
            check(!view.Lit && !chrome.Listening && !hub._timer.IsEnabled,"Disabling fallback ends programmed repeats");
            hub.SetRepeatPolicy(true);chrome.CanSeek=false;hub.ToggleRepeat(true);
            check(!view.Lit && !hub._timer.IsEnabled,"No simulated repeat on a non-seekable stream");
            hub._disposed=true;
        }
    }
}
