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
        internal string AppId {get;init;}="";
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
        private static string Id(Session? s)=>s?.AppId??"";
        private static Status State(Session s)=>s.StatusNow;
        private SeekRange? Timeline()=>ReadTimeline(_session);
        private static SeekRange? ReadTimeline(Session? s)=>s?.CanSeek==true?
            new SeekRange(0,1_000_000_000,0,1_000_000_000,s.Position):null;

        internal static void CheckWheel(Action<bool,string> check)
        {
            var hub=new MediaSession();
            Session Add(string id,Status status)
            {
                var s=new Session{AppId=id,StatusNow=status};
                hub._available.Add(s,status);
                hub.ObserveTrack(s,status);
                return s;
            }
            check(hub.SourceChoices().SequenceEqual(new Session?[]{null}) &&
                !hub.MoveSourceSelection(1) && !hub.MoveSourceSelection(-1),"Automatic is the only row without sessions");
            var a=Add("chrome",Status.Paused);
            hub._session=a;
            check(!hub.MoveSourceSelection(-1) && !hub.Pinned,"At the top, up keeps Automatic");
            check(hub.MoveSourceSelection(1) && hub._pin==a && hub._pinnedId=="chrome",
                "One source can be pinned even when it already plays in automatic mode");
            check(!hub.MoveSourceSelection(1) && hub._pin==a,"Down cannot wrap from the last entry");
            hub._remembered="chrome";
            check(hub.MoveSourceSelection(-1) && !hub.Pinned && hub._pinnedId=="" && hub._remembered=="",
                "Up from the first row removes the pin and stale owner");
            var b=Add("chrome",Status.Playing);
            var c=Add("msedge",Status.Paused);
            var d=Add("spotify",Status.Playing);
            hub._session=d;
            Session?[] rows=[null,a,b,c,d];
            check(hub.SourceChoices().SequenceEqual(rows),"Wheel and menu list each browser tab in the same order");
            check(hub.MoveSourceSelection(1) && hub._pin==a,"Scroll from the checked Automatic row, not the playing session");
            check(hub.MoveSourceSelection(1) && hub._pin==b && hub.MoveSourceSelection(-1) && hub._pin==a,
                "Move in both directions between two sessions from one application");
            check(hub.MoveSourceSelection(300) && hub._pin==d && !hub.MoveSourceSelection(1) &&
                hub.MoveSourceSelection(-1) && hub._pin==c,"A fast scroll stops at the bottom and reverses immediately");
            check(hub.MoveSourceSelection(-300) && !hub.Pinned && !hub.MoveSourceSelection(-1) &&
                hub.MoveSourceSelection(1) && hub._pin==a,"A fast scroll stops at Automatic and reverses immediately");
            foreach(int start in Enumerable.Range(0,rows.Length))
            foreach(int steps in new[]{int.MinValue,-20,-4,-3,-2,-1,0,1,2,3,4,20,int.MaxValue})
            {
                hub.PinSource(rows[start]);
                int stop=steps < -start ? 0 : steps>=rows.Length-start ? rows.Length-1 : start+steps;
                bool changed=hub.MoveSourceSelection(steps);
                check(changed==(start!=stop) && hub._pin==rows[stop] && hub._pinnedId==Id(rows[stop]),
                    "Selection stays at the closest boundary for every starting row");
            }
            hub.PinSource(b);
            hub._available[c]=Status.Stopped;
            check(hub.MoveSourceSelection(1) && hub._pin==c,"An idle menu entry remains selectable");
            hub._available[c]=Status.Closed;
            hub.PinSource(b);
            check(hub.MoveSourceSelection(1) && hub._pin==d && hub.MoveSourceSelection(-1) && hub._pin==b,
                "Closed sessions are excluded in both directions");
            hub._available.Remove(b);
            check(hub.MoveSourceSelection(-1) && !hub.Pinned && hub.MoveSourceSelection(1) && hub._pin==a,
                "A missing session cannot reappear through scrolling");
            check(hub._available.Keys.All(s=>s.Calls==0),"Changing the target sends no seek commands");
            var wheel=new MediaWheel();
            check(wheel.Take(-120,100)==1 && wheel.Take(240,115)==-2,"Wheel direction and detents");
            check(wheel.Take(40,200)==0 && wheel.Take(40,210)==0 && wheel.Take(40,220)==-1,"Accumulate small deltas");
            check(wheel.Take(100,300)==0 && wheel.Take(-60,310)==0 && wheel.Take(-60,320)==1,"Discard reversed partial steps");
            check(wheel.Take(90,400)==0 && wheel.Take(40,1700)==0,"Do not carry an old partial step");
            wheel.Reset();
            check(wheel.Take(80,1701)==0 && wheel.Take(0,1705)==0 && wheel.Take(40,1800)==-1,"Hover change resets the wheel");
            hub.PinSource(null);
            check(!hub.MoveSourceSelection(wheel.Take(-60,1900)) && !hub.Pinned &&
                hub.MoveSourceSelection(wheel.Take(-60,1901)) && hub._pin==a &&
                hub.MoveSourceSelection(wheel.Take(120,1950)) && !hub.Pinned,
                "Precision-wheel down pins row one and up restores Automatic");
        }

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
