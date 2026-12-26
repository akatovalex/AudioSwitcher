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
    private bool Locked=>_settings.GeometryLocked;
    private bool Following=>_settings.FollowContent;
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
        bool save=Locked || (!Following && (_manualHeightOverride || _externalPlacement));
        double w=save?ActualWidth:0,h=save?ActualHeight:0;
        if(_miniActive){_settings.PlayerWidth=w; _settings.PlayerHeight=h;}
        else {_settings.SavedWidth=w; _settings.SavedHeight=h;}
    }

    private void RestoreSize()
    {
        if(Following) return;
        double w=_miniActive?_settings.PlayerWidth:_settings.SavedWidth;
        double h=_miniActive?_settings.PlayerHeight:_settings.SavedHeight;
        if(!(w is >0 and <=32768 && h is >0 and <=32768)) return;
        _applyingScale=true;
        try
        {
            Width=Math.Max(MinWidth,w);
            Height=Math.Max(MinHeight,h);
            _manualHeightOverride=true;
            _externalPlacement=true;
        }
        finally {_applyingScale=false;}
    }

    private void ApplyLock()
    {
        if(Locked && WindowState==WindowState.Maximized)
        {
            var area=GetCurrentMonitorWorkAreaDip();
            WindowState=WindowState.Normal;
            Left=area.Left; Top=area.Top; Width=area.Width; Height=area.Height;
        }
        var resize=Locked?ResizeMode.CanMinimize:ResizeMode.CanResize;
        if(ResizeMode!=resize) ResizeMode=resize;
        MaximizeButton.IsEnabled=MiniToggle.IsEnabled=MiniBack.IsEnabled=!Locked;
        if(IsLoaded && IsVisible && Locked) { _geometryActive=true; SaveWindowPosition(); RememberSize(); }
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
            bool overflow=(Locked || work.Height<needed || work.Width<PreferredWidth) &&
                (ActualHeight+1<needed || ActualWidth+1<PreferredWidth);
            AccessScroll.VerticalScrollBarVisibility=overflow?ScrollBarVisibility.Auto:ScrollBarVisibility.Disabled;
            AccessScroll.HorizontalScrollBarVisibility=overflow?ScrollBarVisibility.Auto:ScrollBarVisibility.Disabled;
            ContentHost.MinHeight=overflow?needed:0;
            ContentHost.MinWidth=overflow?PreferredWidth:0;
            _naturalHeight=Math.Max(needed,MeasureTabHeight(Math.Max(needed,work.Height-8)));
            ContentHost.Place(Math.Max(0,_naturalHeight-OuterBorderMargin),
                ViewPolicy.Dock(_settings.Alignment,_settings.ReverseOrder));
            if (WindowState!=WindowState.Normal || FixedBounds) return;
            if(_settings.CapSize && ActualWidth>PreferredWidth+1) Width=PreferredWidth;
            if(!Following && _settings.LimitGrowth && ActualHeight>_naturalHeight+1)
                ApplyWindowPlacement(Top,_naturalHeight);
            if(Following) FitContent();
        });
    }

    private void ResetSize()
    {
        if(Locked || !IsLoaded) return;
        if(WindowState!=WindowState.Normal) WindowState=WindowState.Normal;
        var work=GetCurrentMonitorWorkAreaDip();
        bool right=Math.Abs(Left+ActualWidth-work.Right)<=10;
        bool bottom=Math.Abs(Top+ActualHeight-work.Bottom)<=10;
        _externalPlacement=_manualHeightOverride=false;
        if(_miniActive){_settings.MiniHeight=null;_settings.MiniDisplay=null;}
        _tabBottom=null;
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
                MinWidth=Math.Min(PreferredWidth,area.Width);
                MinHeight=Math.Min(Locked?ActualHeight:ContentMinimumHeight(_uiScale),area.Height);
                KeepOnMonitor(false);
                RefreshEdge();
            }
            finally { _monitorRecovery=false; QueueAdapt(); }
        });
    }
}
