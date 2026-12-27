using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace AudioSwitch;

public sealed class TrayIconHost : IDisposable
{
    private const uint TrayIconId = 1001;
    private const uint WM_APP_TRAY = 0x8001;
    private const uint WM_QUIT = 0x0012;
    private const uint WM_SETTINGCHANGE = 0x001A;
    private const uint WM_DISPLAYCHANGE = 0x007E;
    private const uint WM_MOUSEMOVE = 0x0200;
    private const uint WM_LBUTTONDOWN = 0x0201;
    private const uint WM_LBUTTONUP = 0x0202;
    private const uint WM_LBUTTONDBLCLK = 0x0203;
    private const uint WM_RBUTTONUP = 0x0205;
    private const uint WM_MBUTTONUP = 0x0208;
    private const uint WM_MOUSEWHEEL = 0x020A;
    private const uint WM_DWMCOLORIZATIONCOLORCHANGED = 0x0320;

    private const uint NIM_ADD = 0x00000000;
    private const uint NIM_MODIFY = 0x00000001;
    private const uint NIM_DELETE = 0x00000002;
    private const uint NIM_SETVERSION = 0x00000004;
    private const uint NOTIFYICON_VERSION = 3;

    private const uint NIF_MESSAGE = 0x00000001;
    private const uint NIF_ICON = 0x00000002;
    private const uint NIF_TIP = 0x00000004;

    private const int WH_MOUSE_LL = 14;
    private const int BI_RGB = 0;

    private sealed class RectSnapshot(RECT rect)
    {
        public readonly RECT Value = rect;
    }

    private readonly Dispatcher _dispatcher;
    private readonly HwndSource _hwndSource;
    private readonly uint _taskbarCreatedMsg;
    private readonly LowLevelMouseProc _mouseHookProc;
    private readonly Thread _hookThread;
    private readonly ManualResetEventSlim _hookReady = new(false);

    private volatile RectSnapshot? _cachedIconRect;
    private IntPtr _hIcon;
    private IconKind _lastStyle;
    private int _lastIconVolume = -1;
    private bool _lastIconMuted;
    private Color _lastIconFillColor;
    private Color _lastIconOutlineColor;
    private bool _lastShowMicDot;
    private Color _lastMicDotColor;
    private uint _hookThreadId;
    private IntPtr _mouseHookHandle;
    private bool _suppressDoubleClickUp;
    private long _lastRectRefreshTick;
    private string _currentTip = "AudioSwitch";
    private volatile bool _disposed;
    private bool _iconRegistered;
    private long _lastRegistrationAttempt;

    public event Action? LeftClick;
    public event Action? RightClick;
    public event Action? MiddleClick;

    public event Action<int>? WheelSteps;
    public event Action? SystemThemeOrWallpaperChanged;
    public event Action? ExplorerRestarted;

    internal TrayIconHost(Dispatcher dispatcher, IconKind kind)
    {
        _dispatcher = dispatcher;
        _taskbarCreatedMsg = RegisterWindowMessage("TaskbarCreated");

        var parameters = new HwndSourceParameters("AudioSwitchTrayHost")
        {
            Width = 0,
            Height = 0,
            PositionX = 0,
            PositionY = 0,
            WindowStyle = 0
        };

        _hwndSource = new HwndSource(parameters);
        _hwndSource.AddHook(WndProc);

        Color outline = ResolveTaskbarOutlineColor();
        _hIcon = CreateHIcon(kind, 32, 0, true, IconAssets.GetAccentColor(), outline, false, IconAssets.GetMicColor());
        AddIcon();
        RefreshCachedIconRect(force: true);

        _mouseHookProc = MouseHookCallback;
        _hookThread = new Thread(HookThreadLoop)
        {
            IsBackground = true,
            Priority = ThreadPriority.AboveNormal,
            Name = "TrayWheelHookThread"
        };
        _hookThread.Start();
        _hookReady.Wait(500);
    }

    internal void UpdateState(
        IconKind kind,
        string tooltip,
        int volumePercent,
        bool isMuted,
        Color accentColor,
        bool showMicDot,
        Color micDotColor,
        Color outlineColor)
    {
        if (_disposed) return;

        string trimmedTip = tooltip.Length > 127 ? tooltip[..127] : tooltip;
        bool tipChanged = !string.Equals(_currentTip, trimmedTip, StringComparison.Ordinal);

        int clamped = Math.Clamp(volumePercent, 0, 100);
        bool effMuted = isMuted || clamped <= 0;
        if(kind==IconKind.Tree)clamped=10*IconPixels.TreeStage(clamped,effMuted);

        bool iconChanged = _lastStyle != kind || _lastIconVolume != clamped
                           || _lastIconMuted != effMuted
                           || _lastIconFillColor != accentColor
                           || _lastIconOutlineColor != outlineColor
                           || _lastShowMicDot != showMicDot
                           || (showMicDot && _lastMicDotColor != micDotColor);

        if (!tipChanged && !iconChanged && _iconRegistered)
            return;

        IntPtr oldIcon = IntPtr.Zero;
        uint flags = NIF_TIP;

        if (tipChanged)
            _currentTip = trimmedTip;

        if (iconChanged)
        {
            IntPtr nextIcon = CreateHIcon(kind, 32, clamped, effMuted, accentColor, outlineColor, showMicDot, micDotColor);
            if (nextIcon != IntPtr.Zero)
            {
                oldIcon = _hIcon;
                _hIcon = nextIcon;
                _lastStyle = kind;
                _lastIconVolume = clamped;
                _lastIconMuted = effMuted;
                _lastIconFillColor = accentColor;
                _lastIconOutlineColor = outlineColor;
                _lastShowMicDot = showMicDot;
                _lastMicDotColor = micDotColor;
                flags |= NIF_ICON;
            }
        }

        var data = CreateBaseNotifyData();
        data.uFlags = flags;
        data.hIcon = _hIcon;
        data.szTip = _currentTip;
        if (_iconRegistered && !Shell_NotifyIcon(NIM_MODIFY, ref data))
            _iconRegistered = false;
        if (!_iconRegistered && Environment.TickCount64 - _lastRegistrationAttempt >= 1000)
            AddIcon();

        if (oldIcon != IntPtr.Zero)
            DestroyIcon(oldIcon);
    }

    public bool TryGetIconScreenRect(out RECT rect)
    {
        var id = new NOTIFYICONIDENTIFIER
        {
            cbSize = (uint)Marshal.SizeOf<NOTIFYICONIDENTIFIER>(),
            hWnd = _hwndSource.Handle,
            uID = TrayIconId,
            guidItem = Guid.Empty
        };

        if (Shell_NotifyIconGetRect(ref id, out rect) == 0
            && rect.Right > rect.Left
            && rect.Bottom > rect.Top)
        {
            _cachedIconRect = new RectSnapshot(rect);
            _lastRectRefreshTick = Environment.TickCount64;
            return true;
        }

        _cachedIconRect = null;

        rect = default;
        return false;
    }

    internal static Color ResolveTaskbarOutlineColor()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", writable: false);
            if (key?.GetValue("SystemUsesLightTheme") is int val && val != 0)
                return Color.FromRgb(0x18, 0x18, 0x1B);
        }
        catch { }

        return Colors.White;
    }

    private void RefreshCachedIconRect(bool force)
    {
        if (_disposed) return;
        long now = Environment.TickCount64;
        if (!force && now - _lastRectRefreshTick < 300)
            return;

        TryGetIconScreenRect(out _);
    }

    private void AddIcon()
    {
        var data = CreateBaseNotifyData();
        data.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP;
        data.uCallbackMessage = WM_APP_TRAY;
        data.hIcon = _hIcon;
        data.szTip = _currentTip;
        _lastRegistrationAttempt = Environment.TickCount64;
        _iconRegistered = Shell_NotifyIcon(NIM_ADD, ref data);
        if (!_iconRegistered) return;

        data.uFlags = 0;
        data.uTimeoutOrVersion = NOTIFYICON_VERSION;
        Shell_NotifyIcon(NIM_SETVERSION, ref data);
    }

    private NOTIFYICONDATA CreateBaseNotifyData() => new()
    {
        cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
        hWnd = _hwndSource.Handle,
        uID = TrayIconId
    };

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        uint uMsg = (uint)msg;

        if (_taskbarCreatedMsg != 0 && uMsg == _taskbarCreatedMsg)
        {
            _iconRegistered = false;
            AddIcon();
            RefreshCachedIconRect(force: true);
            ExplorerRestarted?.Invoke();
            handled = true;
            return IntPtr.Zero;
        }

        if (uMsg == WM_DISPLAYCHANGE)
        {
            RefreshCachedIconRect(force: true);
            return IntPtr.Zero;
        }

        if (uMsg == WM_DWMCOLORIZATIONCOLORCHANGED || uMsg == WM_SETTINGCHANGE)
        {
            SystemThemeOrWallpaperChanged?.Invoke();
            return IntPtr.Zero;
        }

        if (uMsg == WM_APP_TRAY)
        {
            uint mouseMsg = (uint)(lParam.ToInt64() & 0xFFFF);
            switch (mouseMsg)
            {
                case WM_MOUSEMOVE:
                    RefreshCachedIconRect(force: false);
                    handled = true;
                    break;

                case WM_LBUTTONDOWN:
                    _suppressDoubleClickUp = false;
                    handled = true;
                    break;

                case WM_LBUTTONDBLCLK:
                    _suppressDoubleClickUp = true;
                    // Do not turn a double click into two toggles.
                    handled = true;
                    break;

                case WM_LBUTTONUP:
                    if (!_suppressDoubleClickUp)
                        LeftClick?.Invoke();
                    _suppressDoubleClickUp = false;
                    handled = true;
                    break;

                case WM_RBUTTONUP:
                    RightClick?.Invoke();
                    handled = true;
                    break;

                case WM_MBUTTONUP:
                    MiddleClick?.Invoke();
                    handled = true;
                    break;
            }
        }

        return IntPtr.Zero;
    }

    private void HookThreadLoop()
    {
        PeekMessage(out _, IntPtr.Zero, 0, 0, 0);
        _hookThreadId = GetCurrentThreadId();
        using (var proc = Process.GetCurrentProcess())
        using (var mod = proc.MainModule)
        {
            IntPtr hMod = mod != null ? GetModuleHandle(mod.ModuleName) : IntPtr.Zero;
            _mouseHookHandle = SetWindowsHookEx(WH_MOUSE_LL, _mouseHookProc, hMod, 0);
        }

        _hookReady.Set();

        if (_mouseHookHandle == IntPtr.Zero)
            return;

        try
        {
            while (!_disposed && GetMessage(out MSG msg, IntPtr.Zero, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }
        }
        finally
        {
            UnhookWindowsHookEx(_mouseHookHandle);
            _mouseHookHandle = IntPtr.Zero;
        }
    }

    private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (!_disposed && nCode >= 0 && (uint)wParam.ToInt64() == WM_MOUSEWHEEL)
        {
            var snap = _cachedIconRect;
            if (snap != null)
            {
                var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                if ((info.flags & 1u) != 0) return CallNextHookEx(_mouseHookHandle, nCode, wParam, lParam);
                RECT rect = snap.Value;
                if (info.pt.X >= rect.Left && info.pt.X <= rect.Right
                    && info.pt.Y >= rect.Top && info.pt.Y <= rect.Bottom)
                {
                    short delta = (short)((info.mouseData >> 16) & 0xFFFF);
                    if (delta != 0)
                    {
                        int steps = delta / 120;
                        if (steps == 0) steps = delta > 0 ? 1 : -1;
                        _dispatcher.BeginInvoke(DispatcherPriority.Input, () => WheelSteps?.Invoke(steps));
                        return (IntPtr)1;
                    }
                }
            }
        }

        return CallNextHookEx(_mouseHookHandle, nCode, wParam, lParam);
    }

    private static IntPtr CreateHIcon(
        IconKind kind,
        int size,
        int volumePercent,
        bool isMuted,
        Color fillColor,
        Color outlineColor,
        bool showMicDot,
        Color micDotColor)
    {
        byte[] pixels = AppIcons.Pixels(kind, size, volumePercent, isMuted,
            fillColor, outlineColor, showMicDot, micDotColor);

        var bmi = new BITMAPINFOHEADER
        {
            biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
            biWidth = size,
            biHeight = -size,
            biPlanes = 1,
            biBitCount = 32,
            biCompression = BI_RGB
        };

        IntPtr hbmColor = CreateDIBSection(IntPtr.Zero, ref bmi, 0, out IntPtr bitsPtr, IntPtr.Zero, 0);
        if (hbmColor == IntPtr.Zero || bitsPtr == IntPtr.Zero)
        {
            if (hbmColor != IntPtr.Zero) DeleteObject(hbmColor);
            return IntPtr.Zero;
        }

        IntPtr hbmMask = IntPtr.Zero;
        try
        {
            Marshal.Copy(pixels, 0, bitsPtr, pixels.Length);
            hbmMask = CreateBitmap(size, size, 1, 1, IntPtr.Zero);

            if (hbmMask == IntPtr.Zero) return IntPtr.Zero;
            var iconInfo = new ICONINFO
            {
                fIcon = true,
                hbmColor = hbmColor,
                hbmMask = hbmMask
            };
            return CreateIconIndirect(ref iconInfo);
        }
        finally
        {
            if (hbmMask != IntPtr.Zero) DeleteObject(hbmMask);
            DeleteObject(hbmColor);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_hookThreadId != 0)
        {
            PostThreadMessage(_hookThreadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
            _hookThread.Join(500);
        }

        if (!_hookThread.IsAlive) _hookReady.Dispose();

        var data = CreateBaseNotifyData();
        Shell_NotifyIcon(NIM_DELETE, ref data);

        if (_hIcon != IntPtr.Zero)
        {
            DestroyIcon(_hIcon);
            _hIcon = IntPtr.Zero;
        }

        _hwndSource.RemoveHook(WndProc);
        _hwndSource.Dispose();
    }

    #region Win32 Interop

    private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public POINT pt;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public POINT pt;
        public uint mouseData;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NOTIFYICONIDENTIFIER
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public Guid guidItem;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO
    {
        [MarshalAs(UnmanagedType.Bool)] public bool fIcon;
        public int xHotspot;
        public int yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIcon(uint dwMessage, ref NOTIFYICONDATA lpData);

    [DllImport("shell32.dll")]
    private static extern int Shell_NotifyIconGetRect(ref NOTIFYICONIDENTIFIER identifier, out RECT iconLocation);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string lpString);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool PeekMessage(out MSG msg, IntPtr hwnd, uint min, uint max, uint remove);

    [DllImport("user32.dll")]
    private static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref MSG lpMsg);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PostThreadMessage(uint idThread, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER pbmi, uint iUsage, out IntPtr ppvBits, IntPtr hSection, uint dwOffset);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateBitmap(int nWidth, int nHeight, uint cPlanes, uint cBitsPerPel, IntPtr lpvBits);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr CreateIconIndirect(ref ICONINFO piconinfo);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    #endregion
}
