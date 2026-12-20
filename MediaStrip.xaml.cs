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

public partial class MediaStrip : UserControl
{
    private static readonly Geometry Play = Glyph("M1,0 L12,7 L1,14Z");
    private static readonly Geometry Pause = Glyph("M0,0H4V14H0Z M8,0H12V14H8Z");
    private static readonly Geometry Both = Glyph("M0,0L9,6L0,12Z M11,0H13V12H11Z M15,0H17V12H15Z");
    private static Geometry Glyph(string path) { var g = Geometry.Parse(path); g.Freeze(); return g; }
    private MediaSession? _source;
    private bool _connected;
    private bool _art;

    public MediaStrip()
    {
        InitializeComponent();
        MouseEnter+=(_,_)=>RefreshOverlay();
        MouseLeave+=(_,_)=>RefreshOverlay();
        MediaVolume.GotMouseCapture+=(_,_)=>BeginVolume();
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
        SeekSpace.Visibility=settings.MediaSeek ? Visibility.Visible : Visibility.Collapsed;
        Visibility = settings.MediaCommands ? Visibility.Visible : Visibility.Collapsed;
        Connect();
        if (_connected) source.SetArtwork(_art);
        RefreshOverlay();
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
        HideBars();
        Marquee();
        Display("", "", null, null);
    }

    private bool _compact;

    internal void Compact(bool enabled)
    {
        _compact = enabled;
        RefreshOverlay();
        Surface.Height = enabled ? 52 : 42;
        ExtraRow.Height = new GridLength(enabled ? 32 : 0);
        Grid.SetColumnSpan(Caption, enabled ? 2 : 1);
        Grid.SetRow(Commands, enabled ? 1 : 0);
        Grid.SetColumn(Commands, enabled ? 1 : 2);
        Grid.SetColumnSpan(Commands, enabled ? 2 : 1);
        ShowCaption();
    }

    private void ShowCaption()
    {
        ArtistText.Visibility = _compact || ArtistText.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        string label = string.Join(" · ", new[] { TitleText.Text, ArtistText.Text }.Where(t => t.Length != 0));
        TitleText.ToolTip = label.Length > 0 ? label : null;
    }

    internal void Display(string title, string artist, bool? playing, ImageSource? image)
    {
        bool changed=TitleText.Text!=title;
        TitleText.Text = title;
        ArtistText.Text = artist;
        ShowCaption();
        ArtistText.ToolTip = artist.Length > 0 ? artist : null;
        if (!_art) image = null;
        if ((Artwork.Background as ImageBrush)?.ImageSource != image)
            Artwork.Background = image == null ? null : new ImageBrush(image) { Stretch = Stretch.UniformToFill };
        Artwork.Visibility = image == null ? Visibility.Collapsed : Visibility.Visible;
        if (changed) Marquee();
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
    private bool? _playing;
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
        foreach (var v in _views) v.Display(_title, _artist, _playing, _cover);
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
        _playing = null;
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

    private void RefreshPlayback()
    {
        try
        {
            _playing = _session?.GetPlaybackInfo()?.PlaybackStatus switch
            {
                Status.Playing => true,
                Status.Paused or Status.Stopped => false,
                _ => null
            };
        }
        catch (Exception) { _playing = null; }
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
