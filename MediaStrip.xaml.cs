using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Media.Control;
using Windows.Storage.Streams;
using Manager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using Status = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace AudioSwitch;

// The star column determines the viewport. Neither the text nor its duplicate
// may ask the parent for more width, even during an unconstrained measure pass.
public sealed class CaptionViewport : Decorator
{
    protected override Size MeasureOverride(Size availableSize)
    {
        if (Child is not { } track) return default;
        track.Measure(new Size(double.PositiveInfinity,availableSize.Height));
        return new Size(0,track.DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Child is { } track)
            track.Arrange(new Rect(0,0,track.DesiredSize.Width,finalSize.Height));
        return finalSize;
    }
}

public partial class MediaStrip : UserControl
{
    private static readonly Geometry Play = Glyph("M1,0 L12,7 L1,14Z");
    private static readonly Geometry Pause = Glyph("M0,0H4V14H0Z M8,0H12V14H8Z");
    private static readonly Geometry Both = Glyph("M0,0L9,6L0,12Z M11,0H13V12H11Z M15,0H17V12H15Z");
    private static Geometry Glyph(string path) { var g = Geometry.Parse(path); g.Freeze(); return g; }
    private MediaSession? _source;
    internal PlayerPlace Place {get;private set;}
    internal bool IsAppPlayer=>Place is PlayerPlace.Apps or PlayerPlace.TrayApps;
    private PlayerLayout? Profile=>_options?.Layout(Place);
    private bool _large;
    internal void SetPlace(PlayerPlace place)
    {
        Place=place;
        SourceKey.Visibility=IsAppPlayer?Visibility.Collapsed:Visibility.Visible;
        if(_options!=null)
        {
            Visibility=_options.PlayerVisible(place)?Visibility.Visible:Visibility.Collapsed;
            ShowCaption();
        }
    }
    private bool _connected;
    private bool _art, _hasMedia, _compact;
    private FrameworkElement? _action;
    private Border? _card;
    private Grid? _header, _volumeRow;
    private Thickness _actionMargin;
    private double _transportButtonHeight;

    internal void AlignAction(FrameworkElement action,Border card,Grid header,Grid volumeRow)
    {
        _card=card;
        _header=header;
        _volumeRow=volumeRow;
        _action=action;
        _actionMargin=action.Margin;
        _transportButtonHeight=action.Height;
        AlignTransport();
    }

    private bool _atEdge, _actionAvailable=true;
    internal bool HasMedia=>_hasMedia;
    internal bool IsMini=>_compact;
    internal void SetEdge(bool edge)
    {
        if (_atEdge==edge) return;
        _atEdge=edge;
        if (_compact) AlignTransport();
    }

    internal void SetActionAvailable(bool available)
    {
        if (_actionAvailable==available) return;
        _actionAvailable=available;
        AlignTransport();
    }

    internal void AlignTransport()
    {
        var s=_options;
        if(s==null) return;
        bool idle=_compact && !_hasMedia;
        bool show=!idle || s.EmptyHeight==EmptyPlayer.Controls;
        bool art=_hasMedia && _art;
        bool seek=SeekSpace.Visibility==Visibility.Visible;
        bool above=Grid.GetRow(Commands)==1;
        double size=s.Cover(SurfaceKind);
        bool wide=s.WideSeek(SurfaceKind);
        double height=ViewPolicy.Height(_compact,_hasMedia,_atEdge,art,above,seek,s,SurfaceKind,Profile,_large);
        // Reserve space without creating a fake session or detaching the media observer.
        Surface.Visibility=show ? Visibility.Visible : Visibility.Hidden;
        Commands.IsEnabled=!idle;
        if (Height!=height)
        {
            Height=height;
            if (_card!=null) ContentHeight.InvalidatePath(this,_card);
        }
        Artwork.Width=Artwork.Height=size;
        Artwork.Margin=new Thickness(0,0,0,wide && seek?SeekSpace.Height:0);
        double inset=art?size+8:0;
        double pad=wide && art?Math.Max(0,(size-Surface.Height)/2):0;
        MediaRows.Margin=new Thickness(wide?0:inset,0,0,0);
        double space=ActualWidth>0?ActualWidth:(_compact?222:306);
        var slot=s.LoudnessSlot(_action!=null && _actionAvailable,_hasMedia,Place);
        double buttonWidth=_action!=null ? _action.Width+_actionMargin.Left+_actionMargin.Right : 0;
        double actionWidth=slot==LoudnessPosition.Below ? buttonWidth : 0;
        double max=space-inset-actionWidth-(above || idle?0:(_compact?31:52));
        Commands.MaxWidth=Math.Clamp(max,76,_large?226:_compact?154:182);
        Surface.Margin=new Thickness(wide?inset:0,pad,actionWidth,pad);
        if (_action==null || _header==null || _volumeRow==null || _card==null) return;

        // Keep the same button and click handler. The picker owns the last header column.
        bool top=slot==LoudnessPosition.Above;
        bool right=slot==LoudnessPosition.Right;
        bool below=slot==LoudnessPosition.Below;
        var headerMargin=new Thickness(0,0,top?buttonWidth:0,4);
        var rowMargin=new Thickness(0,0,right?buttonWidth:0,0);
        var visible=slot==LoudnessPosition.Hidden ? Visibility.Collapsed : Visibility.Visible;
        var stripMargin=new Thickness(0,height>0?3:0,0,0);
        var margin=_actionMargin;
        if (top) margin.Bottom=4;
        if (below)
        {
            margin.Top=3;
            if (s.PlayerVisible(Place) && show)
            {
                double caption=above?Surface.Height-ControlsRow.Height.Value:0;
                double content=height-(seek?SeekSpace.Height:0);
                margin.Top+=Math.Max(0,(content+caption-_transportButtonHeight)/2);
            }
        }
        int row=top?0:right?1:2;
        if (_action.Visibility==visible && Grid.GetRow(_action)==row && _action.Margin==margin &&
            _header.Margin==headerMargin && _volumeRow.Margin==rowMargin && Margin==stripMargin) return;
        _header.Margin=headerMargin;
        _volumeRow.Margin=rowMargin;
        Margin=stripMargin;
        Grid.SetRow(_action,row);
        Grid.SetColumnSpan(_action,top?1:2);
        _action.Height=below?_transportButtonHeight:top?20:22;
        _action.VerticalAlignment=below?VerticalAlignment.Top:VerticalAlignment.Center;
        _action.Margin=margin;
        _action.Visibility=visible;
        ContentHeight.InvalidatePath(_action,_card);
    }

    public MediaStrip()
    {
        InitializeComponent();
        TitleRepeat.Margin=new Thickness(TitleMotion.Gap,0,0,0);
        SourceKey.MouseLeave+=(_,_)=>_sourceWheel.Reset();
        MouseEnter+=(_,_)=>RefreshOverlay();
        MouseLeave+=(_,_)=>RefreshOverlay();
        SeekBar.GotMouseCapture+=(_,_)=>_seekRevision=_source?.Revision ?? -1;
        IsVisibleChanged += (_, _) => Connect();
        Loaded += (_, _) => Connect();
        SizeChanged+=(_,e)=>{if(e.WidthChanged)ShowCaption();};
        Unloaded += (_, _) => Disconnect();
    }

    internal void Configure(MediaSession source, AppSettings settings)
    {
        _source = source;
        _art = settings.MediaArtwork;
        _options=settings;
        SeekBar.SetResourceReference(ForegroundProperty,settings.SeekColor switch
        {
            TimelineColor.Auto=>"AutoSeekBrush",
            _=>TimelinePalette.Resolve(settings.SeekColor,DateTime.Today)
        });
        source.SyncRepeat(this);
        UpdateArtwork(_art ? (Artwork.Background as ImageBrush)?.ImageSource : null,FallbackLogo.Source);
        if (!settings.MediaSeek || !settings.PlayerVisible(Place)) ResetSource();
        Visibility = settings.PlayerVisible(Place) ? Visibility.Visible : Visibility.Collapsed;
        Connect();
        if (_connected) source.SetArtwork(_art);
        ShowCaption();
        RefreshOverlay();
        Marquee();
    }

    private void Connect()
    {
        if (_suspended || !IsVisible || !IsLoaded || _source == null) { Disconnect(); return; }
        if (_connected) return;
        _connected = true;
        _source.Attach(this, _art);
        Marquee();
    }

    private void Disconnect()
    {
        if (!_connected) return;
        _connected = false;
        _sourceWheel.Reset();
        _source?.Detach(this);
        ResetSource();
        Marquee();
        Display("", "", null, null, false);
    }

    internal void Compact(bool enabled)
    {
        _compact=enabled;
        if(!IsAppPlayer && enabled)SetPlace(TraySurface?PlayerPlace.TrayMini:PlayerPlace.Mini);
        else if(!enabled && Place is PlayerPlace.Mini or PlayerPlace.TrayMini)SetPlace(TraySurface?PlayerPlace.TrayMixer:PlayerPlace.Mixer);
        ShowCaption();
        RefreshOverlay();
        Marquee();
    }

    private void ShowCaption()
    {
        bool title=TitleText.Text.Length!=0, artist=ArtistText.Text.Length!=0;
        bool above=_hasMedia && (title || artist) && Profile?.Above==true;
        bool inline=Profile?.OneLine==true;
        bool large=_options?.LargeTransport==true && ActualWidth>=(above?270:339);
        _large=large;
        foreach(Button key in TransportKeys.Children)
        {
            key.Width=(key==Toggle?36:32)+(large?8:_compact?-6:0);
            key.Height=large?36:_compact?26:30;
        }
        TitleLine.Orientation=inline ? Orientation.Horizontal : Orientation.Vertical;
        TitleText.Visibility=title ? Visibility.Visible : Visibility.Collapsed;
        ArtistText.Visibility=artist ? Visibility.Visible : Visibility.Collapsed;
        ArtistSeparator.Visibility=inline && title && artist ? Visibility.Visible : Visibility.Collapsed;
        TitleClip.ToolTip=title && artist ? TitleText.Text+" · "+ArtistText.Text :
            title ? TitleText.Text : artist ? ArtistText.Text : null;

        bool centered=_compact && !_hasMedia;
        Surface.Height=PlayerMetrics.Row(_compact,above,inline || !_hasMedia,large);
        ControlsRow.Height=new GridLength(above ? PlayerMetrics.Controls(_compact,large) : 0);
        Grid.SetRow(Commands,above ? 1 : 0);
        Grid.SetColumn(Commands,centered ? 0 : above ? 1 : 2);
        Grid.SetColumnSpan(Commands,centered ? 3 : 1);
        Commands.HorizontalAlignment=centered || above ? HorizontalAlignment.Center : HorizontalAlignment.Right;
        AlignTransport();
    }

    private void UpdateArtwork(ImageSource? image,ImageSource? logo=null)
    {
        bool show=_hasMedia && _art;
        FallbackLogo.Source=show && image==null?logo:null;
        FallbackLogo.Visibility=FallbackLogo.Source==null?Visibility.Collapsed:Visibility.Visible;
        if (!show || image==null)
        {
            if (Artwork.Background==null || Artwork.Background is ImageBrush)
                Artwork.SetResourceReference(Border.BackgroundProperty,"PillTrackBgBrush");
        }
        else if ((Artwork.Background as ImageBrush)?.ImageSource!=image)
            Artwork.Background=new ImageBrush(image) { Stretch=Stretch.UniformToFill };
        Artwork.Visibility=show ? Visibility.Visible : Visibility.Collapsed;
    }

    internal void Display(string title,string artist,bool? playing,ImageSource? image,bool hasMedia,ImageSource? logo=null)
    {
        _hasMedia=hasMedia;
        if (!hasMedia) title=artist="";
        bool changed=TitleText.Text!=title || ArtistText.Text!=artist;
        TitleText.Text=title;
        ArtistText.Text=artist;
        ShowCaption();
        UpdateArtwork(image,logo);
        if (changed) Marquee(restart:true);
        RefreshOverlay();
        PlayGlyph.Data = playing == true ? Pause : playing == false ? Play : Both;
        Toggle.ToolTip = playing == true ? Loc.Instance.MediaPause :
            playing == false ? Loc.Instance.MediaPlay : Loc.Instance.MediaPlay + " / " + Loc.Instance.MediaPause;
    }

    private void TransportClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && byte.TryParse(tag, out var key) && key is 176 or 177 or 179)
            _source?.Send(key);
    }
}

// A shared registry supplies the global player and independent app views.
internal sealed partial class MediaSession : IDisposable
{
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly HashSet<MediaStrip> _views = new();
    private Manager? _manager;
    private Session? _session;
    private int _generation, _read;
    private bool _art, _disposed;
    private Status? _status;
    private string _title = "", _artist = "";
    private BitmapSource? _cover,_fallbackLogo;

    internal void Attach(MediaStrip view, bool art)
    {
        if (_disposed || !_views.Add(view)) return;
        SetArtwork(art);
        Publish();
        if(_views.Count!=1)return;
        if(_fixed!=null)ConnectFixed(_fixed);
        else if(_manager==null)EnsureManager();
        else
        {
            Reconcile();
            RefreshMetadata();
        }
    }

    internal void Detach(MediaStrip view)
    {
        if (_views.Remove(view) && _views.Count == 0) ReleaseIfIdle();
    }

    internal void SetArtwork(bool value)
    {
        if (_art == value) return;
        _art = value;
        _cover = _fallbackLogo = null;
        Publish();
        RefreshMetadata();
    }

    private void Publish()
    {
        bool hasMedia=_session!=null && Hub.ObserveTrack(_session,_status,_title,_artist,_cover!=null);
        bool? playing=_status switch
        {
            Status.Playing => true,
            Status.Paused or Status.Stopped => false,
            _ => null
        };
        // Keep the controls below a caption while metadata for a newly pinned app
        // is in flight. The wheel target stays under the pointer during the change.
        string title=hasMedia && Pinned && _title.Length==0 && _artist.Length==0 ? SelectedLabel : _title;
        foreach (var v in _views.ToArray())
        {
            v.Display(title,_artist,playing,_cover,hasMedia,_fallbackLogo);
            SyncRepeat(v);
        }
    }

    private async void Start(int generation)
    {
        _lastProbe=Environment.TickCount64;
        try
        {
            var manager = await Manager.RequestAsync();
            if (generation != _generation || manager == null) return;
            _manager = manager;
            manager.CurrentSessionChanged += SessionChanged;
            manager.SessionsChanged+=ListChanged;
            Reconcile();
        }
        catch(Exception ex){Diagnostics.Log.Write("Connect media manager",ex);}
        finally{if(generation==_generation)_connecting=false;}
    }

    private void Post(Action action)
    {
        if(_disposed || _dispatcher.HasShutdownStarted)return;
        _dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>{
            if(_disposed)return;
            try{action();}catch(Exception ex){Diagnostics.Log.Write("Media notification",ex);}
        }));
    }
    private void SessionChanged(Manager sender, CurrentSessionChangedEventArgs args) =>
        Post(() => { if (sender == _manager) Reconcile(); });
    private void PropertiesChanged(Session sender, MediaPropertiesChangedEventArgs args) =>
        Post(() => {
            if (sender != _session) return;
            Revision++;
            foreach (var view in _views) view.ResetSource();
            RefreshMetadata();
        });

    private void Unbind()
    {
        ++_read;
        Revision++;
        if (_session != null)
        {
            try { _session.MediaPropertiesChanged -= PropertiesChanged; } catch (Exception) { }
        }
        _session = null;
        foreach(var view in _views) view.ResetSource();
        _title = _artist = "";
        _cover = _fallbackLogo = null;
        _status = null;
    }

    private void RefreshPlayback()
    {
        try { _status=_session?.GetPlaybackInfo()?.PlaybackStatus; }
        catch (Exception) { _status=null; }
        Publish();
    }

    private static string Clean(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        return value[..Math.Min(300, value.Length)].Replace('\r',' ').Replace('\n',' ').Trim();
    }

    private static BitmapSource? Decode(byte[] data)
    {
        using var input = new MemoryStream(data, false);
        var decoder = BitmapDecoder.Create(input, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
        var frame = decoder.Frames[0];
        if (frame.PixelWidth > 8192 || frame.PixelHeight > 8192 || (long)frame.PixelWidth * frame.PixelHeight > 24000000) return null;
        using var second = new MemoryStream(data, false);
        var result = new BitmapImage();
        result.BeginInit();
        result.CacheOption = BitmapCacheOption.OnLoad;
        if (frame.PixelWidth >= frame.PixelHeight) result.DecodePixelWidth = 96;
        else result.DecodePixelHeight = 96;
        result.StreamSource = second;
        result.EndInit();
        result.Freeze();
        return result;
    }

    internal async void Send(byte key)
    {
        if (_disposed || _sending || key is not (176 or 177 or 179))return;
        var s=_session;
        if(s==null){Reconcile();return;}
        _sending=true;
        Diagnostics.Log.Step(key==176?"Next":key==177?"Previous":"Play or pause");
        try
        {
            bool ok=key switch
            {
                176=>await s.TrySkipNextAsync(),
                177=>await s.TrySkipPreviousAsync(),
                _=>await s.TryTogglePlayPauseAsync()
            };
            if(_disposed || s!=_session)return;
            if(!ok)Diagnostics.Log.Write("Player declined transport command",null);
            RefreshPlayback();
            if(ok && key!=179)RefreshMetadata(probe:true);
        }
        catch(Exception ex){Diagnostics.Log.Write("Transport command",ex);}
        finally{_sending=false;}
    }

    private void Stop()
    {
        ++_generation;
        _connecting=false;
        ReleaseSources();
        Unbind();
        _icon=null;
        if (_manager != null)
            try { _manager.CurrentSessionChanged -= SessionChanged; } catch (Exception) { }
        _manager = null;
    }

    public void Dispose()
    {
        if(_disposed)return;
        _disposed=true;
        foreach(var target in _loops.Keys.ToArray())EndLoop(target);
        foreach(var channel in _channels.Values)channel.Dispose();
        _rows.Clear();_channels.Clear();_views.Clear();
        Stop();
    }
}
