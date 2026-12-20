using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace AudioSwitch;

// Physical coordinates throughout. WPF handles system DPI. The only extra
// LayoutTransform is the chosen application zoom.
internal sealed record DisplayInfo(string Id,string Key,int Left,int Top,int Width,int Height)
{
    private static readonly Dictionary<nint,DisplayInfo> Cache = new();
    internal static void Clear() => Cache.Clear();
    internal static DisplayInfo For(Window window) => Read(MonitorFromWindow(new WindowInteropHelper(window).Handle,2));
    internal static DisplayInfo At(int x,int y) => Read(MonitorFromPoint(new Pt(x,y),2));
    internal static DisplayInfo Cursor()
    {
        GetCursorPos(out var p);
        return At(p.X,p.Y);
    }
    internal static DisplayInfo Find(string? id,DisplayInfo nearest)
    {
        if (string.IsNullOrEmpty(id) || nearest.Id==id) return nearest;
        DisplayInfo? match=null;
        EnumDisplayMonitors(0,0,(m,_,_,_)=>{
            var item=Read(m);
            if (item.Id!=id) return true;
            match=item;
            return false;
        },0);
        return match ?? nearest;
    }

    private static DisplayInfo Read(nint monitor)
    {
        if (Cache.TryGetValue(monitor,out var found)) return found;
        var m = new Info { Size = Marshal.SizeOf<Info>() };
        if (monitor==0 || !GetMonitorInfoW(monitor,ref m))
            return new("","",0,0,(int)SystemParameters.WorkArea.Width,(int)SystemParameters.WorkArea.Height);
        var device=new Device { Size=Marshal.SizeOf<Device>() };
        string id=m.Name;
        if (EnumDisplayDevicesW(m.Name,0,ref device,1) && !string.IsNullOrEmpty(device.Id)) id=device.Id;
        if (GetDpiForMonitor(monitor,0,out uint dpi,out _)!=0) dpi=96;
        string key=$"{id}|{m.R-m.L}x{m.B-m.T}@{dpi}";
        return Cache[monitor]=new(id,key,m.WL,m.WT,m.WR-m.WL,m.WB-m.WT);
    }

    [StructLayout(LayoutKind.Sequential)] private readonly struct Pt(int x,int y) { public readonly int X=x,Y=y; }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    private struct Info
    {
        public int Size,L,T,R,B,WL,WT,WR,WB,Flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string Name;
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    private struct Device
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Description;
        public int Flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Key;
    }
    private delegate bool Visitor(nint monitor,nint dc,nint rect,nint data);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(nint dc,nint clip,Visitor callback,nint data);
    [DllImport("user32.dll",ExactSpelling=true)] private static extern bool GetMonitorInfoW(nint monitor, ref Info info);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)] private static extern bool EnumDisplayDevicesW(string name,uint n,ref Device info,uint flags);
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint hwnd,int flags);
    [DllImport("user32.dll")] private static extern nint MonitorFromPoint(Pt point,int flags);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Pt p);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(nint h,int type,out uint x,out uint y);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint h,int name,ref int value,int size);
    public static void Round(Window window)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10,0,22000)) return;
        int preference=2;
        DwmSetWindowAttribute(new WindowInteropHelper(window).Handle,33,ref preference,4);
    }
}
