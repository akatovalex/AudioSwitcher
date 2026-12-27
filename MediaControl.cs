using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Storage.Streams;
using Windows.Media.Control;
using RepeatMode=Windows.Media.MediaPlaybackAutoRepeatMode;
using Session=Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using Manager=Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;
using Status=Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace AudioSwitch;

internal sealed partial class MediaSession
{
    private readonly Dictionary<Session,Status?> _available=new();
    private Session? _pin;
    private string _remembered="",_pinnedId="",_iconOwner="";
    private BitmapSource? _icon;
    private bool _sending,_repeatBusy,_fallback,_watching;
    private readonly DispatcherTimer _loop=new(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(140)};
    private long _lastRewind,_lastProbe;
    private static Status? State(Session s)
    {
        try{return s.GetPlaybackInfo()?.PlaybackStatus;}catch{return null;}
    }
    private static string Id(Session? s)
    {
        try{return s?.SourceAppUserModelId??"";}catch{return "";}
    }
    private static string Label(Session s)
    {
        var id=Id(s);
        var known=ErrorJournal.Product(id);
        if(known!="Other" && known!="None")return char.ToUpperInvariant(known[0])+known[1..];
        var name=id.Split('!')[0].Split('_')[0].Replace('\\','/').Split('/').Last();
        return name.Length==0?"Media":name[..Math.Min(name.Length,42)];
    }
    internal string SelectedLabel=>_session==null?"":Label(_session);
    internal bool Pinned=>_pin!=null;
    internal void Sources(ContextMenu menu)
    {
        Reconcile();
        void Add(string label,bool selected,Session? choice)
        {
            var item=new MenuItem{Header=label,IsChecked=selected};
            item.Click+=(_,_)=>{
                if(choice!=null && !_available.ContainsKey(choice))return;
                _pin=choice;_pinnedId=Id(choice);_remembered="";
                Diagnostics.Log.Step(choice==null?"Source automatic":"Source pinned");
                Reconcile(auto:choice==null);
            };
            menu.Items.Add(item);
        }
        Add(Loc.Instance.IsEnglish?"Automatic":"Автоматически",_pin==null,null);
        int i=0;
        foreach(var s in _available.Keys)
        {
            var suffix=_available[s]==Status.Playing?"  ▶":_available[s]==Status.Paused?"  Ⅱ":"";
            Add($"{++i}. {Label(s)}{suffix}",s==_pin,s);
        }
    }
    private void ListChanged(Manager sender,SessionsChangedEventArgs args)=>
        Post(()=>{if(sender==_manager)Reconcile();});
    private void Changed(Session sender,PlaybackInfoChangedEventArgs args)=>Post(()=>
    {
        if(!_available.TryGetValue(sender,out var old))return;
        var next=State(sender);
        _available[sender]=next;
        if(next!=old)Reconcile(next==Status.Playing?sender:null);
        else if(sender==_session)RefreshPlayback();
    });
    private void ReleaseSources()
    {
        foreach(var s in _available.Keys)try{s.PlaybackInfoChanged-=Changed;}catch{}
        _available.Clear();_pin=null;
        if(_manager!=null)try{_manager.SessionsChanged-=ListChanged;}catch{}
        StopLoop();
    }
    // Keep the exact session while visible. Restore by application only for a unique match.
    private void Reconcile(Session? fresh=null,bool auto=false)
    {
        if(_disposed || _manager==null || _views.Count==0)return;
        try
        {
            var current=_manager.GetCurrentSession();
            var list=_manager.GetSessions().Distinct().ToList();
            foreach(var s in _available.Keys.Except(list).ToArray())
            {
                try{s.PlaybackInfoChanged-=Changed;}catch{}
                _available.Remove(s);
                if(s==_pin){_pin=null;_pinnedId="";}
            }
            foreach(var s in list)
            {
                var state=State(s);
                if(!_available.TryGetValue(s,out var old))
                {
                    s.PlaybackInfoChanged+=Changed;
                    if(_session!=null && state==Status.Playing && (current==s || State(_session)!=Status.Playing))fresh=s;
                }
                else if(state==Status.Playing && old!=state)fresh=s;
                _available[s]=state;
            }
            int Index(Session? s)=>s==null?-1:list.IndexOf(s);
            int Unique(string owner)
            {
                if(owner.Length==0)return -1;
                var matches=list.Where(s=>Id(s)==owner).Take(2).ToList();
                return matches.Count==1?Index(matches[0]):-1;
            }
            int p=Unique(_pinnedId);
            if(_pin==null && p>=0)_pin=list[p];
            int last=auto?-1:Index(_session);
            if(last<0 && !auto && !list.Any(s=>_available[s]==Status.Playing))last=Unique(_remembered);
            int selected=PlaybackPolicy.Select(list.Count,Index(current),last,Index(_pin),Index(fresh),
                i=>_available[list[i]]==Status.Playing,i=>_available[list[i]]==Status.Paused);
            var next=selected<0?null:list[selected];
            if(next!=_session)
            {
                Unbind();_session=next;
                Diagnostics.Log.Source(Owner);Diagnostics.Log.Step("Media source changed");
                if(next!=null)
                {
                    next.MediaPropertiesChanged+=PropertiesChanged;
                    _remembered=Id(next);
                }
                RefreshPlayback();RefreshMetadata();
            }
            else RefreshPlayback();
        }
        catch(Exception ex){Diagnostics.Log.Write("Enumerate media sessions",ex);}
    }
    internal void Probe()
    {
        if(_disposed || _views.Count==0 || Environment.TickCount64-_lastProbe<12000)return;
        _lastProbe=Environment.TickCount64;
        if(_manager==null){Start(++_generation);return;}
        var previous=_session;
        Reconcile();
        if(_session!=null && previous==_session && _status==Status.Playing)RefreshMetadata(probe:true);
    }

    private bool NativeRepeat
    {
        get{try{return _session?.GetPlaybackInfo()?.Controls?.IsRepeatEnabled==true;}catch{return false;}}
    }
    private bool IsRepeating
    {
        get{try{return _fallback || _session?.GetPlaybackInfo()?.AutoRepeatMode==RepeatMode.Track;}catch{return _fallback;}}
    }
    internal void SyncRepeat(MediaStrip strip)
    {
        if(_fallback && !_views.Any(v=>v.AllowFallback))StopLoop();
        strip.ShowRepeat(IsRepeating,NativeRepeat,strip.AllowFallback && Timeline()!=null);
    }
    internal async void ToggleRepeat(bool allowFallback)
    {
        if(_repeatBusy || _session is not {} s)return;
        var rev=Revision;
        _repeatBusy=true;
        try
        {
            if(_fallback){StopLoop();Publish();return;}
            bool on=!IsRepeating;
            bool accepted=false;
            if(NativeRepeat || !on)
            {
                try{accepted=await s.TryChangeAutoRepeatModeAsync(on?RepeatMode.Track:RepeatMode.None);}
                catch(Exception ex){Diagnostics.Log.Write("Native repeat",ex);}
            }
            if(_session!=s || rev!=Revision)return;
            if(!accepted && on && allowFallback && Timeline()!=null && _views.Any(v=>v.AllowFallback))
            {
                _fallback=true;_loop.Tick+=LoopTick;_loop.Start();
            }
            Publish();
        }
        catch(Exception ex){Diagnostics.Log.Write("Change repeat",ex);}
        finally{_repeatBusy=false;}
    }
    private void StopLoop()
    {
        _fallback=false;_loop.Stop();_loop.Tick-=LoopTick;
    }
    private async void LoopTick(object? sender,EventArgs e)
    {
        if(_watching || !_fallback || _session is not {} session || Timeline() is not {} t ||
            !PlaybackPolicy.Rewind(State(session)==Status.Playing,_views.Any(v=>v.SeekBar.IsMouseCaptured),
                (t.End-t.Position)/1e7,(t.End-t.Start)/1e7) || Environment.TickCount64-_lastRewind<1300)return;
        _watching=true;_lastRewind=Environment.TickCount64;
        int rev=Revision;
        try
        {
            if(!await session.TryChangePlaybackPositionAsync(t.Target(0)) && rev==Revision){StopLoop();Publish();}
        }
        catch(Exception ex){if(rev==Revision)StopLoop();Diagnostics.Log.Write("Repeat seek",ex);}
        finally{_watching=false;}
    }

    private static async Task<BitmapSource?> ReadImage(IRandomAccessStreamReference image)
    {
        using var stream=await image.OpenReadAsync();
        if(stream.Size is 0 or >4194304)return null;
        var size=(uint)stream.Size;
        using var reader=new DataReader(stream.GetInputStreamAt(0));
        if(await reader.LoadAsync(size)!=size)return null;
        var bytes=new byte[size];reader.ReadBytes(bytes);
        return await Task.Run(()=>Decode(bytes));
    }
    private async Task<BitmapSource?> AppImage(string owner)
    {
        if(owner.Length==0)return null;
        if(_iconOwner==owner && _icon!=null)return _icon;
        BitmapSource? image=null;
        try
        {
            int split=owner.IndexOf('!');
            if(split>0)
            {
                var family=owner[..split];
                image=await Task.Run(async ()=>{
                    var package=new Windows.Management.Deployment.PackageManager().FindPackagesForUser("",family).FirstOrDefault();
                    if(package==null)return null;
                    var items=await package.GetAppListEntriesAsync();
                    var logo=items.FirstOrDefault(a=>a.AppUserModelId==owner)?.DisplayInfo.GetLogo(new Windows.Foundation.Size(32,32));
                    return logo==null?null:await ReadImage(logo);
                });
            }
        }
        catch(Exception){ /* Desktop players may have no packaged logo. */ }
        image??=await Task.Run(()=>AudioManager.BrowserLogo(owner));
        if(Owner==owner && _views.Count>0){_iconOwner=owner;_icon=image;}
        return image;
    }
    private async Task RetryArtwork(int ticket,Session session)
    {
        await Task.Delay(1300);
        if(ticket==_read && session==_session && _art && _views.Count>0)RefreshMetadata(probe:true,retry:true);
    }
    private async void RefreshMetadata(bool probe=false,bool retry=false)
    {
        var session=_session;
        if(session==null || _views.Count==0)return;
        int revision=++_read;
        try
        {
            var m=await session.TryGetMediaPropertiesAsync();
            if(revision!=_read || session!=_session)return;
            string title=Clean(m?.Title),artist=Clean(m?.Artist);
            if(artist.Length==0)artist=Clean(m?.AlbumArtist);
            bool changed=title!=_title || artist!=_artist;
            if(changed)
            {
                if(probe){Revision++;foreach(var view in _views.ToArray())view.ResetSource();}
                StopLoop();
                _title=title;_artist=artist;_cover=_fallbackLogo=null;
                Diagnostics.Log.Step("Track changed");
            }
            if(changed || !probe)Publish();
            if(!_art || _status is Status.Stopped or Status.Closed)return;
            if(!retry && (changed || !probe))_=RetryArtwork(revision,session);
            BitmapSource? image=null;
            if(m?.Thumbnail!=null)
            {
                try{image=await ReadImage(m.Thumbnail);}
                catch(Exception ex){Diagnostics.Log.Write("Read album art",ex);}
            }
            if(revision!=_read || session!=_session || !_art)return;
            var fallback=image==null?await AppImage(Owner):null;
            if(revision!=_read || session!=_session || !_art)return;
            _cover=image;_fallbackLogo=fallback;Publish();
        }
        catch(Exception ex)
        {
            if(revision!=_read)return;
            Diagnostics.Log.Write("Read track metadata",ex);
            if(!probe){_title=_artist="";_cover=_fallbackLogo=null;Publish();}
        }
    }
}

public sealed partial class AudioManager
{
    internal static BitmapSource? BrowserLogo(string id)
    {
        var product=ErrorJournal.Product(id);
        if(product=="Other")
        {
            if(!id.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))return null;
            product=id.Replace('\\','/').Split('/').Last()[..^4];
        }
        if(product=="None" || product.Length is 0 or >64)return null;
        Process[] processes=Array.Empty<Process>();
        try
        {
            processes=Process.GetProcessesByName(product=="Edge"?"msedge":product);
            foreach(var process in processes)
            {
                string? path=TryGetProcessPath((uint)process.Id);
                if(path==null || path.StartsWith(@"\\",StringComparison.Ordinal))continue;
                var info=new SHFILEINFO();
                if(SHGetFileInfo(path,0,ref info,(uint)Marshal.SizeOf(info),SHGFI_ICON|SHGFI_SMALLICON)==0 || info.hIcon==0)continue;
                try
                {
                    var bmp=Imaging.CreateBitmapSourceFromHIcon(info.hIcon,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
                    bmp.Freeze();return bmp;
                }
                finally{DestroyIcon(info.hIcon);}
            }
        }
        catch(Exception){}
        finally{foreach(var p in processes)p.Dispose();}
        return null;
    }
}
public partial class MediaStrip
{
    internal bool TraySurface {get;set;}
    private SurfaceMode SurfaceKind=>_compact?SurfaceMode.Mini:TraySurface?SurfaceMode.Tray:SurfaceMode.Main;
    internal bool AllowFallback=>_options?.AllowSeekRepeat==true;
    internal void ShowRepeat(bool active,bool native,bool seek)
    {
        bool en=Loc.Instance.IsEnglish;
        RepeatKey.IsEnabled=active || native || AllowFallback && seek;
        RepeatKey.Opacity=RepeatKey.IsEnabled?1:.42;
        RepeatKey.SetResourceReference(BackgroundProperty,active?"AccentSoftBgBrush":"PillTrackBgBrush");
        RepeatKey.SetResourceReference(ForegroundProperty,active?"AccentBrush":"TextSecondaryBrush");
        RepeatKey.ToolTip=active?(en?"Stop repeating":"Выключить повтор"):RepeatKey.IsEnabled?
            (en?"Repeat this track":"Повторять трек"):(en?"Repeat unavailable. See player settings.":"Повтор недоступен. См. настройки плеера.");
        SourceKey.ToolTip=(en?"Media source":"Источник медиа")+" · "+_source?.SelectedLabel;
        SourceKey.SetResourceReference(ForegroundProperty,_source?.Pinned==true?"AccentBrush":"TextSecondaryBrush");
    }
    private void ChangeRepeat(object sender,RoutedEventArgs e)=>_source?.ToggleRepeat(AllowFallback);
    private void ChooseSource(object sender,RoutedEventArgs e)
    {
        if(_source==null)return;
        var menu=new ContextMenu{PlacementTarget=SourceKey,Placement=PlacementMode.Bottom};
        _source.Sources(menu);
        var w=Window.GetWindow(this);
        if(w is TrayFlyoutWindow tray)
        {
            tray.MenuStatus(true);tray.HoldGlass(true);
            menu.Closed+=(_,_)=>{tray.MenuStatus(false);tray.HoldGlass(false);};
        }
        else if(w is MainWindow main)main.HoldMenu(main,menu);
        menu.IsOpen=true;
    }
}
