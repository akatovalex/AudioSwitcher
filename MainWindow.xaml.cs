using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace AudioSwitch;

public partial class MainWindow : Window
{
    private const double BaseInnerWidth = 376.0;
    private const double OuterBorderMargin = 8.0;
    private const double SettingsPopupBaseWidth = 276.0;
    private const double MinUiScale = 0.8;
    private const double MaxUiScale = 1.8;
    private const string DeviceDragFormat = "AudioSwitch.MainDeviceId";
    private const string AppDragFormat = "AudioSwitch.MainAppKey";

    private readonly AppSettings _settings;
    private readonly ObservableCollection<AppSessionVm> _appSessions = new();
    private readonly ObservableCollection<AppSessionVm> _hiddenAppSessions = new();
    private readonly Dictionary<uint, float> _peakBuffer = new(16);
    private readonly DispatcherTimer _mixerTimer;
    private readonly DispatcherTimer _meterTimer;
    private readonly DispatcherTimer _audioChangeDebounceTimer;
    private readonly DispatcherTimer _themeRefreshDebounceTimer;
    private readonly DispatcherTimer _idleTrimTimer;

    private AudioManager? _audioManager;
    private TrayIconHost? _trayIconHost;
    private TrayFlyoutWindow? _trayFlyout;
    private Action? _devicesChangedHandler;
    private bool _invalidateDevices;
    private bool _powerEventsSubscribed;
    internal bool VolumeBusy => (Mouse.Captured is VolumeSlider slider && slider != ScaleSlider) || _audioManager?.IsWritingVolume == true;
    private EDataFlow _currentDeviceFlow = EDataFlow.eRender;

    private bool _isUpdatingUi;
    private bool _masterMuted;
    private bool? _lastLoudness;
    private int _masterPercent;
    private string? _masterDeviceId;
    private string _masterDeviceTitle = "-";
    private double _masterPeak;
    private bool _micHasDevice;
    private bool _micMuted;
    private int _micPercent;
    private string? _micDeviceId;
    private string _micDeviceTitle = string.Empty;
    private double _micPeak;
    private bool _manualHeightOverride;
    private bool _applyingScale;
    private bool _externalPlacement;
    private bool _fittingWindow;
    private const double MiniInnerWidth = 248;
    private double PreferredWidth => Math.Round((_miniActive ? MiniInnerWidth : BaseInnerWidth) * _uiScale + OuterBorderMargin);
    private double? _tabBottom;
    private bool _isExplicitExit;
    private bool _runtimeInitialized;
    private bool _pendingPopupScaleUpdate;
    private bool _isDraggingItem;
    private Point _dragStartPoint;
    private AudioDeviceInfo? _dragDevice;
    private AppSessionVm? _dragApp;
    private double _uiScale = 1.0;
    private double _popupScale = 1.0;
    private DateTime _settingsPopupClosedAt = DateTime.MinValue;

    public AudioManager? AudioManagerInstance => _audioManager;
    public AppSettings Settings => _settings;

    public MainWindow(AppSettings settings)
    {
        _settings = settings;
        _isUpdatingUi = true;
        InitializeComponent();
        var version = typeof(MainWindow).Assembly.GetName().Version;
        AppVersionText.Text = version is null
            ? "AudioSwitch"
            : $"AudioSwitch v{version.ToString(version.Revision > 0 ? 4 : 3)}";
        // A detached Popup can also open from the tray before the main HWND exists.
        if (SettingsPopup.Parent is Panel host) host.Children.Remove(SettingsPopup);
        Icon = AppIcons.Image(SelectedIcon, TrayIconHost.ResolveTaskbarOutlineColor());
        Topmost = _settings.AlwaysOnTop;

        AppsList.ItemsSource = _appSessions;
        MainHiddenAppsList.ItemsSource = _hiddenAppSessions;
        ApplyTabSelection(_settings.LastTab);
        SyncSettingsControls();

        double initialScale = Math.Clamp(_settings.UiScale, MinUiScale, MaxUiScale);
        ScaleSlider.Value = Math.Round(initialScale * 100);
        ApplyUiScale(initialScale, clampToMonitor: false);
        _popupScale = _uiScale;
        SettingsPopupScaleTransform.ScaleX = _popupScale;
        SettingsPopupScaleTransform.ScaleY = _popupScale;
        _isUpdatingUi = false;

        _mixerTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(850) };
        _mixerTimer.Tick += (_, _) =>
        {
            if (IsVisible && WindowState != WindowState.Minimized && Mouse.LeftButton != MouseButtonState.Pressed)
                RefreshMixer();
        };

        _meterTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(75) };
        _meterTimer.Tick += (_, _) => UpdateMeters();

        _audioChangeDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
        _audioChangeDebounceTimer.Tick += (_, _) =>
        {
            _audioChangeDebounceTimer.Stop();
            ProcessDebouncedSystemAudioChange();
        };

        _themeRefreshDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        _themeRefreshDebounceTimer.Tick += (_, _) =>
        {
            _themeRefreshDebounceTimer.Stop();
            ThemeManager.RefreshIfSystemDriven();
            UpdateTrayVisuals();
        };

        _idleTrimTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2500) };
        _idleTrimTimer.Tick += (_, _) =>
        {
            _idleTrimTimer.Stop();
            PerformIdleMemoryTrim();
        };
    }

    #region Runtime Initialization, Tray, Memory Trimming & Single-Instance Activation

    public void InitializeRuntime()
    {
        if (_runtimeInitialized) return;
        _runtimeInitialized = true;

        _audioManager = new AudioManager();
        _devicesChangedHandler = () => Dispatcher.BeginInvoke(() =>
        {
            if (_isExplicitExit) return;
            _invalidateDevices = true;
            ScheduleSystemAudioRefresh();
        });
        _audioManager.DevicesChanged += _devicesChangedHandler;

        ThemeManager.ThemeChanged += OnThemeChanged;
        Loc.Instance.LanguageChanged += OnLanguageChanged;
        Microsoft.Win32.SystemEvents.PowerModeChanged += OnPowerModeChanged;
        _powerEventsSubscribed = true;


        _trayFlyout = new TrayFlyoutWindow(this);
        _trayIconHost = new TrayIconHost(Dispatcher, SelectedIcon);
        _trayIconHost.LeftClick += OnTrayLeftClick;
        _trayIconHost.RightClick += OnTrayRightClick;
        _trayIconHost.MiddleClick += ShowMainWindow;
        _trayIconHost.DoubleClick += OnTrayDoubleClick;
        _trayIconHost.WheelSteps += OnTrayWheelSteps;
        _trayIconHost.SystemThemeOrWallpaperChanged += OnSystemThemeOrWallpaperChanged;
        _trayIconHost.ExplorerRestarted += OnExplorerRestarted;

        UpdateTrayVisuals();
        RefreshJumpList();
    }

    private void OnPowerModeChanged(object sender, Microsoft.Win32.PowerModeChangedEventArgs e)
    {
        if (e.Mode != Microsoft.Win32.PowerModes.Resume || Dispatcher.HasShutdownStarted) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (_isExplicitExit) return;
            CancelMedia();
            _invalidateDevices = true;
            ScheduleSystemAudioRefresh();
        });
    }

    private void RefreshJumpList()
    {
        if (_audioManager != null && !_isExplicitExit)
            DeviceJumpList.Apply(_audioManager.GetActiveRenderDevices(_settings.RenderOrder));
    }

    internal void SelectJumpOutput(string id)
    {
        if (_isExplicitExit || _audioManager == null) return;
        if (_audioManager.GetActiveRenderDevices(_settings.RenderOrder).Any(d => string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase)))
            HandleSelectDefaultDevice(id);
    }

    public void ShowMainWindow()
    {
        if (_isExplicitExit) return;
        _idleTrimTimer.Stop();
        _trayFlyout?.HideFlyout();

        if (!IsVisible)
            Show();

        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;

        Topmost = _settings.AlwaysOnTop;
        Activate();
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
            SetForegroundWindow(hwnd);

        RefreshCurrentView();
        UpdateMainTimers();
    }

    public void ScheduleIdleMemoryTrim()
    {
        if (_isExplicitExit) return;
        bool mainIdle = !IsVisible || WindowState == WindowState.Minimized;
        bool flyoutIdle = _trayFlyout == null || !_trayFlyout.IsVisible;
        if (!mainIdle || !flyoutIdle)
            return;

        if (!_idleTrimTimer.IsEnabled) _idleTrimTimer.Start();
    }

    public void OnTrayFlyoutHidden()
    {
        if (_isExplicitExit) return;
        if (!IsVisible || WindowState == WindowState.Minimized)
        {
            _audioManager?.ReleaseMeterCache();
            ScheduleIdleMemoryTrim();
        }
    }

    private void PerformIdleMemoryTrim()
    {
        if (_isExplicitExit) return;
        if (IsVisible && WindowState != WindowState.Minimized) return;
        if (_trayFlyout?.IsVisible == true) return;

        _audioManager?.ClearTransientCaches();
    }

    public void HandleExitApplication()
    {
        if (_isExplicitExit) return;
        _isExplicitExit = true;
        SettingsPopup.IsOpen = false;
        if (Mouse.Captured is VolumeSlider slider) slider.ReleaseMouseCapture();

        CancelMedia();
        _windowIconCache.Clear();
        _mixerTimer.Stop();
        _meterTimer.Stop();
        _audioChangeDebounceTimer.Stop();
        _themeRefreshDebounceTimer.Stop();
        _idleTrimTimer.Stop();

        SaveWindowPosition();
        SettingsStore.Save(_settings);

        ThemeManager.ThemeChanged -= OnThemeChanged;
        Loc.Instance.LanguageChanged -= OnLanguageChanged;
        if (_powerEventsSubscribed)
        {
            Microsoft.Win32.SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            _powerEventsSubscribed = false;
        }

        if (_trayFlyout != null)
        {
            _trayFlyout.HideFlyout();
            _trayFlyout.Close();
            _trayFlyout = null;
        }

        if (_trayIconHost != null)
        {
            _trayIconHost.LeftClick -= OnTrayLeftClick;
            _trayIconHost.RightClick -= OnTrayRightClick;
            _trayIconHost.MiddleClick -= ShowMainWindow;
            _trayIconHost.DoubleClick -= OnTrayDoubleClick;
            _trayIconHost.WheelSteps -= OnTrayWheelSteps;
            _trayIconHost.SystemThemeOrWallpaperChanged -= OnSystemThemeOrWallpaperChanged;
            _trayIconHost.ExplorerRestarted -= OnExplorerRestarted;
            _trayIconHost.Dispose();
            _trayIconHost = null;
        }

        if (_audioManager != null)
        {
            if (_devicesChangedHandler != null)
                _audioManager.DevicesChanged -= _devicesChangedHandler;
            _audioManager.Dispose();
            _audioManager = null;
        }

        if (IsVisible)
            Close();

        Application.Current.Shutdown();
    }

    private void OnTrayLeftClick() => ToggleTrayFlyout(TrayFlyoutMode.Mixer);
    private void OnTrayDoubleClick()
    {
        if (!_settings.DoubleClickTray || _isExplicitExit || _trayFlyout == null || _trayIconHost == null) return;
        if (_trayFlyout.IsVisible && _trayFlyout.LastMode == TrayFlyoutMode.Mixer) return;
        _idleTrimTimer.Stop();
        TrayIconHost.RECT? rect = _trayIconHost.TryGetIconScreenRect(out var r) ? r : null;
        _trayFlyout.OpenFlyout(TrayFlyoutMode.Mixer, _uiScale, rect);
    }

    private void OnTrayRightClick() => ToggleTrayFlyout(TrayFlyoutMode.Audio);

    private void ToggleTrayFlyout(TrayFlyoutMode mode)
    {
        if (_trayFlyout == null || _trayIconHost == null) return;

        bool justClosedSameMode = !_trayFlyout.IsVisible
                                  && _trayFlyout.LastMode == mode
                                  && (DateTime.UtcNow - _trayFlyout.LastDeactivatedAt).TotalMilliseconds < 240;
        if (justClosedSameMode)
            return;

        if (_trayFlyout.IsVisible && _trayFlyout.LastMode == mode)
        {
            _trayFlyout.HideFlyout();
            return;
        }

        _idleTrimTimer.Stop();
        TrayIconHost.RECT? rect = _trayIconHost.TryGetIconScreenRect(out var r) ? r : null;
        _trayFlyout.OpenFlyout(mode, _uiScale, rect);
    }

    private void OnTrayWheelSteps(int steps)
    {
        if (_audioManager == null) return;

        _audioManager.AdjustMasterVolume(steps * 2);
        NotifyExternalAudioChange();

        if (_trayFlyout?.IsVisible == true)
            _trayFlyout.RefreshContent(reposition: false);
    }

    private void OnExplorerRestarted()
    {
        if (_isExplicitExit) return;
        _windowIconState = null;
        _taskbarInk = null;
        _invalidateDevices = true;
        ScheduleSystemAudioRefresh();
    }

    private void OnSystemThemeOrWallpaperChanged()
    {
        if (_isExplicitExit) return;
        _taskbarInk = null;
        _themeRefreshDebounceTimer.Stop();
        _themeRefreshDebounceTimer.Start();
    }

    internal void ScheduleSystemAudioRefresh()
    {
        if (_isExplicitExit) return;
        // Coalesce bursts without starving refresh during continuous notifications.
        if (!_audioChangeDebounceTimer.IsEnabled) _audioChangeDebounceTimer.Start();
    }

    private void ProcessDebouncedSystemAudioChange()
    {
        if (_isExplicitExit) return;
        if (VolumeBusy) { ScheduleSystemAudioRefresh(); return; }
        if (_invalidateDevices)
        {
            _invalidateDevices = false;
            _audioManager?.InvalidateDeviceCache();
            RefreshJumpList();
        }
        if (IsVisible && WindowState != WindowState.Minimized)
            RefreshCurrentView();
        else
            UpdateTrayVisuals();

        if (_trayFlyout?.IsVisible == true)
            _trayFlyout.RefreshContent(reposition: false);
    }

    public void NotifyExternalAudioChange()
    {
        if (_isExplicitExit) return;
        if (VolumeBusy) { ScheduleSystemAudioRefresh(); return; }
        if (IsVisible && WindowState != WindowState.Minimized)
            RefreshMixer();
        else
            UpdateTrayVisuals();
    }

    private void UpdateTrayVisuals()
    {
        if (_audioManager == null || _trayIconHost == null) return;

        var master = _audioManager.GetMasterVolume(includeLoudness: false);
        _masterMuted = master.IsMuted;
        _masterPercent = master.VolumePercent;
        _masterDeviceId = master.HasDevice ? master.DeviceId : null;
        _masterDeviceTitle = master.DeviceTitle;

        var mic = _audioManager.GetDefaultCaptureVolume();
        _micHasDevice = mic.HasDevice;
        _micMuted = mic.IsMuted;
        _micPercent = mic.VolumePercent;
        _micDeviceId = mic.HasDevice ? mic.DeviceId : null;
        _micDeviceTitle = mic.HasDevice ? mic.DeviceTitle : string.Empty;

        UpdateTrayVisualsFromCached();
    }

    private (IconKind Kind, int Volume, bool Mute, bool Mic, Color Accent, Color Dot, Color Ink)? _windowIconState;
    private Color? _taskbarInk;
    private readonly Dictionary<(IconKind Kind, int Volume, bool Mute, bool Mic, Color Accent, Color Dot, Color Ink), ImageSource> _windowIconCache = new();
    private IconKind SelectedIcon => IconPixels.Parse(_settings.IconStyle);

    private void UpdateTrayVisualsFromCached()
    {
        if (_trayIconHost == null) return;

        bool showMicDot = _micHasDevice && !_micMuted && _micPercent > 0;
        string tooltip = Loc.Instance.FormatTrayTooltip(
            _masterPercent,
            _masterMuted,
            _masterDeviceTitle,
            _micHasDevice,
            _micDeviceTitle,
            _micPercent,
            _micMuted);

        var kind = SelectedIcon;
        Color accent = IconAssets.GetAccentColor(), dot = IconAssets.GetMicColor();
        Color ink = _taskbarInk ??= TrayIconHost.ResolveTaskbarOutlineColor();
        bool silent = _masterMuted || _masterPercent <= 0;
        var state = (kind, IconPixels.TaskbarVolume(_masterPercent, silent), silent, showMicDot,
            Accent: accent, Dot: showMicDot ? dot : Colors.Transparent, Ink: ink);
        if (_windowIconState != state)
        {
            if (!_windowIconCache.TryGetValue(state, out var image))
            {
                image = AppIcons.Image(kind, state.Ink, 48, state.Item2, silent, showMicDot);
                if (_windowIconCache.Count >= 48) _windowIconCache.Clear();
                _windowIconCache.Add(state, image);
            }
            Icon = image;
            _windowIconState = state;
        }
        _trayIconHost.UpdateState(
            kind,
            tooltip,
            _masterPercent,
            _masterMuted,
            state.Accent,
            showMicDot,
            dot,
            state.Ink);
    }

    #endregion

    #region Lifecycle, Timers, Position, Scaling & Auto-Height

    private void Window_SourceInitialized(object? sender, EventArgs e)
    {
        if (PresentationSource.FromVisual(this) is HwndSource source)
            source.AddHook(WorkAreaHook);
        if (_settings.WindowX is not int x || _settings.WindowY is not int y)
            return;

        // Stored coordinates are physical pixels, including negative monitor origins.
        // Use a bounded probe to avoid overflow from malformed legacy settings.
        if (x == int.MaxValue || y == int.MaxValue) return;
        var probe = new RECT { Left = x, Top = y, Right = x + 1, Bottom = y + 1 };
        IntPtr monitor = MonitorFromRect(ref probe, MONITOR_DEFAULTTONEAREST);
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info) &&
            GetWindowRect(hwnd, out var bounds))
        {
            int left = LayoutOrder.ClampOrigin(x, bounds.Right - bounds.Left, info.rcWork.Left, info.rcWork.Right);
            int top = LayoutOrder.ClampOrigin(y, bounds.Bottom - bounds.Top, info.rcWork.Top, info.rcWork.Bottom);
            SetWindowPos(hwnd, IntPtr.Zero, left, top, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
        }
    }

    private IntPtr WorkAreaHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_GETMINMAXINFO = 0x0024;
        if (msg != WM_GETMINMAXINFO || lParam == IntPtr.Zero) return IntPtr.Zero;
        var monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info)) return IntPtr.Zero;
        var bounds = Marshal.PtrToStructure<MINMAXINFO>(lParam);
        bounds.MaxPosition = new POINT { X = info.rcWork.Left - info.rcMonitor.Left, Y = info.rcWork.Top - info.rcMonitor.Top };
        bounds.MaxSize = new POINT { X = info.rcWork.Right - info.rcWork.Left, Y = info.rcWork.Bottom - info.rcWork.Top };
        Marshal.StructureToPtr(bounds, lParam, false);
        // Preserve WPF's own minimum tracking constraints.
        return IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO { public POINT Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize; }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        MatchWindowBackground();
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) &&
            PresentationSource.FromVisual(this) is HwndSource source && !_snapInstalled)
        {
            // Install after WindowChrome to receive the hit test before its generic client handler.
            source.AddHook(SnapHook);
            _snapInstalled = true;
        }
        ApplyUiScale(_uiScale, clampToMonitor: true);
        RefreshCurrentView();
        UpdateMainTimers();
    }

    private void Window_StateChanged(object? sender, EventArgs e)
    {
        if (_isExplicitExit) return;
        if (MaximizeGlyph != null)
            MaximizeGlyph.Data = Geometry.Parse(WindowState == WindowState.Maximized ? "M1,3H8V10H1Z M3,3V1H10V8H8" : "M1,1H10V10H1Z");
        UpdateMainTimers();
        if (IsVisible && WindowState != WindowState.Minimized)
        {
            _idleTrimTimer.Stop();
            RefreshCurrentView();
        }
        else if (WindowState == WindowState.Minimized)
        {
            CancelMedia();
            if (_trayFlyout?.IsVisible != true)
                _audioManager?.ReleaseMeterCache();
            ScheduleIdleMemoryTrim();
        }
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        // Explicit shutdown already saved settings in HandleExitApplication.
        if (_isExplicitExit) return;

        if (_settings.MinimizeToTrayOnClose)
        {
            SaveWindowPosition();
            SettingsStore.Save(_settings);
            e.Cancel = true;
            HideMainWindowToTray();
            return;
        }

        e.Cancel = true;
        Dispatcher.BeginInvoke(HandleExitApplication);
    }

    private void HideMainWindowToTray()
    {
        CancelMedia();
        SettingsPopup.IsOpen = false;
        _mixerTimer.Stop();
        _meterTimer.Stop();
        _dragDevice = null;
        _dragApp = null;
        _masterPeak = 0;
        _micPeak = 0;
        MasterMeterTransform.ScaleX = 0;
        MainMicMeterTransform.ScaleX = 0;

        Hide();

        _appSessions.Clear();
        _hiddenAppSessions.Clear();
        _peakBuffer.Clear();
        ActiveDevicesList.ItemsSource = null;
        OtherDisabledList.ItemsSource = null;

        if (_trayFlyout?.IsVisible != true)
            _audioManager?.ReleaseMeterCache();

        ScheduleIdleMemoryTrim();
    }

    private void UpdateMainTimers()
    {
        bool shouldRunMixerTimers = !_isExplicitExit && IsLoaded && IsVisible && WindowState != WindowState.Minimized;
        if (shouldRunMixerTimers)
        {
            if (!_mixerTimer.IsEnabled) _mixerTimer.Start();
            if (!_meterTimer.IsEnabled) _meterTimer.Start();
        }
        else
        {
            if (_mixerTimer.IsEnabled) _mixerTimer.Stop();
            if (_meterTimer.IsEnabled) _meterTimer.Stop();
        }
    }

    private void UpdateMeters()
    {
        if (!IsVisible || WindowState == WindowState.Minimized || _audioManager == null)
            return;

        // 1. Живой уровень основного выхода
        float rawMaster = (MasterCard.Visibility != Visibility.Visible || _masterDeviceId == null || _masterMuted || _masterPercent <= 0)
            ? 0f
            : _audioManager.GetEndpointPeakLevel(EDataFlow.eRender, _masterDeviceId);
        _masterPeak = SmoothPeak(_masterPeak, rawMaster);
        MasterMeterTransform.ScaleX = _masterPeak;
        MasterCard.BorderBrush = _masterPeak > 0.015
            ? ThemeManager.GetBrush("AccentSoftBorderBrush")
            : ThemeManager.GetBrush("CardBorderBrush");

        // 2. Живой уровень микрофона
        if (MainMicSection.Visibility == Visibility.Visible)
        {
            float rawMic = (_micDeviceId == null || _micMuted || _micPercent <= 0)
                ? 0f
                : _audioManager.GetEndpointPeakLevel(EDataFlow.eCapture, _micDeviceId);
            _micPeak = SmoothPeak(_micPeak, rawMic);
            MainMicMeterTransform.ScaleX = _micPeak;
            MainMicCard.BorderBrush = _micPeak > 0.015
                ? ThemeManager.GetBrush("CommsAccentBrush")
                : ThemeManager.GetBrush("CardBorderBrush");
        }

        if (_miniActive || TabMixer.IsChecked != true) return;
        // 3. Живые уровни приложений (кэшированные метры)
        bool updateHidden = MainHiddenAppsExpander.IsExpanded && _hiddenAppSessions.Count > 0;
        if (_appSessions.Count > 0 || updateHidden)
        {
            _audioManager.GetSessionPeakLevels(_peakBuffer);
            for (int i = 0; i < _appSessions.Count; i++)
            {
                var app = _appSessions[i];
                float peak = _peakBuffer.TryGetValue(app.ProcessId, out float p) ? p : 0f;
                app.UpdatePeakLevel(peak);
            }

            if (updateHidden)
            {
                for (int i = 0; i < _hiddenAppSessions.Count; i++)
                {
                    var app = _hiddenAppSessions[i];
                    float peak = _peakBuffer.TryGetValue(app.ProcessId, out float p) ? p : 0f;
                    app.UpdatePeakLevel(peak);
                }
            }
        }
    }

    private static double SmoothPeak(double current, float raw)
    {
        double target = float.IsFinite(raw) ? Math.Clamp(raw, 0f, 1f) : 0f;
        double next = target >= current ? target : current * 0.68;
        return next < 0.01 ? 0.0 : next;
    }

    private static Rect SafeClipRect(Rect rect) =>
        rect.IsEmpty ? new Rect(0, 0, 0, 0) : rect;

    private void SaveWindowPosition()
    {
        if (!IsLoaded || !IsVisible || WindowState != WindowState.Normal) return;
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero && GetWindowRect(hwnd, out var rect))
        {
            _settings.WindowX = rect.Left;
            _settings.WindowY = rect.Top;
        }
    }

    private void ApplyUiScale(double scale, bool clampToMonitor)
    {
        _tabBottom = null;
        scale = Math.Clamp(Math.Round(scale, 2), MinUiScale, MaxUiScale);
        _uiScale = scale;
        _settings.UiScale = scale;

        RootScaleTransform.ScaleX = scale;
        RootScaleTransform.ScaleY = scale;
        ScaleResetBtn.Content = $"{(int)Math.Round(scale * 100)}%";

        double targetWidth = PreferredWidth;
        double targetMinHeight = Math.Round((_miniActive ? 130 : 150) * scale + OuterBorderMargin);

        if (clampToMonitor && IsLoaded)
        {
            var work = GetCurrentMonitorWorkAreaDip();
            double maxW = Math.Max(300, work.Width - 16);
            double maxMinH = Math.Max(260, work.Height - 16);
            targetWidth = Math.Min(targetWidth, maxW);
            targetMinHeight = Math.Min(targetMinHeight, maxMinH);
        }

        _applyingScale = true;
        try
        {
            MinWidth = targetWidth;
            MinHeight = targetMinHeight;
            if (WindowState == WindowState.Normal && !_externalPlacement)
                Width = targetWidth;
        }
        finally { _applyingScale = false; }

        if (!IsLoaded)
            return;

        FitContent();

        if (clampToMonitor && WindowState == WindowState.Normal && !_externalPlacement)
        {
            var work = GetCurrentMonitorWorkAreaDip();
            Left = Math.Clamp(Left, work.Left + 4, Math.Max(work.Left + 4, work.Right - Width - 4));
            Top = Math.Clamp(Top, work.Top + 4, Math.Max(work.Top + 4, work.Bottom - Height - 4));
        }
    }

    private void ApplySettingsPopupScale()
    {
        _pendingPopupScaleUpdate = false;
        _popupScale = _uiScale;
        SettingsPopupScaleTransform.ScaleX = _popupScale;
        SettingsPopupScaleTransform.ScaleY = _popupScale;

        if (SettingsPopup.IsOpen)
            UpdateSettingsPopupOffset();
    }

    private void UpdateSettingsPopupOffset()
    {
        var target = (FrameworkElement)SettingsPopup.PlacementTarget;
        bool tray = target != TopBarBorder;
        SettingsPopup.Placement = tray || _settings.ReverseOrder ? PlacementMode.Top : PlacementMode.Bottom;
        SettingsPopup.HorizontalOffset = Math.Max(0, target.ActualWidth * _uiScale - SettingsPopupBaseWidth * _popupScale - 4);
        SettingsPopup.VerticalOffset = 0;
        double height = tray && Window.GetWindow(target) is TrayFlyoutWindow flyout
            ? flyout.MonitorHeight : GetCurrentMonitorWorkAreaDip().Height;
        SettingsScroll.MaxHeight = Math.Max(120, (height * .78 - 32) / _popupScale);
    }

    private Rect GetCurrentMonitorWorkAreaDip()
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        IntPtr hMon = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };

        if (hMon != IntPtr.Zero && GetMonitorInfo(hMon, ref info))
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            double sx = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
            double sy = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;

            return new Rect(
                info.rcWork.Left / sx,
                info.rcWork.Top / sy,
                (info.rcWork.Right - info.rcWork.Left) / sx,
                (info.rcWork.Bottom - info.rcWork.Top) / sy);
        }

        return SystemParameters.WorkArea;
    }

    private void BottomResizeThumb_DragDelta(object sender, DragDeltaEventArgs e)
    {
        _tabBottom = null;
        _manualHeightOverride = true;
        var work = GetCurrentMonitorWorkAreaDip();
        double maxH = Math.Max(MinHeight, work.Height - 12);
        if (WindowState != WindowState.Normal) return;
        if (_settings.ReverseOrder)
        {
            double bottom = Top + ActualHeight;
            var placement = LayoutOrder.Place(Top, bottom, ActualHeight - e.VerticalChange,
                MinHeight, work.Top, work.Bottom);
            ApplyWindowPlacement(placement.Top, placement.Height);
        }
        else Height = Math.Clamp(ActualHeight + e.VerticalChange, MinHeight, maxH);
        if (_miniActive) _settings.MiniHeight = LayoutOrder.ValidMiniHeight(Height / _uiScale);
    }

    #endregion

    #region Navigation, Refresh, Theme & Language

    internal void ApplyTabSelection(string? tabKey)
    {
        switch (tabKey)
        {
            case "Output":
                TabOutput.IsChecked = true;
                _currentDeviceFlow = EDataFlow.eRender;
                MixerView.Visibility = Visibility.Collapsed;
                DevicesView.Visibility = Visibility.Visible;
                break;

            case "Input":
                TabInput.IsChecked = true;
                _currentDeviceFlow = EDataFlow.eCapture;
                MixerView.Visibility = Visibility.Collapsed;
                DevicesView.Visibility = Visibility.Visible;
                break;

            default:
                TabMixer.IsChecked = true;
                MixerView.Visibility = Visibility.Visible;
                DevicesView.Visibility = Visibility.Collapsed;
                break;
        }
        if (TabMixer.IsChecked != true) DisabledExpander.IsExpanded = false;
        ApplyOrder();
        ApplyMiniVisibility();
    }

    private bool _miniActive;
    private string? _beforeMiniTab;
    private void SyncSettingsControls()
    {
        SyncIconChoices();
        ThemeAutoBtn.IsChecked = _settings.Theme == "Auto";
        ThemeDynamicBtn.IsChecked = _settings.Theme == "Dynamic";
        ThemeDarkBtn.IsChecked = _settings.Theme == "Dark";
        ThemeLightBtn.IsChecked = _settings.Theme == "Light";
        ThemeViceBtn.IsChecked = _settings.Theme == "ViceCity";

        LangRuBtn.IsChecked = !string.Equals(_settings.Language, "EN", StringComparison.OrdinalIgnoreCase);
        LangEnBtn.IsChecked = string.Equals(_settings.Language, "EN", StringComparison.OrdinalIgnoreCase);

        ReverseOrderCheck.IsChecked = _settings.ReverseOrder;
        DeviceMenuCheck.IsChecked = _settings.DeviceMenu;
        DoubleClickCheck.IsChecked = _settings.DoubleClickTray;
        MediaCheck.IsChecked = _settings.MediaCommands;
        TrackGuardCheck.IsChecked = _settings.DoubleClickTracks;
        MiniPlayerCheck.IsChecked = _settings.ShowMiniButton;
        ApplyNewSettings();
        MinimizeToTrayCheck.IsChecked = _settings.MinimizeToTrayOnClose;
        AutostartCheck.IsEnabled = StartupManager.CanRegister;
        AutostartCheck.IsChecked = StartupManager.IsEnabled();
    }

    private void SyncIconChoices()
    {
        Color ink = ((SolidColorBrush)ThemeManager.GetBrush("TextPrimaryBrush")).Color;
        foreach (RadioButton option in IconChoices.Children)
        {
            var kind = IconPixels.Parse((string)option.Tag);
            ((Image)option.Content).Source = AppIcons.Image(kind, ink, preview: true);
            option.IsChecked = kind == SelectedIcon;
            if (option.IsChecked == true) ShowIconLabel(option);
        }
    }

    private void ShowIconLabel(RadioButton option) =>
        IconSelectionLabel.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("ToolTip") { Source = option });

    private void Icon_Checked(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingUi || sender is not RadioButton { Tag: string key } option) return;
        _settings.IconStyle = IconPixels.Parse(key).ToString();
        ShowIconLabel(option);
        UpdateTrayVisualsFromCached();
        SettingsStore.Save(_settings);
    }

    private void MatchWindowBackground()
    {
        if (PresentationSource.FromVisual(this) is HwndSource { CompositionTarget: HwndTarget target }
            && ThemeManager.GetBrush("WindowBgBrush") is SolidColorBrush brush)
            target.BackgroundColor = brush.Color;
    }

    private void OnThemeChanged()
    {
        MatchWindowBackground();
        ApplyNewSettings();
        _taskbarInk = null;
        _windowIconCache.Clear();
        if (SettingsPopup.IsOpen) SyncIconChoices();
        for (int i = 0; i < _appSessions.Count; i++)
            _appSessions[i].NotifyThemeOrLanguageChanged();
        for (int i = 0; i < _hiddenAppSessions.Count; i++)
            _hiddenAppSessions[i].NotifyThemeOrLanguageChanged();

        UpdateTrayVisualsFromCached();
        ApplyMasterVisuals(_masterPercent, _masterMuted);
        ApplyMicVisuals(_micPercent, _micMuted);
        _trayFlyout?.RefreshIfVisible(_uiScale);
    }

    private void OnLanguageChanged()
    {
        if (_isExplicitExit) return;
        RefreshJumpList();
        for (int i = 0; i < _appSessions.Count; i++)
            _appSessions[i].NotifyThemeOrLanguageChanged();
        for (int i = 0; i < _hiddenAppSessions.Count; i++)
            _hiddenAppSessions[i].NotifyThemeOrLanguageChanged();

        UpdateTrayVisuals();
        if (IsVisible && WindowState != WindowState.Minimized)
            RefreshCurrentView();

        _trayFlyout?.RefreshIfVisible(_uiScale);
    }

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _miniActive || _isUpdatingUi) return;

        _manualHeightOverride = false;

        // Capture the actual on-screen bottom, even for a window initially centered by Windows.
        _tabBottom = null;
        if (_settings.ReverseOrder && WindowState == WindowState.Normal)
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero && GetWindowRect(hwnd, out var bounds))
                _tabBottom = bounds.Bottom / VisualTreeHelper.GetDpi(this).DpiScaleY;
            else if (double.IsFinite(Top)) _tabBottom = Top + ActualHeight;
        }

        _settings.LastTab = sender == TabInput ? "Input" : sender == TabOutput ? "Output" : "Mixer";
        ApplyTabSelection(_settings.LastTab);
        (TabMixer.IsChecked == true ? AppScroll : DeviceScroll).ScrollToTop();
        SettingsStore.Save(_settings);
        UpdateMainTimers();
        RefreshCurrentView();
        // Fit once after bindings settle, before WPF renders this tab.
        QueueFit();
    }

    private void DisabledExpander_Changed(object sender, RoutedEventArgs e)
    {
        if (IsLoaded && TabMixer.IsChecked != true)
            QueueFit();
    }

    private void MainHiddenAppsExpander_Changed(object sender, RoutedEventArgs e)
    {
        if (IsLoaded && TabMixer.IsChecked == true)
            QueueFit();
    }

    private void RefreshCurrentView()
    {
        if (_audioManager == null) return;

        if (_miniActive || TabMixer.IsChecked == true)
            RefreshMixer();
        else
            RefreshDevices();
    }

    private string? _deviceListLanguage;

    private void RefreshDevices()
    {
        if (_audioManager == null) return;
        if (VolumeBusy) { ScheduleSystemAudioRefresh(); return; }

        RefreshMixer();
        var order = _currentDeviceFlow == EDataFlow.eCapture ? _settings.CaptureOrder : _settings.RenderOrder;
        var groups = _audioManager.GetDeviceGroups(_currentDeviceFlow, _settings.Favorites, order);

        bool languageChanged = _deviceListLanguage != _settings.Language;
        _deviceListLanguage = _settings.Language;
        bool activeChanged = languageChanged || ActiveDevicesList.ItemsSource is not IEnumerable<AudioDeviceInfo> active || !active.SequenceEqual(groups.Active);
        if (activeChanged) ActiveDevicesList.ItemsSource = groups.Active;
        NoActiveDevicesText.Visibility = groups.Active.Count == 0 ? Visibility.Visible : Visibility.Collapsed;


        bool disabledChanged = languageChanged || OtherDisabledList.ItemsSource is not IEnumerable<AudioDeviceInfo> disabled || !disabled.SequenceEqual(groups.Disabled);
        if (disabledChanged) OtherDisabledList.ItemsSource = groups.Disabled;
        DisabledExpander.Visibility = groups.Disabled.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        DisabledHeaderText.Text = Loc.Instance.FormatDisabledHeader(groups.Disabled.Count);

        QueueFit();
    }

    private bool _fitQueued;

    private void ListSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.HeightChanged) QueueFit();
    }

    // ItemsControl builds its containers and expands templates during layout.
    // Merge requests and always measure whichever tab is current when it finishes.
    private void QueueFit()
    {
        if (_fitQueued || !IsVisible || _manualHeightOverride || _externalPlacement || WindowState != WindowState.Normal) return;
        _fitQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.DataBind, () =>
        {
            _fitQueued = false;
            FitContent();
        });
    }

    internal double MeasureTabHeight(double limit)
    {
        bool mixer = MixerView.Visibility == Visibility.Visible;
        return ContentHeight.Measure(MainCardBorder, AudioBody, mixer ? AppStack : DeviceStack,
            mixer && !_miniActive ? AppsHeading : null, MasterCard, MainMicSection, Math.Min(Width, PreferredWidth), _uiScale, MinHeight, limit,
            barHeight: RootContentGrid.RowDefinitions[Grid.GetRow(TopBarBorder)].Height.Value,
            deviceHeight: _miniActive ? 0 : mixer ? null : ContentHeight.Devices(ActiveDevicesList, OtherDisabledList,
                DisabledExpander, NoActiveDevicesText));
    }

    private void FitContent()
    {
        if (_manualHeightOverride || _externalPlacement || !IsLoaded || !IsVisible || WindowState != WindowState.Normal) return;
        var work = GetCurrentMonitorWorkAreaDip();
        double target = MeasureTabHeight(work.Height - 8);
        if (_miniActive && LayoutOrder.ValidMiniHeight(_settings.MiniHeight) is double miniHeight)
            target = Math.Max(target, miniHeight * _uiScale);
        // Keep height and position on the same pixel grid at 125% and 150% DPI.
        if (_settings.ReverseOrder && _tabBottom.HasValue)
        {
            double scale = VisualTreeHelper.GetDpi(this).DpiScaleY;
            target = Math.Ceiling(target * scale) / scale;
        }
        var placement = LayoutOrder.Place(Top, _settings.ReverseOrder ? _tabBottom : null,
            target, MinHeight, work.Top, work.Bottom);
        ApplyWindowPlacement(placement.Top, placement.Height);
    }

    private void ApplyWindowPlacement(double top, double height)
    {
        if (double.IsFinite(Top) && Math.Abs(Top - top) <= .01 && Math.Abs(Height - height) <= .01) return;
        _fittingWindow = true;
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            var dpi = VisualTreeHelper.GetDpi(this);
            if (hwnd != IntPtr.Zero && GetWindowRect(hwnd, out var rect))
            {
                var pixels = LayoutOrder.VerticalPixels(top, height, dpi.DpiScaleY);
                if (rect.Top == pixels.Top && rect.Bottom == pixels.Bottom) return;
                if (SetWindowPos(hwnd, IntPtr.Zero, rect.Left, pixels.Top,
                    rect.Right - rect.Left, pixels.Bottom - pixels.Top, SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOCOPYBITS)) return;
            }
            Top = top;
            Height = height;
        }
        finally { _fittingWindow = false; }
    }

    private void RefreshMixer()
    {
        if (_audioManager == null || VolumeBusy) return;

        _isUpdatingUi = true;
        try
        {
            // 1. Общая громкость
            var master = _audioManager.GetMasterVolume(includeLoudness: true);
            _masterMuted = master.IsMuted;
            _masterPercent = master.VolumePercent;
            _masterDeviceId = master.HasDevice ? master.DeviceId : null;
            _masterDeviceTitle = master.DeviceTitle;

            MasterDeviceName.Text = master.DeviceTitle;
            MasterLoudnessButton.ToolTip = master.IsLoudnessEqEnabled ? Loc.Instance.LoudnessOnTooltip : Loc.Instance.LoudnessOffTooltip;
            if (_lastLoudness != master.IsLoudnessEqEnabled)
            {
                _lastLoudness = master.IsLoudnessEqEnabled;
                if (master.IsLoudnessEqEnabled)
                    MasterLoudnessButton.SetResourceReference(Control.BackgroundProperty, "AccentSoftBgBrush");
                else MasterLoudnessButton.Background = Brushes.Transparent;
                MasterLoudnessPath.SetResourceReference(System.Windows.Shapes.Path.StrokeProperty,
                    master.IsLoudnessEqEnabled ? "AccentBrush" : "TextSubtleBrush");
            }
            MasterCard.Visibility = !_miniActive && TabInput.IsChecked == true ? Visibility.Collapsed : Visibility.Visible;
            MasterCard.IsEnabled = master.HasDevice;
            MasterSlider.Value = master.VolumePercent;
            ApplyMasterVisuals(master.VolumePercent, master.IsMuted);

            // 2. Активный микрофон
            var mic = _audioManager.GetDefaultCaptureVolume();
            if (_micHasDevice != mic.HasDevice && !_miniActive && TabMixer.IsChecked == true) QueueFit();
            _micHasDevice = mic.HasDevice;
            _micMuted = mic.IsMuted;
            _micPercent = mic.VolumePercent;
            _micDeviceId = mic.HasDevice ? mic.DeviceId : null;
            _micDeviceTitle = mic.HasDevice ? mic.DeviceTitle : string.Empty;
            MainMicSection.Visibility = !_miniActive && (TabInput.IsChecked == true || (TabMixer.IsChecked == true && mic.HasDevice))
                ? Visibility.Visible : Visibility.Collapsed;
            MainMicCard.IsEnabled = mic.HasDevice;
            if (!mic.HasDevice)
            {
                MainMicDeviceName.Text = Loc.Instance.NoActiveMicShort;
                MainMicSlider.Value = 0;
                ApplyMicVisuals(0, true);
            }
            if (mic.HasDevice)
            {
                MainMicDeviceName.Text = mic.DeviceTitle;
                MainMicSlider.Value = mic.VolumePercent;
                ApplyMicVisuals(mic.VolumePercent, mic.IsMuted);
            }

            UpdateTrayVisualsFromCached();

            if (_miniActive || TabMixer.IsChecked != true) return;

            // 3. Приложения (видимые + скрытые)
            var activeOutputs = _audioManager.GetActiveRenderDevices(_settings.RenderOrder);
            var groups = _audioManager.GetAppSessionGroups(
                activeOutputs,
                _settings.FavoriteApps,
                _settings.HiddenApps,
                _settings.AppOrder,
                cacheMeters: true);

            bool sizeChanged = groups.Visible.Count != _appSessions.Count ||
                groups.Hidden.Count != _hiddenAppSessions.Count || (NoAppsText.Visibility == Visibility.Visible) !=
                (groups.Visible.Count == 0 && groups.Hidden.Count == 0);
            SyncAppCollection(_appSessions, groups.Visible);
            SyncAppCollection(_hiddenAppSessions, groups.Hidden);

            NoAppsText.Visibility = (_appSessions.Count == 0 && _hiddenAppSessions.Count == 0)
                ? Visibility.Visible
                : Visibility.Collapsed;
            MainHiddenAppsExpander.Visibility = _hiddenAppSessions.Count > 0
                ? Visibility.Visible
                : Visibility.Collapsed;
            MainHiddenAppsHeaderText.Text = Loc.Instance.FormatHiddenAppsHeader(_hiddenAppSessions.Count);

            if (sizeChanged) QueueFit();
        }
        finally
        {
            _isUpdatingUi = false;
        }
    }

    private void SyncAppCollection(ObservableCollection<AppSessionVm> target, List<AppSessionSnapshot> snapshots)
    {
        // Most refreshes keep the same membership and order.
        if (target.Count == snapshots.Count)
        {
            bool sameOrder = true;
            for (int i = 0; i < snapshots.Count; i++)
                if (!target[i].MatchesSession(snapshots[i])) { sameOrder = false; break; }
            if (sameOrder)
            {
                for (int i = 0; i < snapshots.Count; i++)
                    target[i].UpdateFromSystem(snapshots[i]);
                return;
            }
        }

        var aliveKeys = new HashSet<(uint, string, bool)>(snapshots.Count);
        for (int i = 0; i < snapshots.Count; i++)
            aliveKeys.Add((snapshots[i].ProcessId, snapshots[i].AppKey, snapshots[i].IsSystemSounds));

        for (int i = target.Count - 1; i >= 0; i--)
        {
            if (!aliveKeys.Contains((target[i].ProcessId, target[i].AppKey, target[i].IsSystemSounds)))
                target.RemoveAt(i);
        }

        for (int i = 0; i < snapshots.Count; i++)
        {
            var snap = snapshots[i];
            var existing = target.FirstOrDefault(v => v.MatchesSession(snap));

            if (existing != null)
            {
                existing.UpdateFromSystem(snap);
                int oldIdx = target.IndexOf(existing);
                if (oldIdx != i && i < target.Count)
                    target.Move(oldIdx, i);
            }
            else
            {
                var vm = new AppSessionVm(snap, OnAppVolumeChangedByUser);
                if (i < target.Count)
                    target.Insert(i, vm);
                else
                    target.Add(vm);
            }
        }
    }

    private void ApplyMasterVisuals(int percent, bool isMuted)
    {
        bool effMuted = isMuted || percent <= 0;
        MasterPercentText.Text = effMuted ? Loc.Instance.MutedLabel : $"{percent}%";
        MasterSlider.Foreground = effMuted
            ? ThemeManager.GetBrush("TextSubtleBrush")
            : ThemeManager.GetBrush("AccentBrush");
        MasterMuteIcon.Data = effMuted
            ? IconAssets.SpeakerOffGeometry
            : IconAssets.SpeakerOnGeometry;
        MasterFillClip.Rect = SafeClipRect(IconAssets.CreateSpeakerFillClipRect(percent, isMuted));
    }

    private void ApplyMicVisuals(int percent, bool isMuted)
    {
        bool effMuted = isMuted || percent <= 0;
        MainMicPercentText.Text = effMuted ? Loc.Instance.MutedLabel : $"{percent}%";
        MainMicSlider.Foreground = effMuted
            ? ThemeManager.GetBrush("TextSubtleBrush")
            : ThemeManager.GetBrush("CommsAccentBrush");
        MainMicMuteIcon.Data = effMuted
            ? IconAssets.MicOffGeometry
            : IconAssets.MicOnGeometry;
        MainMicFillClip.Rect = SafeClipRect(IconAssets.CreateMicFillClipRect(percent, isMuted));
    }

    #endregion

    #region Settings Popup, Scale Slider (deferred), Theme, Language, AlwaysOnTop, Tray & Autostart

    private void GeneralSettings_Click(object sender, RoutedEventArgs e) => OpenSettings(TopBarBorder);

    internal void CloseTraySettings()
    {
        if (SettingsPopup.PlacementTarget != TopBarBorder) SettingsPopup.IsOpen = false;
    }

    internal void OpenSettings(FrameworkElement target)
    {
        if ((DateTime.UtcNow - _settingsPopupClosedAt).TotalMilliseconds < 200)
            return;

        SettingsPopup.PlacementTarget = target;
        _isUpdatingUi = true;
        SyncSettingsControls();
        _isUpdatingUi = false;

        ApplySettingsPopupScale();
        UpdateSettingsPopupOffset();
        SettingsScroll.ScrollToTop();
        SettingsPopup.IsOpen = true;
    }

    private void SettingsPopup_Closed(object? sender, EventArgs e)
    {
        _settingsPopupClosedAt = DateTime.UtcNow;
        CommitDeferredPopupScale();

        SaveWindowPosition();
        SettingsStore.Save(_settings);
    }

    private void ScaleSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isUpdatingUi) return;

        _manualHeightOverride = false;
        ApplyUiScale(e.NewValue / 100.0, clampToMonitor: true);

        if (ScaleSlider.IsMouseCaptured)
        {
            _pendingPopupScaleUpdate = true;
        }
        else
        {
            _trayFlyout?.RefreshIfVisible(_uiScale);
            ApplySettingsPopupScale();
            SettingsStore.Save(_settings);
        }
    }

    private void ScaleSlider_DragFinished(object? sender, EventArgs e) => CommitDeferredPopupScale();

    private void CommitDeferredPopupScale()
    {
        if (!_pendingPopupScaleUpdate) return;

        _trayFlyout?.RefreshIfVisible(_uiScale);
        ApplySettingsPopupScale();
        SaveWindowPosition();
        SettingsStore.Save(_settings);
    }

    private void ScaleReset_Click(object sender, RoutedEventArgs e)
    {
        _manualHeightOverride = false;
        _isUpdatingUi = true;
        ScaleSlider.Value = 100;
        _isUpdatingUi = false;

        ApplyUiScale(1.0, clampToMonitor: true);
        _trayFlyout?.RefreshIfVisible(_uiScale);
        ApplySettingsPopupScale();
        SaveWindowPosition();
        SettingsStore.Save(_settings);
    }

    private void TestSound_Click(object sender, RoutedEventArgs e) => AudioManager.PlayTestSound();

    private void LayoutSetting_Changed(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingUi || !IsInitialized) return;
        _settings.DeviceMenu = DeviceMenuCheck.IsChecked == true;
        _settings.ReverseOrder = ReverseOrderCheck.IsChecked == true;
        SettingsStore.Save(_settings);
        if (sender != ReverseOrderCheck) return;
        _tabBottom = null;
        ApplyOrder();
        FitContent();
        UpdateSettingsPopupOffset();
    }

    private void ApplyOrder()
    {
        bool reverse = _settings.ReverseOrder;
        WindowResizeThumb.VerticalAlignment = reverse ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        var order = LayoutOrder.For(reverse, TabInput.IsChecked == true);
        Grid.SetRow(TopBarBorder, order.Bar);
        Grid.SetRow(AudioBody, 1 - order.Bar);
        RootContentGrid.RowDefinitions[order.Bar].Height = new GridLength(_miniActive ? 34 : 48);
        RootContentGrid.RowDefinitions[1 - order.Bar].Height = new GridLength(1, GridUnitType.Star);
        TopBarBorder.CornerRadius = reverse ? new(0, 0, 14, 14) : new(14, 14, 0, 0);
        TopBarBorder.BorderThickness = reverse ? new(0, 1, 0, 0) : new(0, 0, 0, 1);
        Grid.SetRow(MasterCard, order.Speaker);
        Grid.SetRow(MainMicSection, order.Microphone);
        MasterCard.Visibility = !_miniActive && TabInput.IsChecked == true ? Visibility.Collapsed : Visibility.Visible;
        MainMicSection.Visibility = TabInput.IsChecked == true || (TabMixer.IsChecked == true && _micHasDevice)
            ? Visibility.Visible : Visibility.Collapsed;
        MainMicHeading.Visibility = TabMixer.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ApplyMiniVisibility();
        // The last list item already includes its own bottom spacing.
        MasterCard.Margin = new Thickness(0, 0, 0, !_miniActive && order.Speaker == 0 ? 6 : 0);
        MainMicSection.Margin = new Thickness(0, 0, 0, order.Microphone == 0 ? 6 : 0);
        MoveSection(AppStack, MainHiddenAppsExpander, reverse);
        MoveSection(DeviceStack, DisabledExpander, reverse);
    }

    private static void MoveSection(StackPanel stack, Expander section, bool first)
    {
        int index = first ? 0 : stack.Children.Count - 1;
        if (stack.Children.IndexOf(section) == index) return;
        stack.Children.Remove(section);
        stack.Children.Insert(index, section);
        section.Margin = first ? new Thickness(0, 0, 0, 5) : new Thickness(0, 5, 0, 0);
    }

    private void Theme_Checked(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingUi || sender is not RadioButton { Tag: string mode }) return;

        _settings.Theme = ThemeManager.NormalizeMode(mode);
        SettingsStore.Save(_settings);
        ThemeManager.SetTheme(_settings.Theme);
    }

    private void Language_Checked(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingUi || sender is not RadioButton { Tag: string lang }) return;

        _settings.Language = string.Equals(lang, "EN", StringComparison.OrdinalIgnoreCase) ? "EN" : "RU";
        SettingsStore.Save(_settings);
        Loc.Instance.SetLanguage(_settings.Language);
    }

    private void Pin_Click(object sender, RoutedEventArgs e)
    {
        _settings.AlwaysOnTop = !_settings.AlwaysOnTop;
        Topmost = _settings.AlwaysOnTop;
        ApplyNewSettings();
        SettingsStore.Save(_settings);
    }

    internal void ApplyNewSettings()
    {
        PinButton.Background = _settings.AlwaysOnTop ? ThemeManager.GetBrush("AccentSoftBgBrush") : Brushes.Transparent;
        MediaButtons.Visibility = _settings.MediaCommands ? Visibility.Visible : Visibility.Collapsed;
        TrackGuardCheck.IsEnabled = _settings.MediaCommands;
        if (!_settings.ShowMiniButton) _settings.MiniPlayer = false;
        MiniToggle.Visibility = _settings.ShowMiniButton ? Visibility.Visible : Visibility.Collapsed;
        SetMiniMode(_settings.MiniPlayer);
        MiniToggle.Background = _miniActive ? ThemeManager.GetBrush("AccentSoftBgBrush") : Brushes.Transparent;
    }

    private void NewSettings_Changed(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingUi || !IsInitialized) return;
        _settings.DoubleClickTray = DoubleClickCheck.IsChecked == true;
        _settings.MediaCommands = MediaCheck.IsChecked == true;
        _settings.DoubleClickTracks = TrackGuardCheck.IsChecked == true;
        _settings.ShowMiniButton = MiniPlayerCheck.IsChecked == true;
        CancelMedia();
        ApplyNewSettings();
        SettingsStore.Save(_settings);
        QueueFit();
    }

    private void ApplyMiniVisibility()
    {
        if (!_miniActive) return;
        MixerView.Visibility = Visibility.Collapsed;
        DevicesView.Visibility = Visibility.Collapsed;
        MainMicSection.Visibility = Visibility.Collapsed;
        MasterCard.Visibility = Visibility.Visible;
    }

    private Rect _priorBounds = Rect.Empty;
    private bool _priorExternal, _priorManual, _priorMaximized;

    private void MiniToggle_Click(object sender, RoutedEventArgs e)
    {
        SettingsPopup.IsOpen = false;
        _settings.MiniPlayer = !_miniActive;
        ApplyNewSettings();
        SettingsStore.Save(_settings);
    }

    private void SetMiniMode(bool enabled)
    {
        MiniToggle.SetBinding(ToolTipProperty, new System.Windows.Data.Binding(
            enabled ? nameof(Loc.MiniClose) : nameof(Loc.MiniOpen)) { Source = Loc.Instance });
        if (_miniActive == enabled) return;
        CancelMedia();
        if (enabled)
        {
            _priorMaximized = WindowState == WindowState.Maximized;
            _priorBounds = WindowState == WindowState.Normal
                ? new Rect(double.IsFinite(Left) ? Left : 0, double.IsFinite(Top) ? Top : 0, Width, Height)
                : RestoreBounds;
            _priorExternal = _externalPlacement;
            _priorManual = _manualHeightOverride;
            if (_priorMaximized) WindowState = WindowState.Normal;
        }
        _manualHeightOverride = !enabled && _priorManual;
        _externalPlacement = !enabled && _priorExternal;
        _tabBottom = null;
        _miniActive = enabled;
        NavHost.Visibility = NavigationPills.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
        MiniDevicesButton.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        MaximizeButton.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
        MiniGlyph.Data = Geometry.Parse(enabled ? "M1,1H15V12H1Z M4,8V4H9 M4,4L10,10" : "M1,1H15V12H1Z M8,6H13V10H8Z");
        MasterActions.HorizontalAlignment = enabled ? HorizontalAlignment.Center : HorizontalAlignment.Right;
        RootContentGrid.MaxWidth = enabled ? MiniInnerWidth : BaseInnerWidth;
        AudioBody.Margin = enabled ? new Thickness(5, 3, 5, 5) : new Thickness(11, 10, 11, 11);
        MasterCard.Padding = enabled ? new Thickness(8, 5, 8, 5) : new Thickness(10, 8, 10, 8);
        foreach (Button control in MediaButtons.Children) control.Width = enabled ? 40 : 26;
        if (enabled)
        {
            _beforeMiniTab = _settings.LastTab;
            ApplyOrder();
        }
        else
        {
            ApplyTabSelection(_beforeMiniTab ?? _settings.LastTab);
            _beforeMiniTab = null;
        }
        ApplyUiScale(_settings.UiScale, clampToMonitor: IsLoaded);
        if (!enabled && !_priorBounds.IsEmpty && (_priorExternal || _priorManual || _priorMaximized))
        {
            _applyingScale = true;
            try
            {
                Width = Math.Max(MinWidth, _priorBounds.Width);
                Height = Math.Max(MinHeight, _priorBounds.Height);
                if (_priorExternal || _priorMaximized)
                {
                    Left = _priorBounds.Left;
                    Top = _priorBounds.Top;
                }
            }
            finally { _applyingScale = false; }
        }
        if (!enabled && _priorMaximized) WindowState = WindowState.Maximized;
        if (IsLoaded)
        {
            RefreshCurrentView();
            QueueFit();
        }
    }

    private void MiniDevices_Click(object sender, RoutedEventArgs e)
    {
        if (_audioManager == null) return;
        var menu = new ContextMenu { PlacementTarget = MiniDevicesButton };
        foreach (var device in _audioManager.GetActiveRenderDevices(_settings.RenderOrder))
        {
            var id = device.Id;
            var item = new MenuItem { Header = device.Title, IsCheckable = true, IsChecked = device.IsDefault };
            item.Click += (_, _) => HandleSelectDefaultDevice(id);
            menu.Items.Add(item);
        }
        if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = Loc.Instance.NoActiveDevicesText, IsEnabled = false });
        menu.Closed += (_, _) => { menu.Items.Clear(); menu.PlacementTarget = null; };
        menu.IsOpen = true;
    }

    public static readonly DependencyProperty IsMediaArmedProperty = DependencyProperty.RegisterAttached(
        "IsMediaArmed", typeof(bool), typeof(MainWindow), new PropertyMetadata(false));
    public static bool GetIsMediaArmed(DependencyObject obj) => (bool)obj.GetValue(IsMediaArmedProperty);
    public static void SetIsMediaArmed(DependencyObject obj, bool value) => obj.SetValue(IsMediaArmedProperty, value);

    private void Window_MediaPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_armedMedia != null && (e.ChangedButton != MouseButton.Left || !_armedMedia.IsMouseOver)) CancelMedia();
    }
    private void Window_MediaDeactivated(object? sender, EventArgs e) => CancelMedia();

    private Button? _armedMedia;
    private DispatcherTimer? _mediaTimer;
    private long _armedAt;
    private void CancelMedia()
    {
        _mediaTimer?.Stop();
        if (_armedMedia != null) SetIsMediaArmed(_armedMedia, false);
        _armedMedia = null;
    }
    private void Media_Click(object sender, RoutedEventArgs e)
    {
        if (!_settings.MediaCommands || sender is not Button button || !byte.TryParse(button.Tag as string, out byte key) || key is not (176 or 177 or 179)) return;
        bool confirmed = _armedMedia == button && Environment.TickCount64 - _armedAt <= GetDoubleClickTime();
        CancelMedia();
        if (key != 179 && _settings.DoubleClickTracks && !confirmed)
        {
            _armedMedia = button;
            _armedAt = Environment.TickCount64;
            SetIsMediaArmed(button, true);
            if (_mediaTimer == null)
            {
                _mediaTimer = new DispatcherTimer();
                _mediaTimer.Tick += (_, _) => CancelMedia();
            }
            _mediaTimer.Interval = TimeSpan.FromMilliseconds(GetDoubleClickTime());
            _mediaTimer.Start();
            return;
        }
        keybd_event(key, 0, 0, UIntPtr.Zero);
        keybd_event(key, 0, 2, UIntPtr.Zero);
    }
    [DllImport("user32.dll")] private static extern uint GetDoubleClickTime();
    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);

    private async void MasterLoudness_Click(object sender, RoutedEventArgs e)
    {
        if (_audioManager == null || _masterDeviceId is not string id) return;
        var current = _audioManager.GetMasterVolume(includeLoudness: true);
        if (current.DeviceId != id) return;
        await HandleToggleLoudnessAsync(id, current.IsLoudnessEqEnabled);
    }

    private void MinimizeToTray_Changed(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingUi) return;

        _settings.MinimizeToTrayOnClose = MinimizeToTrayCheck.IsChecked == true;
        SettingsStore.Save(_settings);
    }

    private void Autostart_Changed(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingUi) return;

        bool target = AutostartCheck.IsChecked == true;
        if (!StartupManager.SetEnabled(target))
        {
            _isUpdatingUi = true;
            AutostartCheck.IsChecked = StartupManager.IsEnabled();
            _isUpdatingUi = false;
        }
    }

    private void OpenClassicSounds_Click(object sender, RoutedEventArgs e)
    {
        SettingsPopup.IsOpen = false;
        bool inputs = SettingsPopup.PlacementTarget == TopBarBorder
            ? TabInput.IsChecked == true : _trayFlyout?.LastMode == TrayFlyoutMode.Microphones;
        int tabIndex = inputs ? 1 : 0;
        OpenClassicSoundPanel(tabIndex);
    }

    private void OpenWindowsSoundSettings_Click(object sender, RoutedEventArgs e)
    {
        SettingsPopup.IsOpen = false;
        OpenWindowsSoundSettings();
    }

    #endregion

    #region Shared Device & App Actions (MainWindow + TrayFlyoutWindow) + Drag-Reorder

    public void HandleSelectDefaultDevice(string deviceId)
    {
        if (_audioManager == null) return;
        _audioManager.SetDefaultDevice(deviceId);
        UpdateTrayVisuals();
        if (IsVisible && WindowState != WindowState.Minimized) RefreshCurrentView();
    }

    public void HandleSelectCommsDevice(string deviceId)
    {
        if (_audioManager == null) return;
        _audioManager.SetDefaultCommunicationsDevice(deviceId);
        UpdateTrayVisuals();
        if (IsVisible && WindowState != WindowState.Minimized) RefreshCurrentView();
    }

    public async Task HandleToggleLoudnessAsync(string deviceId, bool currentlyEnabled)
    {
        if (_audioManager == null || !AudioManager.IsValidEndpointId(deviceId))
            return;

        bool nextState = !currentlyEnabled;
        int hr;
        try { hr = await _audioManager.SetLoudnessEqualizationAsync(deviceId, nextState); }
        catch (COMException ex) { hr = ex.ErrorCode; }
        if (_isExplicitExit || _audioManager == null) return;
        if (hr == AudioManager.E_ACCESSDENIED)
        {
            RestartElevatedForAction("loudness", deviceId, nextState ? "1" : "0");
            return;
        }

        if (IsVisible && WindowState != WindowState.Minimized)
            RefreshCurrentView();
    }

    public void HandleSetDeviceEnabled(AudioDeviceInfo device, bool enabled)
    {
        if (_audioManager == null) return;
        int hr = _audioManager.SetDeviceEnabled(device.Id, enabled);
        if (hr == AudioManager.E_ACCESSDENIED)
        {
            RestartElevatedForAction("visibility", device.Id, enabled ? "1" : "0");
            return;
        }
        UpdateTrayVisuals();
        if (IsVisible && WindowState != WindowState.Minimized) RefreshCurrentView();
    }

    public void HandleToggleFavorite(AudioDeviceInfo device, EDataFlow flow)
    {
        if (_settings.Favorites.ContainsKey(device.Id))
        {
            _settings.Favorites.Remove(device.Id);
        }
        else if (AudioManager.IsValidEndpointId(device.Id))
        {
            _settings.Favorites[device.Id] = new FavoriteEntry
            {
                Title = device.Title,
                Subtitle = device.Subtitle,
                Flow = flow
            };
        }

        SettingsStore.Save(_settings);
        if (IsVisible && WindowState != WindowState.Minimized) RefreshCurrentView();
    }

    public void HandleReorderActiveDevice(EDataFlow flow, string draggedId, string targetId)
    {
        if (_audioManager == null) return;
        if (!AudioManager.IsValidEndpointId(draggedId) || !AudioManager.IsValidEndpointId(targetId)) return;

        var orderList = flow == EDataFlow.eCapture ? _settings.CaptureOrder : _settings.RenderOrder;
        var currentActive = _audioManager.GetDeviceGroups(flow, _settings.Favorites, orderList).Active;
        var ids = currentActive.Select(d => d.Id).ToList();

        int fromIdx = ids.FindIndex(id => string.Equals(id, draggedId, StringComparison.OrdinalIgnoreCase));
        int toIdx = ids.FindIndex(id => string.Equals(id, targetId, StringComparison.OrdinalIgnoreCase));
        if (fromIdx < 0 || toIdx < 0 || fromIdx == toIdx)
            return;

        string moving = ids[fromIdx];
        ids.RemoveAt(fromIdx);
        ids.Insert(toIdx, moving);

        var merged = new List<string>(ids);
        foreach (string oldId in orderList)
        {
            if (!merged.Any(x => string.Equals(x, oldId, StringComparison.OrdinalIgnoreCase)))
                merged.Add(oldId);
        }

        if (flow == EDataFlow.eCapture)
            _settings.CaptureOrder = merged;
        else
            {
            _settings.RenderOrder = merged;
            RefreshJumpList();
        }

        SettingsStore.Save(_settings);
        if (IsVisible && WindowState != WindowState.Minimized) RefreshCurrentView();
    }

    public void HandleToggleFavoriteApp(string appKey)
    {
        if (string.IsNullOrWhiteSpace(appKey)) return;
        string normalized = appKey.Trim().ToLowerInvariant();

        int idx = _settings.FavoriteApps.FindIndex(k => string.Equals(k, normalized, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0)
            _settings.FavoriteApps.RemoveAt(idx);
        else
            _settings.FavoriteApps.Add(normalized);

        SettingsStore.Save(_settings);
        if (IsVisible && WindowState != WindowState.Minimized && TabMixer.IsChecked == true)
            RefreshMixer();
    }

    public void HandleSetAppHidden(string appKey, bool hidden)
    {
        if (string.IsNullOrWhiteSpace(appKey)) return;
        string normalized = appKey.Trim().ToLowerInvariant();

        int idx = _settings.HiddenApps.FindIndex(k => string.Equals(k, normalized, StringComparison.OrdinalIgnoreCase));
        if (hidden)
        {
            if (idx < 0) _settings.HiddenApps.Add(normalized);
        }
        else if (idx >= 0)
        {
            _settings.HiddenApps.RemoveAt(idx);
        }

        SettingsStore.Save(_settings);
        if (IsVisible && WindowState != WindowState.Minimized && TabMixer.IsChecked == true)
            RefreshMixer();
    }

    public void HandleReorderApp(string draggedKey, string targetKey)
    {
        if (_audioManager == null || string.IsNullOrWhiteSpace(draggedKey) || string.IsNullOrWhiteSpace(targetKey))
            return;

        var activeOutputs = _audioManager.GetActiveRenderDevices(_settings.RenderOrder);
        var visible = _audioManager.GetAppSessionGroups(
            activeOutputs,
            _settings.FavoriteApps,
            _settings.HiddenApps,
            _settings.AppOrder,
            cacheMeters: false).Visible;

        var keys = visible.Select(a => a.AppKey).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        int fromIdx = keys.FindIndex(k => string.Equals(k, draggedKey, StringComparison.OrdinalIgnoreCase));
        int toIdx = keys.FindIndex(k => string.Equals(k, targetKey, StringComparison.OrdinalIgnoreCase));
        if (fromIdx < 0 || toIdx < 0 || fromIdx == toIdx)
            return;

        string moving = keys[fromIdx];
        keys.RemoveAt(fromIdx);
        keys.Insert(toIdx, moving);

        var merged = new List<string>(keys);
        foreach (string oldKey in _settings.AppOrder)
        {
            if (!merged.Any(x => string.Equals(x, oldKey, StringComparison.OrdinalIgnoreCase)))
                merged.Add(oldKey);
        }

        _settings.AppOrder = merged;
        SettingsStore.Save(_settings);
        if (IsVisible && WindowState != WindowState.Minimized && TabMixer.IsChecked == true)
            RefreshMixer();
    }

    private void DeviceSettings_RightClick(object sender, MouseButtonEventArgs e)
    {
        if (!_settings.DeviceMenu) return;
        if (sender is not FrameworkElement card) return;
        string? id = card == MasterCard ? _masterDeviceId
            : card == MainMicCard ? _micDeviceId : (card.DataContext as AudioDeviceInfo)?.Id;
        if (!AudioManager.IsValidEndpointId(id)) return;
        e.Handled = true;
        var menu = DeviceSettingsMenu.Create(card, id!, _uiScale);
        menu.IsOpen = true;
    }

    private void Device_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: AudioDeviceInfo device } && device.IsActive && !device.IsDefault)
            HandleSelectDefaultDevice(device.Id);
    }

    private void CommsDevice_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: AudioDeviceInfo device } && device.IsActive)
            HandleSelectCommsDevice(device.Id);
    }

    private void Favorite_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: AudioDeviceInfo device })
            HandleToggleFavorite(device, _currentDeviceFlow);
    }

    private void EnableDevice_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: AudioDeviceInfo device })
            HandleSetDeviceEnabled(device, true);
    }

    private void DisableDevice_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: AudioDeviceInfo device })
            HandleSetDeviceEnabled(device, false);
    }

    private async void Loudness_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: AudioDeviceInfo device })
            await HandleToggleLoudnessAsync(device.Id, device.IsLoudnessEqEnabled);
    }

    private void DragHandle_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: AudioDeviceInfo device } && device.IsActive)
        {
            _dragStartPoint = e.GetPosition(this);
            _dragDevice = device;
            e.Handled = true;
        }
    }

    private void DragHandle_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragDevice == null || _isDraggingItem)
            return;

        Point pos = e.GetPosition(this);
        if (Math.Abs(pos.X - _dragStartPoint.X) < 5 && Math.Abs(pos.Y - _dragStartPoint.Y) < 5)
            return;

        string dragId = _dragDevice.Id;
        _dragDevice = null;
        _isDraggingItem = true;
        try
        {
            var data = new DataObject(DeviceDragFormat, dragId);
            DragDrop.DoDragDrop((DependencyObject)sender, data, DragDropEffects.Move);
        }
        finally
        {
            _isDraggingItem = false;
        }
    }

    private void DeviceCard_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = _isDraggingItem && e.Data.GetDataPresent(DeviceDragFormat, false) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void DeviceCard_Drop(object sender, DragEventArgs e)
    {
        if (!_isDraggingItem || !e.Data.GetDataPresent(DeviceDragFormat, false)) return;
        if (e.Data.GetData(DeviceDragFormat, false) is not string draggedId) return;
        if (sender is not FrameworkElement { DataContext: AudioDeviceInfo target }) return;

        if (!string.Equals(draggedId, target.Id, StringComparison.OrdinalIgnoreCase))
            HandleReorderActiveDevice(_currentDeviceFlow, draggedId, target.Id);

        e.Handled = true;
    }

    private void AppFavorite_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: AppSessionVm vm })
            HandleToggleFavoriteApp(vm.AppKey);
    }

    private void HideApp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: AppSessionVm vm })
            HandleSetAppHidden(vm.AppKey, true);
    }

    private void ShowApp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: AppSessionVm vm })
            HandleSetAppHidden(vm.AppKey, false);
    }

    private void AppDragHandle_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: AppSessionVm vm })
        {
            _dragStartPoint = e.GetPosition(this);
            _dragApp = vm;
            e.Handled = true;
        }
    }

    private void AppDragHandle_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragApp == null || _isDraggingItem)
            return;

        Point pos = e.GetPosition(this);
        if (Math.Abs(pos.X - _dragStartPoint.X) < 5 && Math.Abs(pos.Y - _dragStartPoint.Y) < 5)
            return;

        string dragKey = _dragApp.AppKey;
        _dragApp = null;
        _isDraggingItem = true;
        try
        {
            var data = new DataObject(AppDragFormat, dragKey);
            DragDrop.DoDragDrop((DependencyObject)sender, data, DragDropEffects.Move);
        }
        finally
        {
            _isDraggingItem = false;
        }
    }

    private void AppCard_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = _isDraggingItem && e.Data.GetDataPresent(AppDragFormat, false) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void AppCard_Drop(object sender, DragEventArgs e)
    {
        if (!_isDraggingItem || !e.Data.GetDataPresent(AppDragFormat, false)) return;
        if (e.Data.GetData(AppDragFormat, false) is not string draggedKey) return;
        if (sender is not FrameworkElement { DataContext: AppSessionVm target }) return;

        if (!string.Equals(draggedKey, target.AppKey, StringComparison.OrdinalIgnoreCase))
            HandleReorderApp(draggedKey, target.AppKey);

        e.Handled = true;
    }

    #endregion

    #region System Panels & Safe UAC Elevation

    private static void OpenClassicSoundPanel(int tabIndex)
    {
        int safeTab = tabIndex is >= 0 and <= 3 ? tabIndex : 0;
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, "rundll32.exe"),
                UseShellExecute = false
            };
            psi.ArgumentList.Add("shell32.dll,Control_RunDLL");
            psi.ArgumentList.Add($"mmsys.cpl,,{safeTab}");
            using var panel = Process.Start(psi);
        }
        catch { }
    }

    private static void OpenWindowsSoundSettings()
    {
        try
        {
            using var settings = Process.Start(new ProcessStartInfo
            {
                FileName = "ms-settings:sound",
                UseShellExecute = true
            });
        }
        catch { }
    }

    private async void RestartElevatedForAction(string op, string deviceId, string val)
    {
        if (op is not ("visibility" or "loudness")) return;
        if (val is not ("0" or "1")) return;
        if (!AudioManager.IsValidEndpointId(deviceId)) return;

        SaveWindowPosition();
        SettingsStore.Save(_settings);

        string? processPath = Environment.ProcessPath;
        if (string.IsNullOrEmpty(processPath)) return;

        var psi = new ProcessStartInfo
        {
            FileName = processPath,
            UseShellExecute = true,
            Verb = "runas"
        };

        if (Path.GetFileName(processPath).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase))
        {
            return; // Do not elevate the generic dotnet host.
        }

        psi.ArgumentList.Add("--elevated-op");
        psi.ArgumentList.Add(op);
        psi.ArgumentList.Add(deviceId);
        psi.ArgumentList.Add(val);

        try
        {
            using var child = Process.Start(psi);
            if (child == null) return;
            await child.WaitForExitAsync();
            if (_isExplicitExit) return;
            if (child.ExitCode != 0)
                MessageBox.Show(Loc.Instance.IsEnglish ? "Audio operation failed." : "Не удалось изменить параметры звука.", "AudioSwitch");
            ScheduleSystemAudioRefresh();
        }
        catch (Win32Exception)
        {
            // Пользователь отменил UAC
        }
    }

    #endregion

    #region User Actions — Master, Microphone, Per-App Mixer & Routing

    private void MasterSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isUpdatingUi || _audioManager == null) return;

        int percent = (int)Math.Round(e.NewValue);
        _masterPercent = percent;
        ApplyMasterVisuals(percent, _masterMuted);
        _audioManager.QueueEndpointVolume(_masterDeviceId, percent);
        ScheduleSystemAudioRefresh();
    }

    private void MasterMute_Click(object sender, RoutedEventArgs e)
    {
        if (_audioManager == null) return;
        _audioManager.SetMasterMute(!_masterMuted);
        RefreshMixer();
    }

    private void MainMicSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isUpdatingUi || _audioManager == null) return;

        int percent = (int)Math.Round(e.NewValue);
        _micPercent = percent;
        ApplyMicVisuals(percent, _micMuted);
        _audioManager.QueueEndpointVolume(_micDeviceId, percent);
        ScheduleSystemAudioRefresh();
    }

    private void MainMicMute_Click(object sender, RoutedEventArgs e)
    {
        if (_audioManager == null) return;
        _audioManager.SetCaptureMute(_micDeviceId, !_micMuted);
        RefreshMixer();
    }

    private void OnAppVolumeChangedByUser(AppSessionVm vm, int percent)
    {
        if (_isUpdatingUi || _audioManager == null) return;
        _audioManager.QueueSessionVolume(vm.ProcessId, vm.IsSystemSounds, percent);
        ScheduleSystemAudioRefresh();
    }

    private void AppMute_Click(object sender, RoutedEventArgs e)
    {
        if (_audioManager == null || sender is not Button { DataContext: AppSessionVm vm })
            return;

        _audioManager.SetAppMute(vm.ProcessId, vm.IsSystemSounds, !vm.IsMuted);
        RefreshMixer();
    }

    private void AppRoute_Click(object sender, RoutedEventArgs e)
    {
        if (_audioManager == null || sender is not Button btn || btn.DataContext is not AppSessionVm vm)
            return;

        var activeOutputs = _audioManager.GetActiveRenderDevices(_settings.RenderOrder);
        var menu = new ContextMenu
        {
            Style = (Style)Application.Current.FindResource("DarkContextMenuStyle"),
            PlacementTarget = btn,
            Placement = PlacementMode.Bottom,
            LayoutTransform = new ScaleTransform(_uiScale, _uiScale)
        };

        var itemStyle = (Style)Application.Current.FindResource("DarkMenuItemStyle");

        var defaultItem = new MenuItem
        {
            Header = Loc.Instance.DefaultOption,
            IsChecked = !vm.HasCustomRoute,
            Style = itemStyle
        };
        defaultItem.Click += (_, _) =>
        {
            _audioManager.SetAppOutputDevice(vm.ProcessId, null);
            RefreshMixer();
        };
        menu.Items.Add(defaultItem);

        if (activeOutputs.Count > 0)
        {
            menu.Items.Add(new Separator
            {
                Background = ThemeManager.GetBrush("DividerBrush"),
                Margin = new Thickness(6, 3, 6, 3)
            });

            foreach (var dev in activeOutputs)
            {
                bool isSelected = vm.HasCustomRoute &&
                                  string.Equals(vm.RoutedDeviceId, dev.Id, StringComparison.OrdinalIgnoreCase);

                var item = new MenuItem
                {
                    Header = dev.Title,
                    IsChecked = isSelected,
                    Style = itemStyle
                };
                string targetId = dev.Id;
                item.Click += (_, _) =>
                {
                    _audioManager.SetAppOutputDevice(vm.ProcessId, targetId);
                    RefreshMixer();
                };
                menu.Items.Add(item);
            }
        }

        menu.Closed += (_, _) =>
        {
            menu.Items.Clear();
            menu.PlacementTarget = null;
        };
        menu.IsOpen = true;
    }

    #endregion

    #region Top Bar Controls & Win32 Interop

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!IsLoaded || _applyingScale || _fittingWindow || WindowState != WindowState.Normal) return;
        // A wider shell-managed window or a full-height tile must not be resized
        // back to the natural content height when changing tabs.
        var work = GetCurrentMonitorWorkAreaDip();
        if (e.WidthChanged || e.HeightChanged)
            _externalPlacement = LayoutOrder.IsExternalSize(e.NewSize.Width, e.NewSize.Height, PreferredWidth, work.Height);
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        _tabBottom = null;
        if (!IsLoaded) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (!IsLoaded || !IsVisible || WindowState != WindowState.Normal) return;
            if (SettingsPopup.IsOpen) UpdateSettingsPopupOffset();
            QueueFit();
        });
    }

    private void Maximize_Click(object sender, RoutedEventArgs e)
    {
        SettingsPopup.IsOpen = false;
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private const uint MONITOR_DEFAULTTONULL = 0x00000000;
    private const uint MONITOR_DEFAULTTONEAREST = 0x00000002;
    // Never blit the previous tab at the new window origin.
    private const uint SWP_NOCOPYBITS = 0x0100;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromRect(ref RECT lprc, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    #endregion
}
