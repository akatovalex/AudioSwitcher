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

    [DllImport("user32.dll", ExactSpelling=true)]
    private static extern bool IsWindowArranged(IntPtr hwnd);
    private static bool ShellArranged(IntPtr hwnd)
    {
        try { return IsWindowArranged(hwnd); }
        catch (EntryPointNotFoundException) { return false; }
    }
    private bool _placingTile;
    private int _placementVersion;

    private void SaveWindowPosition()
    {
        if (_applyingProfile || _placingTile || _restoreQueued || !IsLoaded || !IsVisible || WindowState == WindowState.Minimized) return;
        if (_miniActive) _settings.MiniMaximized = WindowState == WindowState.Maximized;
        else _settings.NormalMaximized = WindowState == WindowState.Maximized;
        if (WindowState == WindowState.Maximized)
        {
            // The top edge can maximize the player on a different display.
            // Preserve its previous normal bounds, but restore on this screen.
            if (_miniActive)
            {
                _settings.MiniDisplay ??= new SavedDisplay { X=.5,Y=.5 };
                _settings.MiniDisplay.Id=DisplayInfo.For(this).Id;
            }
            return;
        }
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var r)) return;
        RememberSize();
        var d=DisplayInfo.For(this);
        var point=new SavedDisplay { Id=d.Id, X=SavedDisplay.Ratio(r.Left,d.Left,d.Width-(r.Right-r.Left)),
            Y=SavedDisplay.Ratio(r.Top,d.Top,d.Height-(r.Bottom-r.Top)) };
        if (_miniActive)
        {
            int width=r.Right-r.Left,height=r.Bottom-r.Top;
            int tolerance=(int)Math.Ceiling(8*System.Windows.Media.VisualTreeHelper.GetDpi(this).DpiScaleX);
            point.EdgeX=SavedDisplay.Edge(r.Left-d.Left,d.Width,width,tolerance);
            point.EdgeY=SavedDisplay.Edge(r.Top-d.Top,d.Height,height,tolerance);
            bool tiled=!IsWide && (ShellArranged(hwnd) || _externalPlacement &&
                (point.EdgeX!=0 || point.EdgeY!=0 || height>=d.Height-tolerance || width>=d.Width-tolerance ||
                 _settings.MiniDisplay?.HasTile==true));
            if (tiled && d.Width>0 && d.Height>0)
            {
                point.TileWidth=Math.Min(1,width/(double)d.Width);
                point.TileHeight=Math.Min(1,height/(double)d.Height);
            }
            _settings.MiniDisplay=point;
        }
        else _settings.NormalDisplay=point;
        if (_miniActive) { _settings.MiniX = r.Left; _settings.MiniY = r.Top; }
        else { _settings.WindowX = r.Left; _settings.WindowY = r.Top; }
    }

    private void RestoreModePosition()
    {
        if (_restoreQueued || !IsLoaded || !IsVisible || _isExplicitExit) return;
        _pendingBottom=null;
        _restoreQueued = true;
        int version=++_placementVersion;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if(version!=_placementVersion)return;
            _restoreQueued = false;
            if (!IsVisible || WindowState != WindowState.Normal || _nativeMove) return;
            if (!Following && _miniActive && ModePoint?.HasTile==true) _externalPlacement=true;
            ApplyDisplayScale(ModeDisplay());
            FitContent();
            KeepOnMonitor(true);
            RefreshEdge();
            QueueAdapt();
            // A cross-DPI move can change the frame size after WM_DPICHANGED.
            Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () =>
            {
                if (version==_placementVersion && IsVisible && !_nativeMove && !_restoreQueued)
                {
                    KeepOnMonitor(true);
                    _geometryActive=true;
                    RefreshEdge();
                    QueueAdapt();
                }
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
        if(FixedBounds) return;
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
            if (!Following && !Locked && _miniActive && point.HasTile)
            {
                var dpi=System.Windows.Media.VisualTreeHelper.GetDpi(this);
                w=SavedDisplay.Extent(point.TileWidth,d.Width,(int)Math.Ceiling(MinWidth*dpi.DpiScaleX));
                h=SavedDisplay.Extent(point.TileHeight,d.Height,(int)Math.Ceiling(MinHeight*dpi.DpiScaleY));
                _externalPlacement=true;
            }
            x=SavedDisplay.Location(point.EdgeX,point.X,d.Left,d.Width,w);
            y=SavedDisplay.Location(point.EdgeY,point.Y,d.Top,d.Height,h);
        }
        else if (restore && target is (int sx,int sy)) { x=sx; y=sy; }
        int left = LayoutOrder.ClampOrigin(x,w,d.Left,d.Left+d.Width);
        int top = LayoutOrder.ClampOrigin(y,h,d.Top,d.Top+d.Height);
        if (left == rect.Left && top == rect.Top && width == w && height == h) return;
        // Don't detach a native snap group because of the invisible window border.
        if (!restore && _externalPlacement && Math.Abs(left-rect.Left)<=8 && Math.Abs(top-rect.Top)<=8 &&
            width-w<=16 && height-h<=16) return;
        _placingTile=true;
        try { SetWindowPos(hwnd,IntPtr.Zero,left,top,w,h,SWP_NOZORDER|SWP_NOACTIVATE); }
        finally { _placingTile=false; }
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
                _pendingBottom=null;
                ++_placementVersion;
                _restoreQueued=false;
                _nativeMove = true;
                _nativeResize = false;
                break;
            case 0x0214: // WM_SIZING
                _nativeResize = true;
                break;
            case 0x0232: // WM_EXITSIZEMOVE
                _nativeMove = false;
                _pendingBottom = null;
                if (_nativeResize && WindowState == WindowState.Normal)
                {
                    var display=DisplayInfo.For(this);
                    if(Math.Abs(ActualWidth*System.Windows.Media.VisualTreeHelper.GetDpi(this).DpiScaleX-display.Width)>3 &&
                        Frame.FullWidths.Remove(display.Id))_lastWideDisplay=null;
                    _manualHeightOverride = true;
                    if (_miniActive) _settings.MiniHeight = LayoutOrder.ValidMiniHeight(ActualHeight / _uiScale);
                }
                int moveVersion=_placementVersion;
                Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () =>
                {
                    if (moveVersion!=_placementVersion || _isExplicitExit || !IsVisible || _nativeMove) return;
                    ApplyDisplayScale(DisplayInfo.For(this));
                    KeepOnMonitor(false);
                    RefreshEdge();
                    QueueFit();
                    SaveWindowPosition();
                    SettingsStore.Save(_settings);
                });
                break;
            case 0x001A when wParam == 0x2f: // SPI_SETWORKAREA
            case 0x007E: // WM_DISPLAYCHANGE
                DisplayInfo.Clear();
                if (Locked) RecoverMonitor(); else if (IsVisible) RestoreModePosition();
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded,RefreshTrayDisplay);
                break;
            case 0x0003 when !_nativeMove && IsVisible && IsLoaded && !_restoreQueued && (_settings.ScaleByDisplay || _miniActive || Frame.FullWidths.Count>0):
                if (!_monitorUpdatePending)
                {
                    _monitorUpdatePending=true;
                    Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => {
                        _monitorUpdatePending=false;
                        if (!_nativeMove && IsVisible && !_restoreQueued) { ApplyDisplayScale(DisplayInfo.For(this)); RefreshEdge(); QueueAdapt(); }
                    });
                }
                break;
        }
    }
}
