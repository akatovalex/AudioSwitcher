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
    private string _iconOwner="";
    private BitmapSource? _icon;
    private bool _sending;
    private long _lastProbe;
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
    internal void ScrollSources(int steps)
    {
        if(steps!=0 && _fixed==null)Reconcile(wheel:steps);
    }

    internal void Sources(ContextMenu menu)
    {
        Reconcile();
        MenuItem Add(string label,bool selected,Session? choice)
        {
            var item=new MenuItem{Header=label,IsChecked=selected};
            item.Click+=(_,_)=>{
                if(choice!=null && !_available.ContainsKey(choice))return;
                PinSource(choice);
                Reconcile(auto:choice==null);
            };
            menu.Items.Add(item);
            return item;
        }
        static async Task Describe(MenuItem item,Session s,string label)
        {
            try
            {
                string title=Clean((await s.TryGetMediaPropertiesAsync())?.Title);
                if(title.Length==0)return;
                item.ToolTip=label+" · "+title;
                int len=Math.Min(title.Length,44);
                if(char.IsHighSurrogate(title[len-1]))len--;
                item.Header=label+" · "+title[..len].Replace("_","__")+(title.Length>len?"…":"");
            }
            catch(Exception ex){Diagnostics.Log.Write("Source menu title",ex);}
        }
        var rows=SourceChoices();
        for(int i=0;i<rows.Count;i++)
        {
            var s=rows[i];
            if(s==null)
            {
                Add(Loc.Instance.IsEnglish?"Automatic":"Автоматически",!Pinned,null);
                continue;
            }
            var suffix=_available[s]==Status.Playing?"  ▶":_available[s]==Status.Paused?"  Ⅱ":"";
            string label=$"{i}. {Label(s)}{suffix}";
            var item=Add(label,s==_pin,s);
            if(rows.Count(other=>other!=null && Id(other)==Id(s))>1)_=Describe(item,s,label);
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
        if(_channels.TryGetValue(sender,out var lane))lane.RefreshPlayback();
    });
    private void ReleaseSources()
    {
        foreach(var s in _available.Keys)try{s.PlaybackInfoChanged-=Changed;}catch{}
        _available.Clear();_knownTracks.Clear();_pin=null;
        if(_manager!=null)try{_manager.SessionsChanged-=ListChanged;}catch{}
    }
    // Keep the exact session while visible. Restore by application only for a unique match.
    private void Reconcile(Session? fresh=null,bool auto=false,int wheel=0)
    {
        if(_disposed || _manager==null || !Needed)return;
        try
        {
            var current=_manager.GetCurrentSession();
            var list=_manager.GetSessions().Distinct().ToList();
            var states=list.ToDictionary(s=>s,State);
            // A session can report Closed one notification before it leaves the list.
            list.RemoveAll(s=>states[s]==Status.Closed);
            foreach(var s in _available.Keys.Except(list).ToArray())
            {
                try{s.PlaybackInfoChanged-=Changed;}catch{}
                _available.Remove(s);
                _knownTracks.Remove(s);
                EndLoop(s);
                if(s==_pin){_pin=null;_pinnedId="";}
            }
            foreach(var s in list)
            {
                var state=states[s];
                if(!_available.TryGetValue(s,out var old))
                {
                    s.PlaybackInfoChanged+=Changed;
                    if(_session!=null && state==Status.Playing && (current==s || State(_session)!=Status.Playing))fresh=s;
                }
                else if(state==Status.Playing && old!=state)fresh=s;
                _available[s]=state;
                ObserveTrack(s,state);
            }
            SyncPlayers();
            if(!NeedViews)return;
            int Index(Session? s)=>s==null?-1:list.IndexOf(s);
            int Unique(string owner)
            {
                if(owner.Length==0)return -1;
                var matches=list.Where(s=>Id(s)==owner).Take(2).ToList();
                return matches.Count==1?Index(matches[0]):-1;
            }
            int p=Unique(_pinnedId);
            if(_pin==null && p>=0)_pin=list[p];
            // Start at the checked menu row, including after a session restore.
            // Returning to Automatic follows the same arbitration as a menu click.
            if(wheel!=0 && MoveSourceSelection(wheel))auto=!Pinned;
            int last=auto?-1:Index(_session);
            if(last<0 && !auto && !list.Any(s=>_available[s]==Status.Playing))last=Unique(_remembered);
            int selected=PlaybackPolicy.Select(list.Count,Index(current),last,Index(_pin),Index(fresh),
                i=>_available[list[i]]==Status.Playing,i=>_available[list[i]]==Status.Paused,
                i=>_knownTracks.Contains(list[i]));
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
        if(_disposed || !NeedViews)return;
        foreach(var lane in _channels.Values)
            foreach(var view in lane._views.ToArray())view.RefreshOverlay();
        if(Environment.TickCount64-_lastProbe<12000)return;
        _lastProbe=Environment.TickCount64;
        if(_manager==null){EnsureManager();return;}
        var previous=_session;
        Reconcile();
        foreach(var lane in _channels.Values)
        {
            lane.RefreshPlayback();
            if(lane._status==Status.Playing)lane.RefreshMetadata(probe:true);
        }
        if(_session!=null && previous==_session && _status==Status.Playing)RefreshMetadata(probe:true);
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
            if(revision!=_read || session!=_session || m==null || _status==Status.Closed)return;
            string title=Clean(m.Title),artist=Clean(m.Artist);
            if(artist.Length==0)artist=Clean(m.AlbumArtist);
            if (KeepIdleMetadata(_status,title,artist,_title,_artist,_cover!=null)) return;
            bool changed=title!=_title || artist!=_artist;
            if(changed)
            {
                if(probe){Revision++;foreach(var view in _views.ToArray())view.ResetSource();}
                _title=title;_artist=artist;_cover=_fallbackLogo=null;
                Diagnostics.Log.Step("Track changed");
            }
            if(changed || !probe)Publish();
            if(!_art || _status==Status.Closed || (_status==Status.Stopped && !Hub._knownTracks.Contains(session)))return;
            if(!retry && (changed || !probe))_=RetryArtwork(revision,session);
            BitmapSource? image=null;
            if(m.Thumbnail!=null)
            {
                try{image=await ReadImage(m.Thumbnail);}
                catch(Exception ex){Diagnostics.Log.Write("Read album art",ex);}
            }
            if(revision!=_read || session!=_session || !_art)return;
            if(image==null && !changed && _status!=Status.Playing && _cover!=null)return;
            var fallback=image==null?await AppImage(Owner):null;
            if(revision!=_read || session!=_session || !_art)return;
            _cover=image;_fallbackLogo=fallback;Publish();
        }
        catch(Exception ex)
        {
            if(revision!=_read)return;
            Diagnostics.Log.Write("Read track metadata",ex);
            // A transient read error is not a track change. Unbind clears the old session.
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
        string name=_source?.SelectedLabel??"";
        bool pinned=_source?.Pinned==true;
        string mode=pinned?"":(en?" · Automatic":" · Автоматически");
        SourceKey.ToolTip=(en?"Media source":"Источник медиа")+mode+(name.Length==0?"":" · "+name)+
            (en?"\nScroll through the list. Automatic is at the top. Click to open the menu.":
                "\nКолесо перемещает выбор по списку. Вверху — «Автоматически». Щелчок открывает меню.");
        SourceKey.SetResourceReference(ForegroundProperty,pinned?"AccentBrush":"TextSecondaryBrush");
    }
    private void ChangeRepeat(object sender,RoutedEventArgs e)=>_source?.ToggleRepeat(AllowFallback);
    private readonly MediaWheel _sourceWheel=new();
    private void SourceWheel(object sender,System.Windows.Input.MouseWheelEventArgs e)
    {
        if(e.Handled || e.Delta==0 || IsAppPlayer || !_connected || _source==null)return;
        e.Handled=true;
        _source.ScrollSources(_sourceWheel.Take(e.Delta,Environment.TickCount64));
    }
    private void ChooseSource(object sender,RoutedEventArgs e)
    {
        if(_source==null)return;
        _sourceWheel.Reset();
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
