using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Input;
using Windows.Media.Control;

namespace AudioSwitch;

internal sealed partial class MediaSession
{
    public int Revision { get; private set; }
    internal string Owner
    {
        get { try { return _session?.SourceAppUserModelId ?? ""; } catch (Exception) { return ""; } }
    }

    internal bool Current(string id)
    {
        try { return id.Length!=0 && Owner==id && _session!=null && Hub._available.ContainsKey(_session); }
        catch (Exception) { return false; }
    }

    internal SeekRange? Timeline()=>ReadTimeline(_session);
    private static SeekRange? ReadTimeline(GlobalSystemMediaTransportControlsSession? session)
    {
        try
        {
            var playback=session?.GetPlaybackInfo();
            if (playback?.Controls?.IsPlaybackPositionEnabled!=true) return null;
            var t=session?.GetTimelineProperties();
            if (t==null || t.LastUpdatedTime==default) return null;
            var range=new SeekRange(t.StartTime.Ticks,t.EndTime.Ticks,t.MinSeekTime.Ticks,t.MaxSeekTime.Ticks,t.Position.Ticks);
            if (!range.Valid) return null;
            if (playback.PlaybackStatus!=GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing) return range;
            double rate=playback.PlaybackRate ?? 1;
            var age=DateTimeOffset.UtcNow-t.LastUpdatedTime;
            if (!double.IsFinite(rate) || age.TotalSeconds < -5 || age.TotalDays>30) return null;
            double now=range.Position+Math.Max(0,age.Ticks)*rate;
            return range with { Position=(long)Math.Clamp(now,range.Start,range.End) };
        }
        catch (Exception) { return null; }
    }

    internal async void Seek(int revision,double fraction)
    {
        var owner=Owner;
        if (_session==null || revision!=Revision || !Current(owner) || Timeline() is not { } range) return;
        try { await _session.TryChangePlaybackPositionAsync(range.Target(fraction)); }
        catch(Exception ex){Diagnostics.Log.Write("Player seek",ex);}
    }
}

public partial class MediaStrip
{
    private bool _suspended,_syncOverlay;
    private AppSettings? _options;
    private int _seekRevision=-1;
    private SeekRange? _timeline;

    internal void Suspend(bool value)
    {
        if (_suspended==value) return;
        _suspended=value;
        Connect();
    }

    private double _scrollDistance;

    private void CaptionSized(object sender,SizeChangedEventArgs e)
    {
        if (e.WidthChanged) Marquee();
    }

    private void Marquee(bool restart=false)
    {
        bool enabled=_connected && _hasMedia && IsVisible && !_suspended && _options?.ScrollMediaTitle==true;
        double distance=TitleMotion.Distance(enabled,TitleLine.ActualWidth,TitleClip.ActualWidth);
        // Move a small, antialiased surface at fractional coordinates instead of
        // asking the text rasterizer to round glyph positions on every frame.
        bool cache=distance is >0 and <=960 && _options?.ReduceLoad==false &&
            (RenderCapability.Tier>>16)>=2;
        if(cache && TitleTrack.CacheMode==null)
            TitleTrack.CacheMode=new BitmapCache(2) { EnableClearType=false, SnapsToDevicePixels=false };
        else if(!cache && TitleTrack.CacheMode!=null) TitleTrack.CacheMode=null;
        // Reapplying settings or measuring the same track must not reset its phase.
        if (distance==_scrollDistance && (!restart || distance==0)) return;
        _scrollDistance=distance;
        TitleOffset.BeginAnimation(TranslateTransform.XProperty,null);
        if (distance==0)
        {
            TitleRepeat.Visibility=Visibility.Collapsed;
            TitleTrack.ClearValue(TextOptions.TextHintingModeProperty);
            TitleTrack.ClearValue(TextOptions.TextRenderingModeProperty);
            return;
        }
        TitleRepeat.Visibility=Visibility.Visible;
        TextOptions.SetTextHintingMode(TitleTrack,TextHintingMode.Animated);
        TextOptions.SetTextRenderingMode(TitleTrack,TextRenderingMode.Grayscale);
        TitleOffset.BeginAnimation(TranslateTransform.XProperty,CreateTitleAnimation(distance));
    }

    internal static DoubleAnimationUsingKeyFrames CreateTitleAnimation(double distance)
    {
        // Let WPF schedule frames. Keep velocity independent of the refresh rate.
        var hold=TimeSpan.FromSeconds(TitleMotion.PauseSeconds);
        var end=hold+TimeSpan.FromSeconds(TitleMotion.TravelSeconds(distance));
        var move=new DoubleAnimationUsingKeyFrames { RepeatBehavior=RepeatBehavior.Forever, Duration=new Duration(end) };
        move.KeyFrames.Add(new LinearDoubleKeyFrame(0,KeyTime.FromTimeSpan(hold)));
        move.KeyFrames.Add(new LinearDoubleKeyFrame(-distance,KeyTime.FromTimeSpan(end)));
        move.Freeze();
        return move;
    }

    internal void ResetSource()
    {
        _seekRevision=-1;
        _timeline=null;
        ShowTimeline(false,false);
    }

    internal void ShowTimeline(bool available,bool show)
    {
        if (!available || !show) PreviewBadge.Visibility=Visibility.Collapsed;
        SeekContents.Visibility=available && show ? Visibility.Visible : Visibility.Hidden;
        SeekSpace.Visibility=available ? Visibility.Visible : Visibility.Collapsed;
        AlignTransport();
    }

    // Leave room only for a usable timeline. Hover changes visibility without moving the row.
    internal void RefreshOverlay()
    {
        if (!_connected || !_hasMedia || _source==null || _options?.MediaSeek!=true || _suspended)
        {
            ResetSource();
            return;
        }
        if (_seekRevision>=0 || SeekBar.IsMouseCaptured) return;
        bool show=IsMouseOver || !_options.HideSeekUntilHover;
        if (!show && _timeline!=null)
        {
            ShowTimeline(true,false);
            return;
        }
        _timeline=_source.Timeline();
        if (_timeline is { } range && show)
        {
            _syncOverlay=true;
            try
            {
                SeekBar.Value=range.Fraction*1000;
                UpdateTime();
            }
            finally { _syncOverlay=false; }
        }
        ShowTimeline(_timeline!=null,show);
    }

    private void PreviewPosition(object sender,MouseEventArgs e)
    {
        if (_timeline is not { } range || SeekBar.FractionAt(e) is not double fraction) return;
        // Preview uses the same playable limits and thumb geometry as the actual click.
        // Never write the slider or send a transport command on pointer movement.
        PreviewTime.Text=range.Preview(fraction);
        PreviewBadge.Visibility=Visibility.Visible;
        PreviewBadge.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        double width=PreviewBadge.DesiredSize.Width;
        Canvas.SetLeft(PreviewBadge,Math.Clamp(e.GetPosition(SeekContents).X-width/2,
            0,Math.Max(0,SeekContents.ActualWidth-width)));
    }

    private void EndPreview(object sender,MouseEventArgs e) => PreviewBadge.Visibility=Visibility.Collapsed;

    private void UpdateTime()
    {
        if (_timeline is { } r)
        {
            long position=_syncOverlay ? r.Position : r.Target(SeekBar.Value/1000);
            PositionText.Text=SeekRange.Format(position-r.Start);
            DurationText.Text=SeekRange.Format(r.End-r.Start);
        }
    }
    private void PositionChanged(object sender,RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_syncOverlay) UpdateTime();
    }
    private void PositionFinished(object? sender,EventArgs e)
    {
        int revision=_seekRevision;
        _seekRevision=-1;
        if (_connected && _options?.MediaSeek==true && revision>=0 && SeekBar.IsVisible &&
            _timeline!=null && Mouse.LeftButton==MouseButtonState.Released)
            _source?.Seek(revision,SeekBar.Value/1000);
        if (!IsMouseOver) RefreshOverlay();
    }
}
