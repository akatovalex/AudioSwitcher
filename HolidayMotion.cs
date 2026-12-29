using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AudioSwitch;

// Only the small set of animated brush properties needs clocks. No per-frame window redraw loop.
public abstract class HolidayMotion : FrameworkElement
{
    public static readonly DependencyProperty MotionEnabledProperty = DependencyProperty.Register(
        nameof(MotionEnabled), typeof(bool), typeof(HolidayMotion),
        new PropertyMetadata(false, (element, _) => ((HolidayMotion)element).UpdateMotion()));

    public bool MotionEnabled
    {
        get => (bool)GetValue(MotionEnabledProperty);
        set => SetValue(MotionEnabledProperty, value);
    }

    private Window? _owner;
    internal bool Running { get; private set; }

    protected HolidayMotion()
    {
        Loaded += (_, _) =>
        {
            Detach();
            _owner = Window.GetWindow(this);
            if (_owner != null)
            {
                _owner.StateChanged += StateChanged;
                _owner.Closed += Closed;
            }
            UpdateMotion();
        };
        Unloaded += (_, _) => Detach();
        IsVisibleChanged += (_, _) => UpdateMotion();
    }

    private void StateChanged(object? sender, EventArgs e) => UpdateMotion();
    private void Closed(object? sender, EventArgs e) => Detach();

    private void Detach()
    {
        if (_owner != null)
        {
            _owner.StateChanged -= StateChanged;
            _owner.Closed -= Closed;
            _owner = null;
        }
        UpdateMotion();
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        UpdateMotion();
    }

    private void UpdateMotion()
    {
        bool run = MotionEnabled && IsVisible && IsLoaded && ActualWidth >= 60 && ActualHeight >= 32 &&
            _owner is { WindowState: not WindowState.Minimized };
        if (run == Running) return;
        Running = run;
        SetRunning(run);
        InvalidateVisual();
    }

    protected abstract void SetRunning(bool run);

    protected static void Loop(Animatable target, DependencyProperty property, DoubleAnimationBase timeline)
    {
        timeline.RepeatBehavior = RepeatBehavior.Forever;
        Timeline.SetDesiredFrameRate(timeline, 30);
        timeline.Freeze();
        target.BeginAnimation(property, timeline);
    }
}

public sealed class BackgroundSnow : HolidayMotion
{
    public static readonly DependencyProperty InkProperty = DependencyProperty.Register(
        nameof(Ink), typeof(Brush), typeof(BackgroundSnow),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush Ink
    {
        get => (Brush)GetValue(InkProperty);
        set => SetValue(InkProperty, value);
    }

    private readonly List<TranslateTransform> _offsets = new();
    private readonly Vector[] _resting = new Vector[HolidayMotionPolicy.Snow.Count];
    internal int LayerCount => _offsets.Count;

    protected override void SetRunning(bool run)
    {
        for(int i=0;i<_offsets.Count;i++)
        {
            var offset=_offsets[i];
            _resting[i]=new Vector(offset.X,offset.Y);
            offset.BeginAnimation(TranslateTransform.XProperty, null);
            offset.BeginAnimation(TranslateTransform.YProperty, null);
        }
        _offsets.Clear();
        if (!run) return;

        foreach (var layer in HolidayMotionPolicy.Snow)
        {
            var offset = new TranslateTransform();
            // The end of each fall is exactly one tile below its start.
            Loop(offset, TranslateTransform.YProperty, new DoubleAnimation(0, layer.Height,
                TimeSpan.FromSeconds(layer.Height / layer.Speed)));
            double drift = layer.Seed % 2 == 0 ? layer.Drift : -layer.Drift;
            Loop(offset, TranslateTransform.XProperty, new DoubleAnimation(-drift, drift,
                TimeSpan.FromSeconds(layer.DriftSeconds))
            {
                AutoReverse = true, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            });
            _offsets.Add(offset);
        }
    }

    // The same three frozen drawings can be used in both windows at any size.
    private static readonly Lazy<Geometry[]> Patterns = new(() =>
        HolidayMotionPolicy.Snow.Select(MakePattern).ToArray());

    private static Geometry MakePattern(HolidayMotionPolicy.SnowLayer layer)
    {
        var random = new Random(layer.Seed);
        var shape = new StreamGeometry();
        using (var ctx = shape.Open())
        {
            void Line(double x, double y, double dx, double dy)
            {
                ctx.BeginFigure(new Point(x, y), false, false);
                ctx.LineTo(new Point(x + dx, y + dy), true, false);
            }
            for (int i = 0; i < layer.Count; i++)
            {
                double x = 6 + random.NextDouble() * (layer.Width - 12);
                double y = 6 + random.NextDouble() * (layer.Height - 12);
                double r = (.72 + .28 * random.NextDouble()) * layer.Radius;
                if (r <= 1)
                {
                    Line(x, y, 0, .35);
                    continue;
                }
                double phase = random.NextDouble() * Math.PI;
                for (int arm = 0; arm < 6; arm++)
                {
                    double theta = phase + arm * Math.PI / 3;
                    double dx = Math.Cos(theta) * r, dy = Math.Sin(theta) * r;
                    Line(x, y, dx, dy);
                    if (r < 3.2) continue;
                    for (int side = -1; side <= 1; side += 2)
                        Line(x + .55 * dx, y + .55 * dy,
                            .18 * dx - side * .23 * dy, .18 * dy + side * .23 * dx);
                }
            }
        }
        shape.Freeze();
        return shape;
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (Ink == null || Visibility != Visibility.Visible) return;
        var bounds = new Rect(RenderSize);
        for (int i = 0; i < HolidayMotionPolicy.Snow.Count; i++)
        {
            var layer = HolidayMotionPolicy.Snow[i];
            var tile = new Rect(0, 0, layer.Width, layer.Height);
            var color = Ink.CloneCurrentValue();
            color.Opacity = layer.Opacity;
            var pen = new Pen(color, layer.Radius <= 1 ? 1.65 : .85)
            {
                StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round
            };
            var pattern = new GeometryDrawing(null, pen, Patterns.Value[i]);
            pattern.Freeze();
            var texture = new DrawingBrush(pattern)
            {
                ViewboxUnits = BrushMappingMode.Absolute, ViewportUnits = BrushMappingMode.Absolute,
                Viewbox = tile, Viewport = tile, TileMode = TileMode.Tile,
                Transform = Running ? _offsets[i] : new TranslateTransform(_resting[i].X,_resting[i].Y)
            };
            dc.DrawRoundedRectangle(texture, null, bounds, 12, 12);
        }
    }
}
