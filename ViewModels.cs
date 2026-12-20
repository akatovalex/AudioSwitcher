using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;

namespace AudioSwitch;

public static class IconAssets
{
    public static readonly Geometry SpeakerBodyGeometry = CreateFrozenGeometry(
        "M 3,9 L 7,9 L 12,4.5 L 12,19.5 L 7,15 L 3,15 Z");

    public static readonly Geometry SpeakerOnGeometry = CreateFrozenGeometry(
        "M 3,9 L 7,9 L 12,4.5 L 12,19.5 L 7,15 L 3,15 Z M 15.5,8.5 A 5,5 0 0 1 15.5,15.5 M 18.5,5.5 A 9,9 0 0 1 18.5,18.5");

    public static readonly Geometry SpeakerOffGeometry = CreateFrozenGeometry(
        "M 3,9 L 7,9 L 12,4.5 L 12,19.5 L 7,15 L 3,15 Z M 16,9 L 21,15 M 21,9 L 16,15");

    public static readonly Geometry MicBodyGeometry = CreateFrozenGeometry(
        "M 8.8,6.2 A 3.2,3.2 0 0 1 15.2,6.2 L 15.2,11.5 A 3.2,3.2 0 0 1 8.8,11.5 Z");

    public static readonly Geometry MicOnGeometry = CreateFrozenGeometry(
        "M 12,3 A 3.2,3.2 0 0 0 8.8,6.2 L 8.8,11.5 A 3.2,3.2 0 0 0 15.2,11.5 L 15.2,6.2 A 3.2,3.2 0 0 0 12,3 Z M 6,11.5 A 6,6 0 0 0 18,11.5 M 12,17.5 L 12,21 M 9,21 L 15,21");

    public static readonly Geometry MicOffGeometry = CreateFrozenGeometry(
        "M 12,3 A 3.2,3.2 0 0 0 8.8,6.2 L 8.8,11.5 A 3.2,3.2 0 0 0 15.2,11.5 L 15.2,6.2 A 3.2,3.2 0 0 0 12,3 Z M 6,11.5 A 6,6 0 0 0 18,11.5 M 12,17.5 L 12,21 M 4,4 L 20,20");

    private static readonly SolidColorBrush AppIconCircleBg = CreateFrozenBrush("#111114");
    private static readonly SolidColorBrush MuteCrossBrush = CreateFrozenBrush("#EF4444");

    private static Geometry CreateFrozenGeometry(string pathData)
    {
        var g = Geometry.Parse(pathData);
        g.Freeze();
        return g;
    }

    private static SolidColorBrush CreateFrozenBrush(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    public static Rect CreateSpeakerFillClipRect(int volumePercent, bool isMuted)
    {
        if (isMuted || volumePercent <= 0)
            return Rect.Empty;

        double ratio = Math.Clamp(volumePercent, 0, 100) / 100.0;
        return new Rect(3.0, 4.0, 9.0 * ratio, 16.0);
    }

    public static Rect CreateMicFillClipRect(int volumePercent, bool isMuted)
    {
        if (isMuted || volumePercent <= 0)
            return Rect.Empty;

        double ratio = Math.Clamp(volumePercent, 0, 100) / 100.0;
        return new Rect(8.8, 2.5, 6.4 * ratio, 13.0);
    }

    public static Color GetAccentColor() =>
        ThemeManager.GetBrush("AccentBrush") is SolidColorBrush sb
            ? sb.Color
            : Color.FromRgb(0x10, 0xB9, 0x81);

    public static Color GetMicColor() =>
        ThemeManager.GetBrush("CommsAccentBrush") is SolidColorBrush sb
            ? sb.Color
            : Color.FromRgb(0x38, 0xBD, 0xF8);

    public static DrawingGroup CreateMegaphoneDrawing(
        int? volumePercent = null,
        bool isMuted = false,
        Color? fillColor = null,
        Color? outlineColor = null,
        bool showMicDot = false,
        Color? micDotColor = null)
    {
        var group = new DrawingGroup();

        // Иконка окна / панели задач (без уровня громкости)
        if (volumePercent is null)
        {
            group.Children.Add(new GeometryDrawing(
                AppIconCircleBg,
                null,
                new EllipseGeometry(new Point(128, 128), 120, 120)));

            var smallCone = new StreamGeometry();
            using (var ctx = smallCone.Open())
            {
                ctx.BeginFigure(new Point(64, 104), true, true);
                ctx.LineTo(new Point(182, 62), true, false);
                ctx.LineTo(new Point(182, 190), true, false);
                ctx.LineTo(new Point(64, 148), true, false);
            }
            smallCone.Freeze();

            var roundPen20 = new Pen(Brushes.White, 20)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            };
            var roundPen18 = new Pen(Brushes.White, 18)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            };

            group.Children.Add(new GeometryDrawing(null, roundPen20, new LineGeometry(new Point(60, 114), new Point(60, 138))));
            group.Children.Add(new GeometryDrawing(Brushes.White, null, smallCone));
            group.Children.Add(new GeometryDrawing(null, roundPen18, new LineGeometry(new Point(184, 66), new Point(184, 186))));
            group.Children.Add(new GeometryDrawing(null, roundPen18, new LineGeometry(new Point(84, 144), new Point(96, 188))));

            group.Freeze();
            return group;
        }

        // Иконка трея: крупный мегафон без чёрного фона + горизонтальная заливка + обводка + кружок микрофона справа снизу
        var largeCone = new StreamGeometry();
        using (var ctx = largeCone.Open())
        {
            ctx.BeginFigure(new Point(16, 74), true, true);
            ctx.LineTo(new Point(234, 12), true, false);
            ctx.LineTo(new Point(234, 182), true, false);
            ctx.LineTo(new Point(16, 134), true, false);
        }
        largeCone.Freeze();

        int clampedVol = Math.Clamp(volumePercent.Value, 0, 100);
        bool effectivelyMuted = isMuted || clampedVol <= 0;

        if (!effectivelyMuted)
        {
            double fillWidth = 218.0 * (clampedVol / 100.0);
            var fillBrush = new SolidColorBrush(fillColor ?? GetAccentColor());
            fillBrush.Freeze();

            var fillGroup = new DrawingGroup
            {
                ClipGeometry = new RectangleGeometry(new Rect(16, 10, fillWidth, 176))
            };
            fillGroup.Children.Add(new GeometryDrawing(fillBrush, null, largeCone));
            fillGroup.Freeze();
            group.Children.Add(fillGroup);
        }

        var strokeBrush = new SolidColorBrush(outlineColor ?? Colors.White);
        strokeBrush.Freeze();

        var outlinePen = new Pen(strokeBrush, 22)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round
        };
        var handlePen = new Pen(strokeBrush, 22)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };

        // Обводка рисуется поверх заливки и не закрашивается цветом уровня
        group.Children.Add(new GeometryDrawing(null, outlinePen, largeCone));
        group.Children.Add(new GeometryDrawing(null, handlePen, new LineGeometry(new Point(50, 142), new Point(72, 222))));

        // При 0% или Mute — красный крестик на мегафоне (не пересекается с кружком микрофона снизу справа)
        if (effectivelyMuted)
        {
            var crossPen = new Pen(MuteCrossBrush, 28)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            };

            group.Children.Add(new GeometryDrawing(null, crossPen, new LineGeometry(new Point(142, 74), new Point(224, 156))));
            group.Children.Add(new GeometryDrawing(null, crossPen, new LineGeometry(new Point(224, 74), new Point(142, 156))));
        }

        // Индикатор включённого микрофона — маленький кружок под мегафоном справа
        if (showMicDot)
        {
            var micBrush = new SolidColorBrush(micDotColor ?? GetMicColor());
            micBrush.Freeze();
            group.Children.Add(new GeometryDrawing(
                micBrush,
                null,
                new EllipseGeometry(new Point(212, 224), 24, 24)));
        }

        group.Freeze();
        return group;
    }

    public static ImageSource CreateMegaphoneImageSource()
    {
        var image = new DrawingImage(CreateMegaphoneDrawing());
        image.Freeze();
        return image;
    }
}

public sealed class AppSessionVm : INotifyPropertyChanged
{
    private readonly Action<AppSessionVm, int> _onUserVolumeChange;
    private bool _suppressCallback;

    private string _name = string.Empty;
    private int _volume;
    private bool _isMuted;
    private bool _isFavorite;
    private bool _isHidden;
    private ImageSource? _icon;
    private string? _routedDeviceId;
    private string? _routedDeviceName;
    private double _peakLevel;

    public uint ProcessId { get; }
    public string AppKey { get; }
    public bool IsSystemSounds { get; }
    public bool CanRoute => !IsSystemSounds;

    public string Name
    {
        get => _name;
        private set { if (_name != value) { _name = value; OnPropertyChanged(); OnPropertyChanged(nameof(Initial)); } }
    }

    public string Initial => string.IsNullOrEmpty(Name) ? "?" : Name[..1].ToUpperInvariant();

    public ImageSource? Icon
    {
        get => _icon;
        private set { if (_icon != value) { _icon = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasNoIcon)); } }
    }

    public bool HasNoIcon => Icon == null;

    public bool IsFavorite
    {
        get => _isFavorite;
        private set { if (_isFavorite != value) { _isFavorite = value; OnPropertyChanged(); } }
    }

    public bool IsHidden
    {
        get => _isHidden;
        private set { if (_isHidden != value) { _isHidden = value; OnPropertyChanged(); } }
    }

    public bool IsEffectivelyMuted => IsMuted || Volume <= 0;

    private double _sliderValue;
    public double SliderValue
    {
        get => _sliderValue;
        set
        {
            if (!double.IsFinite(value) || _sliderValue == value) return;
            _sliderValue = Math.Clamp(value, 0, 100);
            Volume = (int)Math.Round(_sliderValue);
            OnPropertyChanged();
        }
    }

    public int Volume
    {
        get => _volume;
        set
        {
            int clamped = Math.Clamp(value, 0, 100);
            if (_volume == clamped) return;

            bool wasEffMuted = IsEffectivelyMuted;
            _volume = clamped;
            OnPropertyChanged();
            OnPropertyChanged(nameof(PercentText));
            OnPropertyChanged(nameof(IconFillClipRect));

            if (wasEffMuted != IsEffectivelyMuted)
            {
                OnPropertyChanged(nameof(MuteIconGeometry));
                OnPropertyChanged(nameof(SliderBrush));
            }

            if (clamped == 0)
                UpdatePeakLevel(0f);

            if (!_suppressCallback)
                _onUserVolumeChange(this, clamped);
        }
    }

    public bool IsMuted
    {
        get => _isMuted;
        private set
        {
            if (_isMuted == value) return;
            _isMuted = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(MuteIconGeometry));
            OnPropertyChanged(nameof(PercentText));
            OnPropertyChanged(nameof(SliderBrush));
            OnPropertyChanged(nameof(IconFillClipRect));
            if (_isMuted)
                UpdatePeakLevel(0f);
        }
    }

    public string? RoutedDeviceId
    {
        get => _routedDeviceId;
        private set
        {
            if (_routedDeviceId == value) return;
            _routedDeviceId = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasCustomRoute));
            OnPropertyChanged(nameof(RouteTooltip));
        }
    }

    public string? RoutedDeviceName
    {
        get => _routedDeviceName;
        private set
        {
            if (_routedDeviceName == value) return;
            _routedDeviceName = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(RouteTooltip));
        }
    }

    private bool _meter=true, _highlight=true;
    internal bool OnScreen { get; set; }=true;
    internal bool SimpleMeter { get; private set; }
    internal void SetMeterMode(AppSettings settings)
    {
        SimpleMeter=settings.ReduceLoad;
        if (_meter==settings.SignalMeters && _highlight==settings.HighlightActivity) return;
        _meter=settings.SignalMeters;
        _highlight=settings.HighlightActivity;
        OnPropertyChanged(nameof(PeakLevel));
        OnPropertyChanged(nameof(IsPlayingAudio));
    }
    public double PeakLevel => _meter ? _peakLevel : 0;
    public bool IsPlayingAudio => _highlight && _peakLevel > 0.015;

    public bool HasCustomRoute => !string.IsNullOrEmpty(RoutedDeviceId);
    public string RouteTooltip => Loc.Instance.FormatRouteTooltip(RoutedDeviceName);
    public string DragTooltip => Loc.Instance.DragReorderTooltip;
    public string FavoriteTooltip => Loc.Instance.FavoriteTooltip;
    public string HideTooltip => Loc.Instance.HideAppTooltip;
    public string ShowTooltip => Loc.Instance.ShowAppTooltip;
    public Geometry MuteIconGeometry => IsEffectivelyMuted ? IconAssets.SpeakerOffGeometry : IconAssets.SpeakerOnGeometry;
    public Rect IconFillClipRect => IconAssets.CreateSpeakerFillClipRect(Volume, IsMuted);
    public string PercentText => IsEffectivelyMuted ? Loc.Instance.MutedLabel : $"{Volume}%";
    public Brush SliderBrush => IsEffectivelyMuted
        ? ThemeManager.GetBrush("TextSubtleBrush")
        : ThemeManager.GetBrush("AccentBrush");

    public AppSessionVm(AppSessionSnapshot snap, Action<AppSessionVm, int> onUserVolumeChange)
    {
        ProcessId = snap.ProcessId;
        AppKey = snap.AppKey;
        IsSystemSounds = snap.IsSystemSounds;
        _onUserVolumeChange = onUserVolumeChange;
        UpdateFromSystem(snap);
    }

    public bool MatchesSession(AppSessionSnapshot snap) =>
        ProcessId == snap.ProcessId && AppKey == snap.AppKey && IsSystemSounds == snap.IsSystemSounds;

    public void UpdateFromSystem(AppSessionSnapshot snap)
    {
        _suppressCallback = true;
        try
        {
            Name = snap.Name;
            Icon = snap.Icon;
            SliderValue = snap.VolumePercent;
            IsMuted = snap.IsMuted;
            IsFavorite = snap.IsFavorite;
            IsHidden = snap.IsHidden;
            RoutedDeviceId = snap.RoutedDeviceId;
            RoutedDeviceName = snap.RoutedDeviceName;
            UpdatePeakLevel(snap.PeakLevel);
        }
        finally
        {
            _suppressCallback = false;
        }
    }

    public void UpdatePeakLevel(float rawPeak)
    {
        double target = IsEffectivelyMuted || !float.IsFinite(rawPeak) ? 0.0 : Math.Clamp(rawPeak, 0f, 1f);
        double next = target >= _peakLevel ? target : _peakLevel * 0.68;
        if (next < 0.01)
            next = 0.0;

        if (Math.Abs(_peakLevel - next) < 0.004 && (next == 0) == (_peakLevel == 0)
            && (!_highlight || (next > 0.015) == IsPlayingAudio))
            return;

        bool wasPlaying = IsPlayingAudio;
        _peakLevel = next;
        if (_meter) OnPropertyChanged(nameof(PeakLevel));
        if (wasPlaying != IsPlayingAudio)
            OnPropertyChanged(nameof(IsPlayingAudio));
    }

    public void NotifyThemeOrLanguageChanged()
    {
        OnPropertyChanged(nameof(PercentText));
        OnPropertyChanged(nameof(RouteTooltip));
        OnPropertyChanged(nameof(DragTooltip));
        OnPropertyChanged(nameof(FavoriteTooltip));
        OnPropertyChanged(nameof(HideTooltip));
        OnPropertyChanged(nameof(ShowTooltip));
        OnPropertyChanged(nameof(SliderBrush));
        OnPropertyChanged(nameof(IconFillClipRect));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}