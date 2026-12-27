using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace AudioSwitch;

// The tray already has a per-pixel surface. Keep the normal HWND and its
// WindowChrome intact so the shell can still resize and arrange the main window.
internal sealed class GlassEffect : IDisposable
{
    internal static bool CanBlur=>OperatingSystem.IsWindowsVersionAtLeast(10,0,22621) && !SystemParameters.HighContrast;
    private const int StyleIndex=-20,Layered=0x80000;
    [StructLayout(LayoutKind.Sequential)]
    private struct Insets { internal int Left,Right,Top,Bottom; }
    [DllImport("dwmapi.dll")] private static extern int DwmExtendFrameIntoClientArea(nint h,ref Insets frame);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint h,int key,ref int value,int size);
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")] private static extern int ReadStyle(nint h,int index);
    [DllImport("user32.dll",EntryPoint="SetWindowLongW",SetLastError=true)] private static extern int WriteStyle(nint h,int index,int value);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(nint hwnd,uint key,byte alpha,uint flags);
    private readonly Window _owner;
    private readonly Border _panel;
    private readonly nint _handle;
    private readonly bool _tray;
    private bool _layered,_acrylic,_rendering,_disposed;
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
        instance._controlRest=settings.Controls/100d;
        instance._rest=(instance._layered?Math.Max(55,settings.Opacity):settings.Opacity)/100d;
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
    }

    private GlassEffect(Window w,Border panel,bool blur)
    {
        _requestBlur=blur;
        _owner=w;
        _panel=panel;
        _tray=w.AllowsTransparency;
        _handle=new WindowInteropHelper(w).Handle;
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
        if(_tray || _acrylic)
        {
            if(_acrylic)
            {
                _owner.Background=Brushes.Transparent;
                if(PresentationSource.FromVisual(w) is HwndSource {CompositionTarget:HwndTarget target})
                    target.BackgroundColor=Colors.Transparent;
            }
            _tint=new SolidColorBrush();
            _panel.Background=_tint;
        }
        else
        {
            int style=ReadStyle(_handle,StyleIndex);
            if((style&Layered)==0)
            {
                WriteStyle(_handle,StyleIndex,style|Layered);
                _layered=(ReadStyle(_handle,StyleIndex)&Layered)!=0;
                if(_layered && !SetLayeredWindowAttributes(_handle,0,255,2))
                {
                    WriteStyle(_handle,StyleIndex,style);
                    _layered=false;
                }
            }
        }
        w.MouseEnter+=MouseChanged;
        w.MouseLeave+=MouseChanged;
        w.AddHandler(Mouse.GotMouseCaptureEvent,new MouseEventHandler(MouseChanged),true);
        w.AddHandler(Mouse.LostMouseCaptureEvent,new MouseEventHandler(MouseChanged),true);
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
        double target=_hold!=0 || _owner.IsMouseOver || _owner.IsMouseCaptureWithin?1:_rest;
        double controls=_hold!=0 || _owner.IsMouseOver || _owner.IsMouseCaptureWithin?1:_controlRest;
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
        else if(_layered)
        {
            // The unblurred fallback has a readability floor for the complete HWND.
            byte alpha=(byte)Math.Round(255*_value);
            SetLayeredWindowAttributes(_handle,0,alpha,2);
        }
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
        _owner.MouseEnter-=MouseChanged;
        _owner.MouseLeave-=MouseChanged;
        _owner.RemoveHandler(Mouse.GotMouseCaptureEvent,new MouseEventHandler(MouseChanged));
        _owner.RemoveHandler(Mouse.LostMouseCaptureEvent,new MouseEventHandler(MouseChanged));
        _panel.Child?.ClearValue(UIElement.OpacityProperty);
        if(_tint!=null)_panel.SetResourceReference(Border.BackgroundProperty,"WindowBgBrush");
        if(_acrylic)
        {
            ResetBackdrop();
            _owner.SetResourceReference(Control.BackgroundProperty,"WindowBgBrush");
            if(PresentationSource.FromVisual(_owner) is HwndSource {CompositionTarget:HwndTarget target}
               && ThemeManager.GetBrush("WindowBgBrush") is SolidColorBrush fill) target.BackgroundColor=fill.Color;
        }
        if(_layered)
        {
            SetLayeredWindowAttributes(_handle,0,255,2);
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
        if(_miniActive)
        {
            TopBarBorder.Background=Brushes.Transparent;
            MasterCard.Background=Brushes.Transparent;
        }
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
