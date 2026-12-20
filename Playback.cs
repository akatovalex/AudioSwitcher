using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Input;
using Windows.Media.Control;

namespace AudioSwitch;

internal sealed partial class MediaSession
{
    public int Revision { get; private set; }
    public AudioManager? Audio { get; set; }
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
    private int _seekRevision=-1, _volumeRevision=-1;
    private SeekRange? _timeline;
    private AppVolume? _app;
    private long _lastVolumeRead;
    private string _lastOwner="";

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
        double overflow=TitleText.ActualWidth-TitleClip.ActualWidth;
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
        _lastOwner="";
        _lastVolumeRead=0;
        HideBars();
    }

    private void HideBars()
    {
        _volumeRevision=_seekRevision=-1;
        _lastVolumeRead=0;
        _timeline=null;
        _app=null;
        MediaVolume.Visibility=Visibility.Collapsed;
        SeekBar.Visibility=Visibility.Hidden;
    }

    // Driven by hover and the existing mixer refresh. The collapsed player,
    // closed flyout and background window perform no timeline polling.
    internal void RefreshOverlay()
    {
        if (!_connected || _source==null || _options==null || _suspended ||
            !(IsMouseOver || SeekBar.IsMouseCaptured || MediaVolume.IsMouseCaptured))
        {
            HideBars();
            return;
        }
        _syncOverlay=true;
        try
        {
            if (_options.MediaSeek && !SeekBar.IsMouseCaptured)
            {
                _timeline=_source.Timeline();
                if (_timeline is { } range)
                {
                    SeekBar.Value=range.Fraction*1000;
                    UpdateTime();
                }
                SeekBar.Visibility=_timeline!=null ? Visibility.Visible : Visibility.Hidden;
            }
            else if (!_options.MediaSeek)
            {
                _seekRevision=-1;
                SeekBar.Visibility=Visibility.Hidden;
            }
            if (!_options.MiniVolume || !_compact)
            {
                _app=null;
                MediaVolume.Visibility=Visibility.Collapsed;
                return;
            }
            if (MediaVolume.IsMouseCaptured) return;
            var owner=_source.Owner;
            long now=Environment.TickCount64;
            if (owner!=_lastOwner || _lastVolumeRead==0 || now-_lastVolumeRead>=500)
            {
                _lastVolumeRead=now;
                _lastOwner=owner;
                _app=_source.Audio?.FindMediaVolume(owner);
                _volumeRevision=_source.Revision;
            }
            if (_app!=null)
            {
                MediaVolume.Value=_app.Percent;
                VolumeHint();
            }
            MediaVolume.Visibility=_app==null ? Visibility.Collapsed : Visibility.Visible;
        }
        finally { _syncOverlay=false; }
    }

    private bool _validDrag;
    private void BeginVolume()
    {
        _validDrag=false;
        if (_source==null || _app==null || !_source.Current(_app.Source)) return;
        var latest=_source.Audio?.FindMediaVolume(_app.Source);
        _validDrag=latest?.Pid==_app.Pid;
        if (!_validDrag) ResetSource();
    }

    private void VolumeHint()
    {
        if (_app!=null) MediaVolume.ToolTip=$"{_app.Name} · {MediaVolume.Value:0}%\n{Loc.Instance.AppVolumeHint}";
    }

    private void VolumeChanged(object sender,RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncOverlay || _source==null || _app==null || _volumeRevision!=_source.Revision ||
            !MediaVolume.IsVisible || !_compact || _options?.MiniVolume!=true) return;
        if (MediaVolume.IsMouseCaptured ? !_validDrag : !_source.Current(_app.Source)) return;
        var percent=(int)Math.Round(e.NewValue);
        if (percent==_app.Percent) return;
        _app=_app with { Percent=percent };
        VolumeHint();
        _source.Audio?.QueueMediaVolume(_app,percent);
    }

    private void VolumeFinished(object? sender,EventArgs e)
    {
        _validDrag=false;
        if (!IsMouseOver) HideBars();
    }

    private static string Format(long ticks)
    {
        var t=TimeSpan.FromTicks(Math.Max(0,ticks));
        return t.TotalHours>=1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }
    private void UpdateTime()
    {
        if (_timeline is { } r)
            SeekBar.ToolTip=Format(r.Target(SeekBar.Value/1000)-r.Start)+" / "+Format(r.End-r.Start);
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
        if (!IsMouseOver) HideBars();
    }
}
