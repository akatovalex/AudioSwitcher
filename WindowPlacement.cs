using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace AudioSwitch;

public partial class MainWindow
{
    private bool _nativeMove, _nativeResize, _restoreQueued;
    private (int? X,int? Y) SavedPosition => _miniActive
        ? (_settings.MiniX, _settings.MiniY) : (_settings.WindowX, _settings.WindowY);

    private void SaveWindowPosition()
    {
        if (!IsLoaded || !IsVisible || WindowState == WindowState.Minimized) return;
        if (!_miniActive) _settings.NormalMaximized = WindowState == WindowState.Maximized;
        if (WindowState != WindowState.Normal) return;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var r)) return;
        if (_miniActive) { _settings.MiniX = r.Left; _settings.MiniY = r.Top; }
        else { _settings.WindowX = r.Left; _settings.WindowY = r.Top; }
    }

    private void RestoreModePosition()
    {
        if (_restoreQueued || !IsLoaded || !IsVisible) return;
        _restoreQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            _restoreQueued = false;
            if (!IsVisible || WindowState != WindowState.Normal || _nativeMove) return;
            FitContent();
            KeepOnMonitor(true);
        });
    }

    // Use physical screen pixels. Let Windows finish its snap operation first.
    private void KeepOnMonitor(bool restore)
    {
        if (_nativeMove || WindowState != WindowState.Normal || _isExplicitExit) return;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var rect)) return;
        var target = SavedPosition;
        int x = rect.Left, y = rect.Top;
        var probe = rect;
        if (restore && target.X is int sx && target.Y is int sy && sx < int.MaxValue && sy < int.MaxValue)
        {
            x = sx; y = sy;
            probe = new RECT { Left=x, Top=y, Right=x+1, Bottom=y+1 };
        }
        var monitor = MonitorFromRect(ref probe, MONITOR_DEFAULTTONEAREST);
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor,ref info)) return;
        var area = info.rcWork;
        int width = rect.Right - rect.Left, height = rect.Bottom - rect.Top;
        int w = Math.Min(width, area.Right-area.Left), h = Math.Min(height,area.Bottom-area.Top);
        int left = LayoutOrder.ClampOrigin(x,w,area.Left,area.Right);
        int top = LayoutOrder.ClampOrigin(y,h,area.Top,area.Bottom);
        if (left == rect.Left && top == rect.Top && width == w && height == h) return;
        // Don't detach a native snap group because of the invisible window border.
        if (!restore && _externalPlacement && Math.Abs(left-rect.Left)<=8 && Math.Abs(top-rect.Top)<=8 &&
            width-w<=16 && height-h<=16) return;
        SetWindowPos(hwnd,IntPtr.Zero,left,top,w,h,SWP_NOZORDER|SWP_NOACTIVATE);
    }

    private void PlacementMessage(int msg)
    {
        switch (msg)
        {
            case 0x0231: // WM_ENTERSIZEMOVE
                _nativeMove = true;
                _nativeResize = false;
                break;
            case 0x0214: // WM_SIZING
                _nativeResize = true;
                break;
            case 0x0232: // WM_EXITSIZEMOVE
                _nativeMove = false;
                _tabBottom = null;
                if (_nativeResize && WindowState == WindowState.Normal)
                {
                    _manualHeightOverride = true;
                    if (_miniActive) _settings.MiniHeight = LayoutOrder.ValidMiniHeight(ActualHeight / _uiScale);
                }
                Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () =>
                {
                    if (_isExplicitExit || !IsVisible || _nativeMove) return;
                    KeepOnMonitor(false);
                    SaveWindowPosition();
                    SettingsStore.Save(_settings);
                });
                break;
            case 0x007E: // WM_DISPLAYCHANGE
                if (IsVisible) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => KeepOnMonitor(false));
                break;
        }
    }
}
