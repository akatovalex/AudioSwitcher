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
    private bool _connected;
    private bool _art, _hasMedia, _compact;
    private FrameworkElement? _action;
    private Border? _card;
    private Thickness _actionMargin;

    internal void AlignAction(FrameworkElement action,Border card)
    {
        _card=card;
        _action=action;
        _actionMargin=action.Margin;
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
        double height=ViewPolicy.Height(_compact,_hasMedia,_atEdge,art,above,seek,s);
        // Reserve space without creating a fake session or detaching the media observer.
        Surface.Visibility=show ? Visibility.Visible : Visibility.Hidden;
        Commands.IsEnabled=!idle;
        if (Height!=height)
        {
            Height=height;
            if (_card!=null) ContentHeight.InvalidatePath(this,_card);
        }
        double size=_compact?s.CoverSize:40;
        Artwork.Width=Artwork.Height=size;
        Artwork.Margin=new Thickness(0,0,0,!_compact && seek ? SeekSpace.Height : 0);
        double inset=art ? size+(_compact ? 8 : 7) : 0;
        MediaRows.Margin=new Thickness(_compact?inset:0,0,0,0);
        if (_action==null) return;
        var margin=_actionMargin;
        bool hasAction=_actionAvailable && (!s.MediaCommands || show);
        _action.Visibility=hasAction?Visibility.Visible:Visibility.Collapsed;
        double reserved=hasAction?_action.Width+margin.Left+margin.Right:0;
        Surface.Margin=new Thickness(_compact?0:inset,0,reserved,0);
        if (Visibility==Visibility.Visible)
            margin.Top=Math.Max(0,(height-(seek?SeekSpace.Height:0)-_action.Height)/2);
        if (_action.Margin!=margin) _action.Margin=margin;
    }

    public MediaStrip()
    {
        InitializeComponent();
        TitleRepeat.Margin=new Thickness(TitleMotion.Gap,0,0,0);
        MouseEnter+=(_,_)=>RefreshOverlay();
        MouseLeave+=(_,_)=>RefreshOverlay();
        SeekBar.GotMouseCapture+=(_,_)=>_seekRevision=_source?.Revision ?? -1;
        IsVisibleChanged += (_, _) => Connect();
        Loaded += (_, _) => Connect();
        Unloaded += (_, _) => Disconnect();
    }

    internal void Configure(MediaSession source, AppSettings settings)
    {
        _source = source;
        _art = settings.MediaArtwork;
        _options=settings;
        UpdateArtwork(_art ? (Artwork.Background as ImageBrush)?.ImageSource : null);
        if (!settings.MediaSeek || !settings.MediaCommands) ResetSource();
        Visibility = settings.MediaCommands ? Visibility.Visible : Visibility.Collapsed;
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
        _source?.Detach(this);
        ResetSource();
        Marquee();
        Display("", "", null, null, false);
    }

    internal void Compact(bool enabled)
    {
        _compact=enabled;
        foreach (Button key in Commands.Children)
        {
            key.Width=(key==Toggle ? 36 : 32) - (enabled ? 6 : 0);
            key.Height=enabled ? 26 : 30;
        }
        ShowCaption();
        RefreshOverlay();
        Marquee();
    }

    private void ShowCaption()
    {
        bool title=TitleText.Text.Length!=0, artist=ArtistText.Text.Length!=0;
        bool above=_hasMedia && (title || artist) && _options?.TitleAbove(_compact)==true;
        bool inline=_compact || above;
        TitleLine.Orientation=inline ? Orientation.Horizontal : Orientation.Vertical;
        TitleText.Visibility=title ? Visibility.Visible : Visibility.Collapsed;
        ArtistText.Visibility=artist ? Visibility.Visible : Visibility.Collapsed;
        ArtistSeparator.Visibility=inline && title && artist ? Visibility.Visible : Visibility.Collapsed;
        TitleClip.ToolTip=title && artist ? TitleText.Text+" · "+ArtistText.Text :
            title ? TitleText.Text : artist ? ArtistText.Text : null;

        bool centered=_compact && !_hasMedia;
        Surface.Height=above ? (_compact ? 48 : 52) : (_compact ? 34 : 42);
        ControlsRow.Height=new GridLength(above ? (_compact ? 29 : 33) : 0);
        Grid.SetRow(Commands,above ? 1 : 0);
        Grid.SetColumn(Commands,centered ? 0 : above ? 1 : 2);
        Grid.SetColumnSpan(Commands,centered ? 3 : 1);
        Commands.HorizontalAlignment=centered || above ? HorizontalAlignment.Center : HorizontalAlignment.Right;
        AlignTransport();
    }

    private void UpdateArtwork(ImageSource? image)
    {
        bool show=_hasMedia && _art;
        if (!show || image==null)
        {
            if (Artwork.Background==null || Artwork.Background is ImageBrush)
                Artwork.SetResourceReference(Border.BackgroundProperty,"PillTrackBgBrush");
        }
        else if ((Artwork.Background as ImageBrush)?.ImageSource!=image)
            Artwork.Background=new ImageBrush(image) { Stretch=Stretch.UniformToFill };
        Artwork.Visibility=show ? Visibility.Visible : Visibility.Collapsed;
    }

    internal void Display(string title,string artist,bool? playing,ImageSource? image,bool hasMedia)
    {
        _hasMedia=hasMedia;
        if (!hasMedia) title=artist="";
        bool changed=TitleText.Text!=title || ArtistText.Text!=artist;
        TitleText.Text=title;
        ArtistText.Text=artist;
        ShowCaption();
        UpdateArtwork(image);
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

// One session subscription for both windows, only while transport controls are visible.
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
    private BitmapSource? _cover;

    internal void Attach(MediaStrip view, bool art)
    {
        if (_disposed || !_views.Add(view)) return;
        SetArtwork(art);
        Publish();
        if (_views.Count == 1) Start(++_generation);
    }

    internal void Detach(MediaStrip view)
    {
        if (_views.Remove(view) && _views.Count == 0) Stop();
    }

    internal void SetArtwork(bool value)
    {
        if (_art == value) return;
        _art = value;
        _cover = null;
        Publish();
        RefreshMetadata();
    }

    private void Publish()
    {
        bool hasMedia=_session!=null && HasMedia(_status,_title,_artist,_cover!=null);
        bool? playing=_status switch
        {
            Status.Playing => true,
            Status.Paused or Status.Stopped => false,
            _ => null
        };
        foreach (var v in _views) v.Display(_title,_artist,playing,_cover,hasMedia);
    }

    private async void Start(int generation)
    {
        try
        {
            var manager = await Manager.RequestAsync();
            if (generation != _generation || manager == null) return;
            _manager = manager;
            manager.CurrentSessionChanged += SessionChanged;
            SelectCurrent();
        }
        catch (Exception) { /* Windows may deny access. System media keys remain usable. */ }
    }

    private void Post(Action action)
    {
        if (!_dispatcher.HasShutdownStarted) _dispatcher.BeginInvoke(DispatcherPriority.Background, action);
    }

    private void SessionChanged(Manager sender, CurrentSessionChangedEventArgs args) =>
        Post(() => { if (sender == _manager) SelectCurrent(); });
    private void PlaybackChanged(Session sender, PlaybackInfoChangedEventArgs args) =>
        Post(() => { if (sender == _session) RefreshPlayback(); });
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
            try { _session.PlaybackInfoChanged -= PlaybackChanged; } catch (Exception) { }
            try { _session.MediaPropertiesChanged -= PropertiesChanged; } catch (Exception) { }
        }
        _session = null;
        foreach(var view in _views) view.ResetSource();
        _title = _artist = "";
        _cover = null;
        _status = null;
    }

    private void SelectCurrent()
    {
        Unbind();
        try
        {
            _session = _manager?.GetCurrentSession();
            if (_session != null)
            {
                _session.PlaybackInfoChanged += PlaybackChanged;
                _session.MediaPropertiesChanged += PropertiesChanged;
            }
        }
        catch (Exception) { Unbind(); }
        RefreshPlayback();
        RefreshMetadata();
    }

    // Paused media still has a track. A stopped session may retain old metadata.
    internal static bool HasMedia(Status? status,string title,string artist,bool cover) => status switch
    {
        Status.Closed or Status.Stopped => false,
        Status.Playing or Status.Paused => true,
        _ => title.Length!=0 || artist.Length!=0 || cover
    };

    private void RefreshPlayback()
    {
        try { _status=_session?.GetPlaybackInfo()?.PlaybackStatus; }
        catch (Exception) { _status=null; }
        Publish();
    }

    private async void RefreshMetadata()
    {
        var revision = ++_read;
        var session = _session;
        if (session == null) return;
        bool loaded = false;
        try
        {
            var m = await session.TryGetMediaPropertiesAsync();
            if (revision != _read) return;
            _title = Clean(m?.Title);
            _artist = Clean(m?.Artist);
            if (_artist.Length==0) _artist=Clean(m?.AlbumArtist);
            loaded = true;
            _cover = null;
            Publish();
            if (!_art || m?.Thumbnail == null) return;
            using var stream = await m.Thumbnail.OpenReadAsync();
            if (revision != _read || stream.Size is 0 or > 4194304) return;
            uint length = (uint)stream.Size;
            using var reader = new DataReader(stream.GetInputStreamAt(0));
            if (await reader.LoadAsync(length) != length || revision != _read) return;
            var bytes = new byte[length];
            reader.ReadBytes(bytes);
            var image = await Task.Run(() => Decode(bytes));
            if (revision == _read && _art) { _cover = image; Publish(); }
        }
        catch (Exception)
        {
            if (revision != _read) return;
            if (!loaded) _title = _artist = "";
            _cover = null;
            Publish();
        }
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
        if (_disposed || key is not (176 or 177 or 179)) return;
        var session = _session;
        try
        {
            if (session != null)
            {
                bool ok = key switch
                {
                    176 => await session.TrySkipNextAsync(),
                    177 => await session.TrySkipPreviousAsync(),
                    _ => await session.TryTogglePlayPauseAsync()
                };
                if (ok) { if (session == _session) RefreshPlayback(); return; }
            }
        }
        catch (Exception) { }
        if (_disposed || session != _session) return;
        keybd_event(key, 0, 0, UIntPtr.Zero);
        keybd_event(key, 0, 2, UIntPtr.Zero);
    }

    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);

    private void Stop()
    {
        ++_generation;
        Unbind();
        if (_manager != null)
            try { _manager.CurrentSessionChanged -= SessionChanged; } catch (Exception) { }
        _manager = null;
    }

    public void Dispose() { _disposed = true; _views.Clear(); Stop(); }
}
