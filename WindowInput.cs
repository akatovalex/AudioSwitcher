using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace AudioSwitch;

public partial class MainWindow
{
    private Point? _moveOrigin;
    private bool _snapPressed, _snapHover, _snapInstalled;
    private const int HTMAXBUTTON = 9;

    internal bool CanDragFrom(DependencyObject? target)
    {
        if(Locked) return false;
        while (target != null)
        {
            if (target == this || target == MainCardBorder) return true;
            if (target is ButtonBase or RangeBase or Thumb or TextBoxBase or PasswordBox
                or Selector or MenuBase or Hyperlink or ResizeGrip or Popup
                || target is FrameworkElement { Cursor: { } cursor } && (cursor == Cursors.SizeNS || cursor == Cursors.Hand))
                return false;
            target = target is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(target) : LogicalTreeHelper.GetParent(target);
        }
        return false;
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonDown(e);
        if (e.Handled || _snapPressed || e.ClickCount != 1 || Mouse.Captured != null ||
            !CanDragFrom(e.OriginalSource as DependencyObject)) return;
        if (CaptureMouse())
        {
            _moveOrigin = e.GetPosition(this);
            e.Handled = true;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (Locked || _moveOrigin is not Point start || !IsMouseCaptured || e.LeftButton != MouseButtonState.Pressed) return;
        var delta = e.GetPosition(this) - start;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        ReleaseMouseCapture();
        SettingsPopup.IsOpen = false;
        _pendingBottom = null;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || Mouse.LeftButton != MouseButtonState.Pressed) return;
        SendMessageW(hwnd, 0x00A1, 2, GetMessagePos()); // WM_NCLBUTTONDOWN, HTCAPTION
        if (_isExplicitExit || !IsLoaded) return;
        // WM_EXITSIZEMOVE records the final monitor and mode after the shell settles.
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonUp(e);
        if (!IsMouseCaptured || (!_snapPressed && !_moveOrigin.HasValue)) return;
        bool maximize = _snapPressed && MaximizeButton.IsVisible &&
            new Rect(MaximizeButton.RenderSize).Contains(e.GetPosition(MaximizeButton));
        e.Handled = true;
        ReleaseMouseCapture();
        if (maximize) Maximize_Click(MaximizeButton, e);
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (e.OriginalSource != this) return;
        _moveOrigin = null;
        _snapPressed = false;
    }

    private IntPtr SnapHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == 0x02A2 || msg == 0x0200) // WM_NCMOUSELEAVE / WM_MOUSEMOVE
        {
            if (_snapHover) MaximizeButton.ClearValue(BackgroundProperty);
            _snapHover = false;
            return IntPtr.Zero;
        }
        if (!MaximizeButton.IsVisible || !MaximizeButton.IsEnabled || _miniActive) return IntPtr.Zero;
        if (msg == 0x0084 && Mouse.Captured == null) // WM_NCHITTEST
        {
            var xy = LayoutOrder.ScreenPoint(lParam.ToInt64());
            var pt = MaximizeButton.PointFromScreen(new Point(xy.X, xy.Y));
            if (new Rect(MaximizeButton.RenderSize).Contains(pt))
            {
                handled = true;
                return HTMAXBUTTON;
            }
        }
        if (msg == 0x00A0 && wParam == HTMAXBUTTON && !_snapHover)
        {
            _snapHover = true;
            MaximizeButton.SetResourceReference(BackgroundProperty, "HoverSurfaceBrush");
            var track = new MouseTrack { Size = (uint)Marshal.SizeOf<MouseTrack>(), Flags = 0x12, Window = hwnd };
            TrackMouseEvent(ref track);
            // Do not swallow WM_NCMOUSEMOVE. Windows needs it to start the hover timer.
        }
        if ((msg == 0x00A1 || msg == 0x00A3) && wParam == HTMAXBUTTON)
        {
            _snapPressed = CaptureMouse();
            handled = _snapPressed;
        }
        return IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseTrack { public uint Size, Flags; public IntPtr Window; public uint Time; }
    [DllImport("user32.dll")] private static extern bool TrackMouseEvent(ref MouseTrack track);
    [DllImport("user32.dll")] private static extern int GetMessagePos();
    [DllImport("user32.dll", ExactSpelling=true)]
    private static extern IntPtr SendMessageW(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);
}
