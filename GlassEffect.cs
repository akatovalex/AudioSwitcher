using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace AudioSwitch;

// Use WPF per-pixel composition for the tray and pre-backdrop desktops.
// A system backdrop needs a regular desktop HWND with WindowChrome.
internal sealed class GlassEffect : IDisposable
{
    internal static bool PerPixelDesktop=>GlassPolicy.PerPixelDesktop(Environment.OSVersion.Version.Build);
    internal static bool CanBlur=>!PerPixelDesktop && !SystemParameters.HighContrast;
    private const int StyleIndex=-20,Layered=0x80000;
    [StructLayout(LayoutKind.Sequential)]
    private struct Insets { internal int Left,Right,Top,Bottom; }
    [DllImport("dwmapi.dll")] private static extern int DwmExtendFrameIntoClientArea(nint h,ref Insets frame);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint h,int key,ref int value,int size);
    [DllImport("user32.dll",EntryPoint="GetWindowLongW",SetLastError=true)] private static extern int ReadStyle(nint h,int index);
    [DllImport("user32.dll",EntryPoint="SetWindowLongW",SetLastError=true)] private static extern int WriteStyle(nint h,int index,int value);
    [DllImport("user32.dll",SetLastError=true)] private static extern bool SetLayeredWindowAttributes(nint hwnd,uint key,byte alpha,uint flags);
    [DllImport("user32.dll",SetLastError=true)] private static extern bool GetLayeredWindowAttributes(nint hwnd,out uint key,out byte alpha,out uint flags);
    private readonly Window _owner;
    private readonly Border _panel;
    private readonly nint _handle;
    private readonly bool _perPixel, _desktopTint;
    private bool _layered,_acrylic,_rendering,_disposed,_constant,_repairQueued,_writing;
    private bool _addedStyle,_savedAlpha;
    private byte _originalAlpha;
    private uint _originalKey,_originalFlags;
    private readonly HwndSource? _source;
    private double _from=1,_goal=1,_value=1,_rest;
    private long _start;
    private double _controlFrom=1,_controlGoal=1,_controlRest=1,_controlValue=1;
    private int _hold;
    private SolidColorBrush? _tint;
    private readonly bool _requestBlur;
    internal bool NativeBlur=>_acrylic;

    internal static void Update(ref GlassEffect? instance,Window w,Border panel,GlassOptions settings,bool savePower,bool hold)
    {
        if(!settings.Enabled || !w.IsVisible || w.WindowState==WindowState.Minimized ||
            SystemParameters.HighContrast || PresentationSource.FromVisual(w)==null)
        {
            instance?.Dispose();
            instance=null;
            return;
        }
        bool blur=!w.AllowsTransparency && !savePower && settings.Blur>0 && CanBlur;
        if(instance==null || instance._requestBlur!=blur)
        {
            instance?.Dispose();
            instance=new GlassEffect(w,panel,blur);
        }
        instance._hold=hold?1:0;
        instance._constant=settings.Constant;
        instance._controlRest=settings.Controls/100d;
        instance._rest=settings.Opacity/100d;
        if(ThemeManager.GetBrush("WindowBgBrush") is SolidColorBrush fill && instance._tint!=null)
        {
            instance._tint.Color=fill.Color;
            if(instance._acrylic)
            {
                int dark=fill.Color.R+fill.Color.G+fill.Color.B<384?1:0;
                DwmSetWindowAttribute(instance._handle,20,ref dark,4);
            }
        }
        instance.Evaluate();
        instance.RestoreSurface();
    }

    private GlassEffect(Window w,Border panel,bool blur)
    {
        _requestBlur=blur;
        _owner=w;
        _panel=panel;
        _perPixel=w.AllowsTransparency;
        _desktopTint=_perPixel && w is not TrayFlyoutWindow;
        _handle=new WindowInteropHelper(w).Handle;
        _source=PresentationSource.FromVisual(w) as HwndSource;
        if(blur)
        {
            int type=3;
            var frame=new Insets{Left=-1,Right=-1,Top=-1,Bottom=-1};
            if(DwmSetWindowAttribute(_handle,38,ref type,4)==0)
            {
                _acrylic=DwmExtendFrameIntoClientArea(_handle,ref frame)==0;
                if(!_acrylic) ResetBackdrop();
            }
        }
        if(_perPixel || _acrylic)
        {
            if(_acrylic)
            {
                _owner.Background=Brushes.Transparent;
                if(PresentationSource.FromVisual(w) is HwndSource {CompositionTarget:HwndTarget target})
                    target.BackgroundColor=Colors.Transparent;
            }
            _tint=new SolidColorBrush();
            if(_desktopTint)
            {
                // Paint once across the whole window. The resize margin must remain
                // hit-testable, and the inner border must not apply opacity twice.
                _owner.Background=_tint;
                _panel.Background=Brushes.Transparent;
                if(_source?.CompositionTarget is HwndTarget target)target.BackgroundColor=Colors.Transparent;
            }
            else _panel.Background=_tint;
        }
        else
        {
            _layered=true;
            _savedAlpha=(ReadStyle(_handle,StyleIndex)&Layered)!=0 &&
                GetLayeredWindowAttributes(_handle,out _originalKey,out _originalAlpha,out _originalFlags);
        }
        if(!_perPixel)_source?.AddHook(ObserveWindow);
        w.MouseEnter+=MouseChanged;
        w.MouseLeave+=MouseChanged;
        w.AddHandler(Mouse.GotMouseCaptureEvent,new MouseEventHandler(MouseChanged),true);
        w.AddHandler(Mouse.LostMouseCaptureEvent,new MouseEventHandler(MouseChanged),true);
    }

    // WindowChrome can rebuild the frame after a resize, display change or restore.
    // Verify alpha after that message has completed, outside the native callback.
    private nint ObserveWindow(nint hwnd,int msg,nint wParam,nint lParam,ref bool handled)
    {
        // With no blur on a regular HWND, HwndTarget would clear WS_EX_LAYERED
        // in WM_STYLECHANGING. Preserve only our alpha bit for the lifetime of
        // the active fade. Forward all other style and layout changes.
        if(!_disposed && _layered && msg==0x007C && unchecked((int)wParam)==StyleIndex && lParam!=0)
        {
            const int newStyleOffset=sizeof(int);
            int proposed=Marshal.ReadInt32(lParam,newStyleOffset);
            if(_writing || _addedStyle || _savedAlpha)
            {
                if((proposed&Layered)==0)Marshal.WriteInt32(lParam,newStyleOffset,proposed|Layered);
                handled=true;
            }
            return 0;
        }
        if(!_disposed && !_writing && !_repairQueued &&
            (msg==0x007D || msg==0x031E || msg==0x02E0 || msg==0x031A || msg==0x0018 ||
             msg==0x0047 && _layered && (ReadStyle(hwnd,StyleIndex)&Layered)==0))
        {
            _repairQueued=true;
            _owner.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,new Action(()=>{
                _repairQueued=false;
                RestoreSurface();
            }));
        }
        return 0;
    }

    private void RestoreSurface()
    {
        if(_disposed || _source==null || _source.IsDisposed)return;
        if(_acrylic)
        {
            if(_source.CompositionTarget is HwndTarget target)target.BackgroundColor=Colors.Transparent;
            int type=3;
            var glass=new Insets{Left=-1,Right=-1,Top=-1,Bottom=-1};
            DwmSetWindowAttribute(_handle,38,ref type,4);
            DwmExtendFrameIntoClientArea(_handle,ref glass);
        }
        if(_layered)ApplyWindowAlpha(GlassPolicy.Alpha(_value));
    }

    private void ApplyWindowAlpha(byte alpha)
    {
        if(_disposed || _writing)return;
        _writing=true;
        try
        {
            int styles=ReadStyle(_handle,StyleIndex);
            int readError=Marshal.GetLastPInvokeError();
            if(styles==0 && readError!=0)
            {
                ReportAlphaFailure("Read extended window style",readError);
                return;
            }
            if((styles&Layered)==0)
            {
                int previous=WriteStyle(_handle,StyleIndex,styles|Layered);
                int error=Marshal.GetLastPInvokeError();
                if(previous==0 && error!=0)
                {
                    ReportAlphaFailure("Enable layered window",error);
                    return;
                }
                if((ReadStyle(_handle,StyleIndex)&Layered)==0)
                {
                    ReportAlphaFailure("Window style did not retain layered opacity",Marshal.GetLastPInvokeError());
                    return;
                }
                _addedStyle=true;
            }
            if(!SetLayeredWindowAttributes(_handle,0,alpha,2))
                ReportAlphaFailure("Apply window opacity",Marshal.GetLastPInvokeError());
        }
        finally{_writing=false;}
    }
    private bool _reported;
    private void ReportAlphaFailure(string operation,int error)
    {
        if(_reported)return;
        _reported=true;
        if(error==0)Diagnostics.Log.Write(operation+" (no Windows error code)",new InvalidOperationException());
        else Diagnostics.Log.Write(operation,null,error);
    }

    internal bool AlphaIsApplied(double percent)
    {
        if(_disposed || _source==null || _source.IsDisposed)return false;
        if(_perPixel)
            return _source.CompositionTarget is HwndTarget {UsesPerPixelOpacity:true} target &&
                target.BackgroundColor.A==0 && _tint!=null && Math.Abs(_tint.Opacity-percent/100)<.001 &&
                (_desktopTint ? _owner.Background==_tint && _panel.Background==Brushes.Transparent : _panel.Background==_tint);
        return _layered && GetLayeredWindowAttributes(_handle,out _,out byte applied,out uint flags) &&
            (flags&2)!=0 && applied==GlassPolicy.Alpha(percent/100);
    }

    private void ResetBackdrop()
    {
        int dark=0;
        DwmSetWindowAttribute(_handle,20,ref dark,4);
        int none=1;
        DwmSetWindowAttribute(_handle,38,ref none,4);
        var empty=new Insets();
        DwmExtendFrameIntoClientArea(_handle,ref empty);
    }
    internal void Hold(bool busy) { _hold=busy?1:0; Evaluate(); }
    private void MouseChanged(object sender,MouseEventArgs e)=>Evaluate();
    private void Evaluate()
    {
        if(_disposed)return;
        var (target,controls)=GlassPolicy.Target(_constant,_hold!=0,_owner.IsMouseOver,
            _owner.IsMouseCaptureWithin,_rest,_controlRest,_layered);
        if(_goal==target && _controlGoal==controls)return;
        _controlFrom=_controlValue;
        _controlGoal=controls;
        _from=_value;
        _goal=target;
        _start=Stopwatch.GetTimestamp();
        if(!_rendering) { _rendering=true; CompositionTarget.Rendering+=Render; }
    }
    private void Render(object? sender,EventArgs args)
    {
        double t=Math.Min(1,Stopwatch.GetElapsedTime(_start).TotalMilliseconds/175);
        _value=_from+(_goal-_from)*t*t*(3-2*t);
        _controlValue=_controlFrom+(_controlGoal-_controlFrom)*t*t*(3-2*t);
        if(_panel.Child is {} content)content.Opacity=_controlValue;
        if(_tint!=null) _tint.Opacity=_value;
        else if(_layered)ApplyWindowAlpha(GlassPolicy.Alpha(_value));
        if(t>=1 || !_owner.IsVisible) Stop();
    }
    private void Stop()
    {
        if(!_rendering)return;
        CompositionTarget.Rendering-=Render;
        _rendering=false;
    }
    public void Dispose()
    {
        if(_disposed)return;
        _disposed=true;
        Stop();
        if(!_perPixel && _source is {IsDisposed:false})_source.RemoveHook(ObserveWindow);
        _owner.MouseEnter-=MouseChanged;
        _owner.MouseLeave-=MouseChanged;
        _owner.RemoveHandler(Mouse.GotMouseCaptureEvent,new MouseEventHandler(MouseChanged));
        _owner.RemoveHandler(Mouse.LostMouseCaptureEvent,new MouseEventHandler(MouseChanged));
        _panel.Child?.ClearValue(UIElement.OpacityProperty);
        if(_tint!=null)_panel.SetResourceReference(Border.BackgroundProperty,"WindowBgBrush");
        if(_desktopTint)_owner.SetResourceReference(Control.BackgroundProperty,"WindowBgBrush");
        if(_acrylic)
        {
            ResetBackdrop();
            _owner.SetResourceReference(Control.BackgroundProperty,"WindowBgBrush");
            if(PresentationSource.FromVisual(_owner) is HwndSource {CompositionTarget:HwndTarget target}
               && ThemeManager.GetBrush("WindowBgBrush") is SolidColorBrush fill) target.BackgroundColor=fill.Color;
        }
        if(_layered && _source is {IsDisposed:false} && (_savedAlpha || _addedStyle))
        {
            if(_savedAlpha)SetLayeredWindowAttributes(_handle,_originalKey,_originalAlpha,_originalFlags);
            else SetLayeredWindowAttributes(_handle,0,255,2);
            if(_addedStyle && !_savedAlpha)
                WriteStyle(_handle,StyleIndex,ReadStyle(_handle,StyleIndex)&~Layered);
        }
    }
}

public partial class MainWindow
{
    private GlassEffect? _glass;
    private Window? _openMenu;
    private bool _mainHeld=>_openMenu==this || (SettingsPopup.IsOpen && SettingsPopup.PlacementTarget==TopBarBorder);
    internal bool TrayHeld=>_openMenu==_trayFlyout && _trayFlyout!=null ||
        SettingsPopup.IsOpen && SettingsPopup.PlacementTarget!=TopBarBorder;
    private void ApplyGlass()
    {
        if(_isExplicitExit || MainCardBorder==null) return;
        GlassEffect.Update(ref _glass,this,MainCardBorder,_settings.Glass(Mode),_settings.ReduceLoad,_mainHeld);
        if(_miniActive) TopBarBorder.Background=Brushes.Transparent;
        _trayFlyout?.UpdateGlass();
    }
    internal void HoldMenu(Window owner,ContextMenu menu)
    {
        _openMenu=owner;
        RefreshHolds();
        menu.Closed+=(_,_)=>{ _openMenu=null; RefreshHolds(); };
    }
    private void RefreshHolds()
    {
        _glass?.Hold(_mainHeld);
        _trayFlyout?.HoldGlass(TrayHeld);
    }
}

public partial class TrayFlyoutWindow
{
    private GlassEffect? _glass;
    private TabLayout? _tabs;
    internal void HoldGlass(bool hold)=>_glass?.Hold(hold);
    internal void UpdateGlass()
    {
        var s=_controller.Settings;
        GlassEffect.Update(ref _glass,this,TrayFrame,s.Glass(_mode==TrayFlyoutMode.Mini?SurfaceMode.Mini:SurfaceMode.Tray),
            s.ReduceLoad,_controller.TrayHeld);
    }
}
