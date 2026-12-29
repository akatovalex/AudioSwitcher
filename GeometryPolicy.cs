using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace AudioSwitch;

public partial class MainWindow
{
    private TabLayout? _tabs;
    private bool _adaptQueued, _geometryActive, _monitorRecovery;
    private double _naturalHeight;
    private FrameOptions Frame=>_settings.Frame(_miniActive);
    private bool Locked=>Frame.Locked;
    private AxisRule HeightRule=>Frame.Rule(false);
    private AxisRule WidthRule=>Frame.Rule(true,IsWide);
    private bool Following=>!Locked && HeightRule==AxisRule.Exact;
    private double SafeWidth=>Frame.Rule(true) is AxisRule.Minimum or AxisRule.Exact?PreferredWidth:
        Math.Round((_miniActive?231:328)*_uiScale+OuterBorderMargin);
    private string? _lastWideDisplay;
    private bool IsWide=>IsLoaded && Frame.FullWidths.ContainsKey(DisplayInfo.For(this).Id);
    private void SetContentWidth()=>RootContentGrid.MaxWidth=Frame.Stretch?double.PositiveInfinity:(_miniActive?350:BaseInnerWidth);

    private void ToggleWide()
    {
        if(!IsLoaded || Locked || !IsVisible)return;
        if(WindowState!=WindowState.Normal)WindowState=WindowState.Normal;
        var d=DisplayInfo.For(this);
        if(Frame.FullWidths.Remove(d.Id,out var before))
        {
            _lastWideDisplay=null;
            SetPhysicalWidth(d,before);
        }
        else
        {
            if(Frame.FullWidths.Count>=48)Frame.FullWidths.Remove(Frame.FullWidths.Keys.First());
            Frame.FullWidths[d.Id]=Math.Max(ActualWidth,SafeWidth);
            SetPhysicalWidth(d,null);
            _lastWideDisplay=d.Id;
        }
        QueueAdapt();
        Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,()=>{
            SaveWindowPosition();SettingsStore.Save(_settings);
        });
    }
    private void SetPhysicalWidth(DisplayInfo d,double? requested)
    {
        var hwnd=new WindowInteropHelper(this).Handle;
        if(hwnd==0 || !GetWindowRect(hwnd,out var r))return;
        double scale=VisualTreeHelper.GetDpi(this).DpiScaleX;
        int w=requested==null?d.Width:Math.Min(d.Width,(int)Math.Round(Math.Max(requested.Value,SafeWidth)*scale));
        int x=requested==null?d.Left:Math.Clamp(r.Left,d.Left,d.Left+d.Width-w);
        if(x==r.Left && w==r.Right-r.Left)return;
        _placingTile=true;
        try{SetWindowPos(hwnd,IntPtr.Zero,x,r.Top,w,r.Bottom-r.Top,SWP_NOZORDER|SWP_NOACTIVATE|SWP_NOCOPYBITS);}
        finally{_placingTile=false;}
    }
    private bool FixedBounds=>Locked && _geometryActive && !_monitorRecovery;
    private bool IgnoreAutoFit=>FixedBounds || (!Following && (_manualHeightOverride || _externalPlacement));

    private void RefreshEdge()
    {
        if (!_miniActive) return;
        var handle=new WindowInteropHelper(this).Handle;
        if (!IsVisible || handle==IntPtr.Zero || !GetWindowRect(handle,out var r))
        {
            MediaButtons.SetEdge(ModePoint is {} p && (p.EdgeX!=0 || p.EdgeY!=0));
            return;
        }
        var d=DisplayInfo.For(this);
        MediaButtons.SetEdge(ViewPolicy.NearEdge(r.Left-d.Left,r.Top-d.Top,r.Right-r.Left,r.Bottom-r.Top,
            d.Width,d.Height,VisualTreeHelper.GetDpi(this).DpiScaleX));
    }

    private void RememberSize()
    {
        if(!IsVisible || !IsLoaded || WindowState!=WindowState.Normal || _placingTile || _restoreQueued) return;
        bool save=Locked || (_manualHeightOverride || _externalPlacement);
        double w=save?ActualWidth:0,h=save?ActualHeight:0;
        if(_miniActive){_settings.PlayerWidth=w; _settings.PlayerHeight=h;}
        else {_settings.SavedWidth=w; _settings.SavedHeight=h;}
    }

    private void RestoreSize()
    {
        if(!Locked && Frame.Sizing==WindowSizing.Content)return;
        double w=_miniActive?_settings.PlayerWidth:_settings.SavedWidth;
        double h=_miniActive?_settings.PlayerHeight:_settings.SavedHeight;
        if(!(w is >0 and <=32768 && h is >0 and <=32768)) return;
        _applyingScale=true;
        try
        {
            Width=WidthRule==AxisRule.Exact && !Locked?PreferredWidth:Math.Max(MinWidth,w);
            Height=Math.Max(MinHeight,h);
            _manualHeightOverride=true;
            _externalPlacement=true;
        }
        finally {_applyingScale=false;}
    }

    private void ApplyLock(bool restoring=false)
    {
        if(Locked && WindowState==WindowState.Maximized)
        {
            var area=GetCurrentMonitorWorkAreaDip();
            WindowState=WindowState.Normal;
            Left=area.Left; Top=area.Top; Width=area.Width; Height=area.Height;
        }
        var resize=Locked?ResizeMode.CanMinimize:ResizeMode.CanResize;
        if(ResizeMode!=resize) ResizeMode=resize;
        MaximizeButton.IsEnabled=!Locked;
        MiniToggle.IsEnabled=MiniBack.IsEnabled=true;
        if(!restoring && IsLoaded && IsVisible && Locked) { _geometryActive=true; SaveWindowPosition(); RememberSize(); }
        if(!Locked) UpdateMinimumHeight(_uiScale);
        QueueAdapt();
    }

    private void QueueAdapt()
    {
        if(!IsLoaded || !IsVisible || _isExplicitExit || _adaptQueued || _nativeMove) return;
        _adaptQueued=true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded,()=>
        {
            _adaptQueued=false;
            if(!IsVisible || _isExplicitExit || _nativeMove || WindowState==WindowState.Minimized) return;
            var work=GetCurrentMonitorWorkAreaDip();
            double needed=ContentMinimumHeight(_uiScale);
            bool overflow=(Locked || work.Height<needed || work.Width<SafeWidth) &&
                (ActualHeight+1<needed || ActualWidth+1<SafeWidth);
            AccessScroll.VerticalScrollBarVisibility=overflow?ScrollBarVisibility.Auto:ScrollBarVisibility.Disabled;
            AccessScroll.HorizontalScrollBarVisibility=overflow?ScrollBarVisibility.Auto:ScrollBarVisibility.Disabled;
            ContentHost.MinHeight=overflow?needed:0;
            ContentHost.MinWidth=overflow?SafeWidth:0;
            _naturalHeight=Math.Max(needed,MeasureTabHeight(Math.Max(needed,work.Height-8)));
            ContentHost.Place(Math.Max(0,_naturalHeight-OuterBorderMargin),
                ViewPolicy.Dock(_settings.Alignment,_settings.ReverseOrder));
            if (WindowState!=WindowState.Normal || FixedBounds) return;
            if(_restoreQueued)return;
            var display=DisplayInfo.For(this);
            if(IsWide)
            {
                SetPhysicalWidth(display,null);
                _lastWideDisplay=display.Id;
            }
            else
            {
                double current=ActualWidth;
                if(_lastWideDisplay!=null && Frame.FullWidths.TryGetValue(_lastWideDisplay,out var original))
                    current=original;
                _lastWideDisplay=null;
                var width=FrameOptions.Bound(WidthRule,current,PreferredWidth,SafeWidth,work.Width);
                if(Math.Abs(ActualWidth-width)>1)SetPhysicalWidth(display,width);
            }
            var height=FrameOptions.Bound(HeightRule,ActualHeight,_naturalHeight,MinHeight,work.Height);
            // Never let the second measure pass resize from the top while a fit is pending.
            if (Following)
            {
                if (!_fitQueued) FitContent();
            }
            else if (Math.Abs(ActualHeight-height)>1)
                FitHeightAtCurrentEdge(work,height);
        });
    }

    private void ResetSize()
    {
        if(Locked || !IsLoaded) return;
        if(WindowState!=WindowState.Normal) WindowState=WindowState.Normal;
        var work=GetCurrentMonitorWorkAreaDip();
        bool right=Math.Abs(Left+ActualWidth-work.Right)<=10;
        bool bottom=Math.Abs(Top+ActualHeight-work.Bottom)<=10;
        Frame.FullWidths.Remove(DisplayInfo.For(this).Id);_lastWideDisplay=null;
        _externalPlacement=_manualHeightOverride=false;
        if(_miniActive){_settings.MiniHeight=null;_settings.MiniDisplay=null;}
        _pendingBottom=null;
        _applyingScale=true;
        try
        {
            Width=PreferredWidth;
            if(right) Left=work.Right-Width;
            double height=MeasureTabHeight(work.Height-8);
            ApplyWindowPlacement(bottom?work.Bottom-height:Top,height);
        }
        finally{_applyingScale=false;}
        QueueAdapt();
        Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,()=>{
            if(Locked || _isExplicitExit) return;
            KeepOnMonitor(false); RefreshEdge(); SaveWindowPosition(); SettingsStore.Save(_settings);
        });
    }

    private void RecoverMonitor()
    {
        if(!IsVisible || !IsLoaded || _monitorRecovery) return;
        _monitorRecovery=true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded,()=>{
            try
            {
                if(!IsVisible || _isExplicitExit) return;
                var area=GetCurrentMonitorWorkAreaDip();
                MinWidth=Math.Min(SafeWidth,area.Width);
                MinHeight=Math.Min(Locked?ActualHeight:ContentMinimumHeight(_uiScale),area.Height);
                KeepOnMonitor(false);
                RefreshEdge();
            }
            finally { _monitorRecovery=false; QueueAdapt(); }
        });
    }
}
