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
    private const double BaseInnerWidth = 350.0;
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
    internal bool VolumeBusy => (Mouse.Captured is VolumeSlider slider && slider != ScaleSlider) || _audioManager?.IsWritingVolume == true;
    private EDataFlow _currentDeviceFlow = EDataFlow.eRender;

    private bool _isUpdatingUi;
    private bool _masterMuted;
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

        _mixerTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(850) };
        _mixerTimer.Tick += (_, _) =>
        {
            if (IsVisible && WindowState != WindowState.Minimized && Mouse.LeftButton != MouseButtonState.Pressed)
                RefreshMixer();
        };

        _meterTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(75) };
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
            _invalidateDevices = true;
            ScheduleSystemAudioRefresh();
        });
        _audioManager.DevicesChanged += _devicesChangedHandler;

        ThemeManager.ThemeChanged += OnThemeChanged;
        Loc.Instance.LanguageChanged += OnLanguageChanged;


        _trayFlyout = new TrayFlyoutWindow(this);
        _trayIconHost = new TrayIconHost(Dispatcher, SelectedIcon);
        _trayIconHost.LeftClick += OnTrayLeftClick;
        _trayIconHost.RightClick += OnTrayRightClick;
        _trayIconHost.MiddleOrDoubleClick += ShowMainWindow;
        _trayIconHost.WheelSteps += OnTrayWheelSteps;
        _trayIconHost.SystemThemeOrWallpaperChanged += OnSystemThemeOrWallpaperChanged;

        UpdateTrayVisuals();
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
        bool mainIdle = !IsVisible || WindowState == WindowState.Minimized;
        bool flyoutIdle = _trayFlyout == null || !_trayFlyout.IsVisible;
        if (!mainIdle || !flyoutIdle)
            return;

        _idleTrimTimer.Stop();
        _idleTrimTimer.Start();
    }

    public void OnTrayFlyoutHidden()
    {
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

        _mixerTimer.Stop();
        _meterTimer.Stop();
        _audioChangeDebounceTimer.Stop();
        _themeRefreshDebounceTimer.Stop();
        _idleTrimTimer.Stop();

        SaveWindowPosition();
        SettingsStore.Save(_settings);

        ThemeManager.ThemeChanged -= OnThemeChanged;
        Loc.Instance.LanguageChanged -= OnLanguageChanged;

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
            _trayIconHost.MiddleOrDoubleClick -= ShowMainWindow;
            _trayIconHost.WheelSteps -= OnTrayWheelSteps;
            _trayIconHost.SystemThemeOrWallpaperChanged -= OnSystemThemeOrWallpaperChanged;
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
        UpdateTrayVisuals();

        if (IsVisible && WindowState != WindowState.Minimized)
            RefreshMixer();

        if (_trayFlyout?.IsVisible == true)
            _trayFlyout.RefreshContent(reposition: false);
    }

    private void OnSystemThemeOrWallpaperChanged()
    {
        _themeRefreshDebounceTimer.Stop();
        _themeRefreshDebounceTimer.Start();
    }

    internal void ScheduleSystemAudioRefresh()
    {
        if (_isExplicitExit) return;
        _audioChangeDebounceTimer.Stop();
        _audioChangeDebounceTimer.Start();
    }

    private void ProcessDebouncedSystemAudioChange()
    {
        if (_isExplicitExit) return;
        if (VolumeBusy) { ScheduleSystemAudioRefresh(); return; }
        if (_invalidateDevices)
        {
            _invalidateDevices = false;
            _audioManager?.InvalidateDeviceCache();
        }
        UpdateTrayVisuals();

        if (IsVisible && WindowState != WindowState.Minimized)
            RefreshCurrentView();

        if (_trayFlyout?.IsVisible == true)
            _trayFlyout.RefreshContent(reposition: false);
    }

    public void NotifyExternalAudioChange()
    {
        UpdateTrayVisuals();
        if (IsVisible && WindowState != WindowState.Minimized)
            RefreshMixer();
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
        var state = (kind, _masterPercent, _masterMuted, showMicDot,
            Accent: IconAssets.GetAccentColor(), Dot: IconAssets.GetMicColor(), Ink: TrayIconHost.ResolveTaskbarOutlineColor());
        if (_windowIconState != state)
        {
            if (kind != IconKind.Classic || _windowIconState?.Kind != kind)
                Icon = AppIcons.Image(kind, state.Ink, 48, _masterPercent, _masterMuted, showMicDot);
            _windowIconState = state;
        }
        _trayIconHost.UpdateState(
            kind,
            tooltip,
            _masterPercent,
            _masterMuted,
            state.Accent,
            showMicDot,
            state.Dot,
            state.Ink);
    }

    #endregion

    #region Lifecycle, Timers, Position, Scaling & Auto-Height

    private void Window_SourceInitialized(object? sender, EventArgs e)
    {
        if (_settings.WindowX is not int x || _settings.WindowY is not int y)
            return;

        var probe = new RECT { Left = x + 40, Top = y + 20, Right = x + 220, Bottom = y + 120 };
        if (MonitorFromRect(ref probe, MONITOR_DEFAULTTONULL) != IntPtr.Zero)
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
        }
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        ApplyUiScale(_uiScale, clampToMonitor: true);
        RefreshCurrentView();
        UpdateMainTimers();
    }

    private void Window_StateChanged(object? sender, EventArgs e)
    {
        UpdateMainTimers();
        if (IsVisible && WindowState != WindowState.Minimized)
        {
            _idleTrimTimer.Stop();
            RefreshCurrentView();
        }
        else if (WindowState == WindowState.Minimized)
        {
            if (_trayFlyout?.IsVisible != true)
                _audioManager?.ReleaseMeterCache();
            ScheduleIdleMemoryTrim();
        }
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        SaveWindowPosition();
        SettingsStore.Save(_settings);

        if (!_isExplicitExit && _settings.MinimizeToTrayOnClose)
        {
            e.Cancel = true;
            HideMainWindowToTray();
            return;
        }

        if (!_isExplicitExit)
        {
            e.Cancel = true;
            Dispatcher.BeginInvoke(HandleExitApplication);
        }
    }

    private void HideMainWindowToTray()
    {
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
        bool shouldRunMixerTimers = IsLoaded && IsVisible && WindowState != WindowState.Minimized;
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
        float rawMaster = (MasterCard.Visibility != Visibility.Visible || _masterMuted || _masterPercent <= 0)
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
            float rawMic = (_micMuted || _micPercent <= 0)
                ? 0f
                : _audioManager.GetEndpointPeakLevel(EDataFlow.eCapture, _micDeviceId);
            _micPeak = SmoothPeak(_micPeak, rawMic);
            MainMicMeterTransform.ScaleX = _micPeak;
            MainMicCard.BorderBrush = _micPeak > 0.015
                ? ThemeManager.GetBrush("CommsAccentBrush")
                : ThemeManager.GetBrush("CardBorderBrush");
        }

        if (TabMixer.IsChecked != true) return;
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

        double targetWidth = Math.Round(BaseInnerWidth * scale + OuterBorderMargin);
        double targetMinHeight = Math.Round(150 * scale + OuterBorderMargin);

        if (clampToMonitor && IsLoaded)
        {
            var work = GetCurrentMonitorWorkAreaDip();
            double maxW = Math.Max(300, work.Width - 16);
            double maxMinH = Math.Max(260, work.Height - 16);
            targetWidth = Math.Min(targetWidth, maxW);
            targetMinHeight = Math.Min(targetMinHeight, maxMinH);
        }

        MinWidth = targetWidth;
        MaxWidth = targetWidth;
        Width = targetWidth;
        MinHeight = targetMinHeight;

        if (!IsLoaded)
            return;

        FitContent();

        if (clampToMonitor && WindowState == WindowState.Normal)
        {
            var work = GetCurrentMonitorWorkAreaDip();
            if (Left + Width > work.Right - 4)
                Left = Math.Max(work.Left + 4, work.Right - Width - 4);
            if (Top + Height > work.Bottom - 4)
                Top = Math.Max(work.Top + 4, work.Bottom - Height - 4);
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
        Height = Math.Clamp(Height + e.VerticalChange, MinHeight, maxH);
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
    }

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
        AlwaysOnTopCheck.IsChecked = _settings.AlwaysOnTop;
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

    private void OnThemeChanged()
    {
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
        if (!IsLoaded) return;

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

        if (TabMixer.IsChecked == true)
            RefreshMixer();
        else
            RefreshDevices();
    }

    private void RefreshDevices()
    {
        if (_audioManager == null) return;

        RefreshMixer();
        var order = _currentDeviceFlow == EDataFlow.eCapture ? _settings.CaptureOrder : _settings.RenderOrder;
        var groups = _audioManager.GetDeviceGroups(_currentDeviceFlow, _settings.Favorites, order);

        ActiveDevicesList.ItemsSource = groups.Active;
        NoActiveDevicesText.Visibility = groups.Active.Count == 0 ? Visibility.Visible : Visibility.Collapsed;


        OtherDisabledList.ItemsSource = groups.Disabled;
        DisabledExpander.Visibility = groups.Disabled.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        DisabledHeaderText.Text = Loc.Instance.FormatDisabledHeader(groups.Disabled.Count);

        FitContent();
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
        if (_fitQueued || !IsVisible || _manualHeightOverride) return;
        _fitQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            _fitQueued = false;
            FitContent();
        });
    }

    internal double MeasureTabHeight(double limit)
    {
        bool mixer = MixerView.Visibility == Visibility.Visible;
        return ContentHeight.Measure(MainCardBorder, AudioBody, mixer ? AppStack : DeviceStack,
            mixer ? AppsHeading : null, MasterCard, MainMicSection, Width, _uiScale, MinHeight, limit,
            barHeight: RootContentGrid.RowDefinitions[Grid.GetRow(TopBarBorder)].Height.Value,
            deviceHeight: mixer ? null : ContentHeight.Devices(ActiveDevicesList, OtherDisabledList,
                DisabledExpander, NoActiveDevicesText));
    }

    private void FitContent()
    {
        if (_manualHeightOverride || !IsLoaded || !IsVisible || WindowState != WindowState.Normal) return;
        var work = GetCurrentMonitorWorkAreaDip();
        double target = MeasureTabHeight(work.Height - 8);
        // Keep height and position on the same pixel grid at 125% and 150% DPI.
        if (_settings.ReverseOrder && _tabBottom.HasValue)
        {
            double scale = VisualTreeHelper.GetDpi(this).DpiScaleY;
            target = Math.Ceiling(target * scale) / scale;
        }
        var placement = LayoutOrder.Place(Top, _settings.ReverseOrder ? _tabBottom : null,
            target, MinHeight, work.Top, work.Bottom);
        if (!double.IsFinite(Top) || Math.Abs(Top - placement.Top) > .01) Top = placement.Top;
        if (Math.Abs(Height - placement.Height) > .01) Height = placement.Height;
    }

    private void RefreshMixer()
    {
        if (_audioManager == null || VolumeBusy) return;

        _isUpdatingUi = true;
        try
        {
            // 1. Общая громкость
            var master = _audioManager.GetMasterVolume(includeLoudness: false);
            _masterMuted = master.IsMuted;
            _masterPercent = master.VolumePercent;
            _masterDeviceId = master.HasDevice ? master.DeviceId : null;
            _masterDeviceTitle = master.DeviceTitle;

            MasterDeviceName.Text = master.DeviceTitle;
            MasterCard.Visibility = TabInput.IsChecked == true ? Visibility.Collapsed : Visibility.Visible;
            MasterCard.IsEnabled = master.HasDevice;
            MasterSlider.Value = master.VolumePercent;
            ApplyMasterVisuals(master.VolumePercent, master.IsMuted);

            // 2. Активный микрофон
            var mic = _audioManager.GetDefaultCaptureVolume();
            _micHasDevice = mic.HasDevice;
            _micMuted = mic.IsMuted;
            _micPercent = mic.VolumePercent;
            _micDeviceId = mic.HasDevice ? mic.DeviceId : null;
            _micDeviceTitle = mic.HasDevice ? mic.DeviceTitle : string.Empty;
            MainMicSection.Visibility = TabInput.IsChecked == true || (TabMixer.IsChecked == true && mic.HasDevice)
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

            if (TabMixer.IsChecked != true) return;

            // 3. Приложения (видимые + скрытые)
            var activeOutputs = _audioManager.GetActiveRenderDevices(_settings.RenderOrder);
            var groups = _audioManager.GetAppSessionGroups(
                activeOutputs,
                _settings.FavoriteApps,
                _settings.HiddenApps,
                _settings.AppOrder,
                cacheMeters: true);

            SyncAppCollection(_appSessions, groups.Visible);
            SyncAppCollection(_hiddenAppSessions, groups.Hidden);

            NoAppsText.Visibility = (_appSessions.Count == 0 && _hiddenAppSessions.Count == 0)
                ? Visibility.Visible
                : Visibility.Collapsed;
            MainHiddenAppsExpander.Visibility = _hiddenAppSessions.Count > 0
                ? Visibility.Visible
                : Visibility.Collapsed;
            MainHiddenAppsHeaderText.Text = Loc.Instance.FormatHiddenAppsHeader(_hiddenAppSessions.Count);

            FitContent();
        }
        finally
        {
            _isUpdatingUi = false;
        }
    }

    private void SyncAppCollection(ObservableCollection<AppSessionVm> target, List<AppSessionSnapshot> snapshots)
    {
        var aliveKeys = new HashSet<uint>(snapshots.Count);
        for (int i = 0; i < snapshots.Count; i++)
            aliveKeys.Add(snapshots[i].ProcessId);

        for (int i = target.Count - 1; i >= 0; i--)
        {
            if (!aliveKeys.Contains(target[i].ProcessId))
                target.RemoveAt(i);
        }

        for (int i = 0; i < snapshots.Count; i++)
        {
            var snap = snapshots[i];
            var existing = target.FirstOrDefault(v => v.ProcessId == snap.ProcessId);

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
        var order = LayoutOrder.For(reverse, TabInput.IsChecked == true);
        Grid.SetRow(TopBarBorder, order.Bar);
        Grid.SetRow(AudioBody, 1 - order.Bar);
        RootContentGrid.RowDefinitions[order.Bar].Height = new GridLength(48);
        RootContentGrid.RowDefinitions[1 - order.Bar].Height = new GridLength(1, GridUnitType.Star);
        TopBarBorder.CornerRadius = reverse ? new(0, 0, 14, 14) : new(14, 14, 0, 0);
        TopBarBorder.BorderThickness = reverse ? new(0, 1, 0, 0) : new(0, 0, 0, 1);
        Grid.SetRow(MasterCard, order.Speaker);
        Grid.SetRow(MainMicSection, order.Microphone);
        MasterCard.Visibility = TabInput.IsChecked == true ? Visibility.Collapsed : Visibility.Visible;
        MainMicSection.Visibility = TabInput.IsChecked == true || (TabMixer.IsChecked == true && _micHasDevice)
            ? Visibility.Visible : Visibility.Collapsed;
        MainMicHeading.Visibility = TabMixer.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        // The last list item already includes its own bottom spacing.
        MasterCard.Margin = new Thickness(0, 0, 0, order.Speaker == 0 ? 6 : 0);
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

    private void AlwaysOnTop_Changed(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingUi) return;

        _settings.AlwaysOnTop = AlwaysOnTopCheck.IsChecked == true;
        Topmost = _settings.AlwaysOnTop;
        SettingsStore.Save(_settings);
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
            _settings.RenderOrder = merged;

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

    private void TopBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            SettingsPopup.IsOpen = false;
            _tabBottom = null;
            DragMove();
            SaveWindowPosition();
            SettingsStore.Save(_settings);
        }
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private const uint MONITOR_DEFAULTTONULL = 0x00000000;
    private const uint MONITOR_DEFAULTTONEAREST = 0x00000002;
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