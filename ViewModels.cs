using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;

namespace AudioSwitch;

public static class IconAssets
{
    public static readonly Geometry SpeakerOnGeometry = CreateFrozenGeometry(
        "M 3,9 L 7,9 L 12,4.5 L 12,19.5 L 7,15 L 3,15 Z M 15.5,8.5 A 5,5 0 0 1 15.5,15.5 M 18.5,5.5 A 9,9 0 0 1 18.5,18.5");

    public static readonly Geometry SpeakerOffGeometry = CreateFrozenGeometry(
        "M 3,9 L 7,9 L 12,4.5 L 12,19.5 L 7,15 L 3,15 Z M 16,9 L 21,15 M 21,9 L 16,15");

    private static Geometry CreateFrozenGeometry(string pathData)
    {
        var g = Geometry.Parse(pathData);
        g.Freeze();
        return g;
    }

    public static DrawingGroup CreateMegaphoneDrawing()
    {
        var group = new DrawingGroup();

        group.Children.Add(new GeometryDrawing(
            Brushes.Black,
            null,
            new EllipseGeometry(new Point(128, 128), 120, 120)));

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

        var cone = new StreamGeometry();
        using (var ctx = cone.Open())
        {
            ctx.BeginFigure(new Point(64, 104), true, true);
            ctx.LineTo(new Point(182, 62), true, false);
            ctx.LineTo(new Point(182, 190), true, false);
            ctx.LineTo(new Point(64, 148), true, false);
        }
        cone.Freeze();
        group.Children.Add(new GeometryDrawing(Brushes.White, null, cone));

        group.Children.Add(new GeometryDrawing(null, roundPen18, new LineGeometry(new Point(184, 66), new Point(184, 186))));
        group.Children.Add(new GeometryDrawing(null, roundPen18, new LineGeometry(new Point(84, 144), new Point(96, 188))));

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
    private ImageSource? _icon;
    private string? _routedDeviceId;
    private string? _routedDeviceName;

    public uint ProcessId { get; }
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

    public int Volume
    {
        get => _volume;
        set
        {
            int clamped = Math.Clamp(value, 0, 100);
            if (_volume == clamped) return;
            _volume = clamped;
            OnPropertyChanged();
            OnPropertyChanged(nameof(PercentText));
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

    public bool HasCustomRoute => !string.IsNullOrEmpty(RoutedDeviceId);
    public string RouteTooltip => Loc.Instance.FormatRouteTooltip(RoutedDeviceName);
    public Geometry MuteIconGeometry => IsMuted ? IconAssets.SpeakerOffGeometry : IconAssets.SpeakerOnGeometry;
    public string PercentText => IsMuted ? Loc.Instance.MutedLabel : $"{Volume}%";
    public Brush SliderBrush => IsMuted
        ? ThemeManager.GetBrush("TextSubtleBrush")
        : ThemeManager.GetBrush("AccentBrush");

    public AppSessionVm(AppSessionSnapshot snap, Action<AppSessionVm, int> onUserVolumeChange)
    {
        ProcessId = snap.ProcessId;
        IsSystemSounds = snap.IsSystemSounds;
        _onUserVolumeChange = onUserVolumeChange;
        UpdateFromSystem(snap);
    }

    public void UpdateFromSystem(AppSessionSnapshot snap)
    {
        _suppressCallback = true;
        try
        {
            Name = snap.Name;
            Icon = snap.Icon;
            Volume = snap.VolumePercent;
            IsMuted = snap.IsMuted;
            RoutedDeviceId = snap.RoutedDeviceId;
            RoutedDeviceName = snap.RoutedDeviceName;
        }
        finally
        {
            _suppressCallback = false;
        }
    }

    public void NotifyThemeOrLanguageChanged()
    {
        OnPropertyChanged(nameof(PercentText));
        OnPropertyChanged(nameof(RouteTooltip));
        OnPropertyChanged(nameof(SliderBrush));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}