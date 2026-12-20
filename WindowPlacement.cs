using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace AudioSwitch;

public partial class MainWindow
{
    private bool _monitorUpdatePending, _nativeMove, _nativeResize, _restoreQueued;
    private (int? X,int? Y) SavedPosition => _miniActive
        ? (_settings.MiniX, _settings.MiniY) : (_settings.WindowX, _settings.WindowY);

    private void SaveWindowPosition()
    {
        if (_restoreQueued || !IsLoaded || !IsVisible || WindowState == WindowState.Minimized) return;
        if (!_miniActive) _settings.NormalMaximized = WindowState == WindowState.Maximized;
        if (WindowState != WindowState.Normal) return;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var r)) return;
        var d=DisplayInfo.For(this);
        var point=new SavedDisplay { Id=d.Id, X=SavedDisplay.Ratio(r.Left,d.Left,d.Width-(r.Right-r.Left)),
            Y=SavedDisplay.Ratio(r.Top,d.Top,d.Height-(r.Bottom-r.Top)) };
        if (_miniActive) _settings.MiniDisplay=point;
        else _settings.NormalDisplay=point;
        if (_miniActive) { _settings.MiniX = r.Left; _settings.MiniY = r.Top; }
        else { _settings.WindowX = r.Left; _settings.WindowY = r.Top; }
    }

    private void RestoreModePosition()
    {
        if (_restoreQueued || !IsLoaded || !IsVisible || _isExplicitExit) return;
        _restoreQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            _restoreQueued = false;
            if (!IsVisible || WindowState != WindowState.Normal || _nativeMove) return;
            ApplyDisplayScale(ModeDisplay());
            FitContent();
            KeepOnMonitor(true);
            // A cross-DPI move can change the frame size after WM_DPICHANGED.
            Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () =>
            {
                if (IsVisible && !_nativeMove && !_restoreQueued) KeepOnMonitor(true);
            });
        });
    }

    private SurfaceMode Mode => _miniActive ? SurfaceMode.Mini : SurfaceMode.Main;
    private SavedDisplay? ModePoint => _miniActive ? _settings.MiniDisplay : _settings.NormalDisplay;
    private DisplayInfo ModeDisplay()
    {
        var nearest=SavedPosition is (int x,int y) ? DisplayInfo.At(x,y) : DisplayInfo.For(this);
        return DisplayInfo.Find(ModePoint?.Id, nearest);
    }

    private void ApplyDisplayScale(DisplayInfo d)
    {
        double scale=_settings.ScaleFor(Mode,d.Key);
        if (Math.Abs(scale-_uiScale)>.001)
            ApplyUiScale(scale,false);
    }

    // Use physical screen pixels. Let Windows finish its snap operation first.
    private void KeepOnMonitor(bool restore)
    {
        if (_nativeMove || WindowState != WindowState.Normal || _isExplicitExit) return;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var rect)) return;
        var target = SavedPosition;
        int x = rect.Left, y = rect.Top;
        var d=restore ? ModeDisplay() : DisplayInfo.For(this);
        int width = rect.Right - rect.Left, height = rect.Bottom - rect.Top;
        int w = Math.Min(width,d.Width), h = Math.Min(height,d.Height);
        if (restore && ModePoint is { } point)
        {
            x=SavedDisplay.Origin(point.X,d.Left,d.Width-w);
            y=SavedDisplay.Origin(point.Y,d.Top,d.Height-h);
        }
        else if (restore && target is (int sx,int sy)) { x=sx; y=sy; }
        int left = LayoutOrder.ClampOrigin(x,w,d.Left,d.Left+d.Width);
        int top = LayoutOrder.ClampOrigin(y,h,d.Top,d.Top+d.Height);
        if (left == rect.Left && top == rect.Top && width == w && height == h) return;
        // Don't detach a native snap group because of the invisible window border.
        if (!restore && _externalPlacement && Math.Abs(left-rect.Left)<=8 && Math.Abs(top-rect.Top)<=8 &&
            width-w<=16 && height-h<=16) return;
        SetWindowPos(hwnd,IntPtr.Zero,left,top,w,h,SWP_NOZORDER|SWP_NOACTIVATE);
    }

    internal void RefreshTrayDisplay()
    {
        if (_isExplicitExit || _trayFlyout?.IsVisible!=true) return;
        _trayDisplay=DisplayInfo.For(_trayFlyout);
        _trayFlyout.RefreshIfVisible(TrayScale);
    }

    private void PlacementMessage(int msg, IntPtr wParam)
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
                    ApplyDisplayScale(DisplayInfo.For(this));
                    KeepOnMonitor(false);
                    SaveWindowPosition();
                    SettingsStore.Save(_settings);
                });
                break;
            case 0x001A when wParam == 0x2f: // SPI_SETWORKAREA
            case 0x007E: // WM_DISPLAYCHANGE
                DisplayInfo.Clear();
                if (IsVisible) RestoreModePosition();
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded,RefreshTrayDisplay);
                break;
            case 0x0003 when !_nativeMove && IsVisible && IsLoaded && !_restoreQueued && _settings.ScaleByDisplay:
                if (!_monitorUpdatePending)
                {
                    _monitorUpdatePending=true;
                    Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => {
                        _monitorUpdatePending=false;
                        if (!_nativeMove && IsVisible && !_restoreQueued) ApplyDisplayScale(DisplayInfo.For(this));
                    });
                }
                break;
        }
    }
}
