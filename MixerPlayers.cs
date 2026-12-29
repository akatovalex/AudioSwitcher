using System.Windows;
using System.Windows.Controls;
using Windows.Media.Control;
using Session=Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using Status=Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace AudioSwitch;

// The host occupies no space until a matching Windows transport session exists.
public sealed class MixerPlayers : StackPanel
{
    private MediaSession? _hub;
    internal bool InTray {get; private set;}
    internal AppSessionVm? ApplicationRow=>DataContext as AppSessionVm;
    internal PlayerPlace Place=>InTray?PlayerPlace.TrayApps:PlayerPlace.Apps;
    private readonly Dictionary<MediaSession,MediaStrip> _strips=new();
    public MixerPlayers()
    {
        SizeChanged+=(_,e)=>
        {
            if(e.HeightChanged && Window.GetWindow(this) is TrayFlyoutWindow tray)
                tray.ApplicationPlayerHeightChanged(this);
        };
        Loaded+=(_,_)=>Link();
        Unloaded+=(_,_)=>Unlink();
        IsVisibleChanged+=(_,_)=>Link();
        DataContextChanged+=(_,_)=>Link();
    }
    private void Link()
    {
        if(!IsLoaded || !IsVisible || ApplicationRow is not {IsSystemSounds:false})
        {
            Unlink();return;
        }
        var window=Window.GetWindow(this);
        InTray=window is TrayFlyoutWindow;
        var root=window is TrayFlyoutWindow tray?tray.Controller:window as MainWindow;
        if(root==null)return;
        if(root.Media!=_hub){Unlink();_hub=root.Media;}
        _hub.Register(this,root.Settings);
    }
    private void Unlink()
    {
        var before=_hub;
        _hub=null;
        foreach(var strip in _strips.Values)strip.Suspend(true);
        _strips.Clear();
        bool hadPlayers=Children.Count!=0;
        Children.Clear();
        if(hadPlayers && Window.GetWindow(this) is TrayFlyoutWindow tray)
            tray.ApplicationPlayerHeightChanged(this);
        before?.Unregister(this);
    }
    internal void ShowPlayers(IReadOnlyList<MediaSession> sources,AppSettings settings,bool refresh)
    {
        int previousCount=Children.Count;
        foreach(var old in _strips.Keys.Where(s=>!sources.Contains(s)).ToArray())
        {
            var view=_strips[old];
            view.Suspend(true);
            Children.Remove(view);
            _strips.Remove(old);
        }
        foreach(var source in sources)
        {
            if(_strips.TryGetValue(source,out var existing))
            {
                if(refresh)existing.Configure(source,settings);
                continue;
            }
            var strip=new MediaStrip{TraySurface=InTray,Margin=new Thickness(0,3,0,0)};
            strip.SetPlace(Place);
            strip.Configure(source,settings);
            _strips.Add(source,strip);
            Children.Add(strip);
        }
        if(previousCount!=Children.Count && Window.GetWindow(this) is TrayFlyoutWindow tray)
            tray.ApplicationPlayerHeightChanged(this);
    }
}
public partial class TrayFlyoutWindow
{
    internal MainWindow Controller=>_controller;
}

internal sealed partial class MediaSession
{
    private readonly MediaSession? _parent;
    private readonly Session? _fixed;
    private MediaSession Hub=>_parent??this;
    private readonly Dictionary<Session,MediaSession> _channels=new();
    private readonly HashSet<MixerPlayers> _rows=new();
    private bool _connecting,_mainSuspended;
    private AppSettings? _settings;
    internal MediaSession(){}
    private MediaSession(MediaSession owner,Session target){_parent=owner;_fixed=target;}
    private bool Interested(MixerPlayers r)=>_settings!=null && (r.InTray || !_mainSuspended) && _settings.PlayerVisible(r.Place);
    private bool NeedViews=>_views.Count!=0 || _rows.Any(r=>Interested(r) ||
        (_settings?.PrioritizePlayingApps==true && (r.InTray || !_mainSuspended)));
    private readonly MixerOrder _order=new();
    internal void ObserveAudio(AppSessionVm app,float peak)
    {
        if(_settings?.PrioritizePlayingApps==true)
            _order.Audible(app.ProcessId,peak,app.IsEffectivelyMuted,Environment.TickCount64);
    }
    internal void SortApps(List<AppSessionSnapshot> apps,bool speakerBelow)
    {
        var now=Environment.TickCount64;
        _order.Prune(now);
        var sources=new Dictionary<string,TransportRank>(StringComparer.OrdinalIgnoreCase);
        foreach(var (s,state) in _available)
        {
            if(!_knownTracks.Contains(s))continue;
            var id=MediaIdentity.Key(Id(s));
            if(id.Length==0)continue;
            if(!sources.ContainsKey(id) || state==Status.Playing)
                sources[id]=state==Status.Playing?TransportRank.Playing:TransportRank.Paused;
        }
        // OrderBy is stable. The saved user order remains the tie breaker.
        var ranked=apps.OrderBy(a=>MixerOrder.Rank(speakerBelow,sources.GetValueOrDefault(a.AppKey),
            _order.Audible(a.ProcessId,a.PeakLevel,a.IsMuted || a.VolumePercent==0,now))).ToArray();
        for(int i=0;i<ranked.Length;i++)apps[i]=ranked[i];
    }
    private bool Needed=>TrackLoop.NeedManager(NeedViews,_changingRepeat.Count,_loops.Count);

    internal void Register(MixerPlayers row,AppSettings settings)
    {
        _settings=settings;_rows.Add(row);
        UpdatePlayers(false);
    }
    internal void Unregister(MixerPlayers row)
    {
        if(!_rows.Remove(row))return;
        UpdatePlayers(false);
    }
    internal void ApplyPlayers(AppSettings settings)
    {
        _settings=settings;
        SetRepeatPolicy(settings.AllowSeekRepeat);
        UpdatePlayers(true);
    }
    internal void SuspendRows(bool suspend)
    {
        if(_mainSuspended==suspend)return;
        _mainSuspended=suspend;
        UpdatePlayers(false);
    }
    private void UpdatePlayers(bool refresh)
    {
        if(_disposed || _parent!=null)return;
        EnsureManager();
        SyncPlayers(refresh);
        ReleaseIfIdle();
    }
    private void EnsureManager()
    {
        if(_disposed || _parent!=null || _manager!=null || _connecting || !Needed)return;
        _connecting=true;
        Start(++_generation);
    }
    private void ReleaseIfIdle()
    {
        if(_disposed)return;
        if(_parent!=null)
        {
            if(_views.Count==0)Unbind();
            return;
        }
        if(!Needed){Stop();return;}
        if(!NeedViews && _session!=null){Unbind();_icon=null;}
    }
    private void SyncPlayers(bool refresh=false)
    {
        if(_settings==null || _disposed)return;
        var rows=_rows.ToArray();
        var targets=new Dictionary<MixerPlayers,List<MediaSession>>();
        var inUse=new HashSet<Session>();
        if(rows.Length>0)
        foreach(var session in _available.Keys)
        {
            if(!_knownTracks.Contains(session))continue;
            string id=Id(session);
            // Duplicate audio processes cannot be correlated to browser tabs by PID.
            // Render each session once per surface and never use a global command here.
            foreach(var row in rows.Where(r=>Interested(r) && r.ApplicationRow is {} app &&
                MediaIdentity.Matches(app.AppKey,id)).GroupBy(r=>r.InTray)
                .Select(g=>g.OrderByDescending(r=>_order.Recent(r.ApplicationRow!.ProcessId,Environment.TickCount64)).ThenBy(r=>r.ApplicationRow!.ProcessId).First()))
            {
                if(!_channels.TryGetValue(session,out var channel))
                    _channels.Add(session,channel=new MediaSession(this,session));
                inUse.Add(session);
                if(!targets.TryGetValue(row,out var list))targets.Add(row,list=new());
                list.Add(channel);
            }
        }
        foreach(var row in rows)
            row.ShowPlayers(targets.TryGetValue(row,out var list)?list:Array.Empty<MediaSession>(),_settings,refresh);
        foreach(var session in _channels.Keys.Except(inUse).ToArray())
        {
            _channels[session].Dispose();
            _channels.Remove(session);
        }
    }
    private void ConnectFixed(Session s)
    {
        _session=s;
        try{s.MediaPropertiesChanged+=PropertiesChanged;}
        catch(Exception ex){Diagnostics.Log.Write("Subscribe to track",ex);}
        RefreshPlayback();
        RefreshMetadata();
    }
}
