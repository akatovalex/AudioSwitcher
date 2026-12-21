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
        try { return id.Length!=0 && Owner==id && _manager?.GetCurrentSession()?.SourceAppUserModelId==id; }
        catch (Exception) { return false; }
    }

    internal SeekRange? Timeline()
    {
        try
        {
            var playback=_session?.GetPlaybackInfo();
            if (playback?.Controls?.IsPlaybackPositionEnabled!=true) return null;
            var t=_session?.GetTimelineProperties();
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
        catch (Exception) { /* A track can disappear between query and command. */ }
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

    private void CaptionSized(object sender,SizeChangedEventArgs e) => Marquee();
    private void Marquee()
    {
        TitleOffset.BeginAnimation(TranslateTransform.XProperty,null);
        double overflow=TitleLine.ActualWidth-TitleClip.ActualWidth;
        if (!_connected || !IsVisible || _suspended || TitleClip.ActualWidth<1 || overflow<1) return;
        var journey=TimeSpan.FromSeconds(Math.Max(1.2,overflow/30));
        var hold=TimeSpan.FromSeconds(1.6);
        var move=new DoubleAnimationUsingKeyFrames { RepeatBehavior=RepeatBehavior.Forever, AutoReverse=true };
        move.KeyFrames.Add(new LinearDoubleKeyFrame(0,KeyTime.FromTimeSpan(hold)));
        move.KeyFrames.Add(new LinearDoubleKeyFrame(-overflow,KeyTime.FromTimeSpan(hold+journey)));
        move.KeyFrames.Add(new LinearDoubleKeyFrame(-overflow,KeyTime.FromTimeSpan(hold+journey+hold)));
        TitleOffset.BeginAnimation(TranslateTransform.XProperty,move);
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
