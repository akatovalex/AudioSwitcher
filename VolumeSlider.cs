using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace AudioSwitch;

public sealed class VolumeSlider : Slider
{
    public static readonly DependencyProperty RailHeightProperty = DependencyProperty.Register(
        nameof(RailHeight), typeof(double), typeof(VolumeSlider), new PropertyMetadata(3.5));
    public double RailHeight
    {
        get => (double)GetValue(RailHeightProperty);
        set => SetValue(RailHeightProperty, value);
    }

    public event EventHandler? DragFinished;
    private Track? _track;
    private bool _dragging;
    private double _offset;
    private TimeSpan? _lastFrame;

    public VolumeSlider()
    {
        Unloaded += (_, _) => EndDrag();
        IsVisibleChanged += (_, _) => { if (!IsVisible) EndDrag(); };
        IsEnabledChanged += (_, _) => { if (!IsEnabled) EndDrag(); };
    }

    public override void OnApplyTemplate()
    {
        EndDrag();
        base.OnApplyTemplate();
        _track = GetTemplateChild("PART_Track") as Track;
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (_track?.Thumb is not Thumb thumb || _track.ActualWidth <= thumb.ActualWidth)
        {
            base.OnPreviewMouseLeftButtonDown(e);
            return;
        }
        _offset = thumb.IsMouseOver ? e.GetPosition(thumb).X - thumb.ActualWidth / 2 : 0;
        Focus();
        if (!IsEnabled || !IsVisible || !CaptureMouse()) return;
        if (!IsMouseCaptured || !IsEnabled || !IsVisible)
        {
            if (IsMouseCaptured) ReleaseMouseCapture();
            return;
        }
        e.Handled = true;
        if (!_dragging)
        {
            _dragging = true;
            CompositionTarget.Rendering += RenderDrag;
        }
        MoveTo(e.GetPosition(_track).X);
    }

    // Mouse input can arrive faster than display refresh. Keep only the latest
    // physical position, and update the WPF track exactly once per rendered frame.
    private void RenderDrag(object? sender, EventArgs e)
    {
        if (!IsEnabled || !IsVisible || !IsMouseCaptured || Mouse.LeftButton != MouseButtonState.Pressed || _track == null)
        {
            EndDrag();
            return;
        }
        if (e is RenderingEventArgs frame)
        {
            if (_lastFrame == frame.RenderingTime) return;
            _lastFrame = frame.RenderingTime;
        }
        if (GetCursorPos(out var pixel))
            MoveTo(_track.PointFromScreen(new Point(pixel.X, pixel.Y)).X);
        else MoveTo(Mouse.GetPosition(_track).X);
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct CursorPoint { public int X, Y; }
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetCursorPos(out CursorPoint point);

    private double Fraction(double x,Thumb thumb)
    {
        double fraction=LayoutOrder.Position(x,_track!.ActualWidth,thumb.ActualWidth);
        return IsDirectionReversed ? 1-fraction : fraction;
    }

    internal double? FractionAt(MouseEventArgs e)
    {
        if (_track?.Thumb is not Thumb thumb || _track.ActualWidth<=thumb.ActualWidth) return null;
        double x=e.GetPosition(_track).X;
        return double.IsFinite(x) ? Fraction(x-(_dragging ? _offset : 0),thumb) : null;
    }

    private void MoveTo(double x)
    {
        if (_track?.Thumb is not Thumb thumb || !double.IsFinite(x)) return;
        SetCurrentValue(ValueProperty, LayoutOrder.SliderValue(Fraction(x-_offset,thumb), Minimum, Maximum, IsSnapToTickEnabled ? TickFrequency : 0));
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!_dragging) { base.OnPreviewMouseLeftButtonUp(e); return; }
        e.Handled = true;
        try { if (_track != null) MoveTo(e.GetPosition(_track).X); }
        finally { EndDrag(); }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        if (!IsMouseCaptured) EndDrag();
        base.OnLostMouseCapture(e);
    }

    private void EndDrag()
    {
        if (!_dragging) return;
        _dragging = false;
        _lastFrame = null;
        CompositionTarget.Rendering -= RenderDrag;
        if (IsMouseCaptured) ReleaseMouseCapture();
        DragFinished?.Invoke(this, EventArgs.Empty);
    }
}
