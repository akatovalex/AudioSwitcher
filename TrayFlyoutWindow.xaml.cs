using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace AudioSwitch;

public enum TrayFlyoutMode
{
    Mixer,
    Audio
}

public partial class TrayFlyoutWindow : Window
{
    private const double BaseInnerWidth = 350.0;
    private const double OuterBorderMargin = 8.0;
    private const string DeviceDragFormat = "AudioSwitch.TrayDeviceId";
    private const string AppDragFormat = "AudioSwitch.TrayAppKey";

    private readonly MainWindow _controller;
    private readonly ObservableCollection<AppSessionVm> _apps = new();
    private readonly ObservableCollection<AppSessionVm> _hiddenApps = new();
    private readonly Dictionary<uint, float> _peakBuffer = new(16);
    private readonly DispatcherTimer _refreshTimer;
    private readonly DispatcherTimer _meterTimer;

    private TrayFlyoutMode _mode = TrayFlyoutMode.Mixer;
    private TrayIconHost.RECT? _lastAnchorRect;
    private double _uiScale = 1.0;
    private bool _isUpdatingUi;
    private bool _masterMuted;
    private int _masterPercent;
    private bool _masterLoudnessOn;
    private string? _masterDeviceId;
    private double _masterPeak;
    private bool _micMuted;
    private int _micPercent;
    private string? _micDeviceId;
    private double _micPeak;
    private bool _isContextMenuOpen;
    private bool _isDraggingItem;
    private Point _dragStartPoint;
    private AudioDeviceInfo? _dragDevice;
    private AppSessionVm? _dragApp;

    public DateTime LastDeactivatedAt { get; private set; } = DateTime.MinValue;
    public TrayFlyoutMode LastMode => _mode;

    public TrayFlyoutWindow(MainWindow controller)
    {
        _controller = controller;
        InitializeComponent();
        TrayAppsList.ItemsSource = _apps;
        TrayHiddenAppsList.ItemsSource = _hiddenApps;

        _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(850) };
        _refreshTimer.Tick += (_, _) =>
        {
            if (IsVisible && _mode == TrayFlyoutMode.Mixer && Mouse.LeftButton != MouseButtonState.Pressed && !_isContextMenuOpen)
                RefreshContent(reposition: false);
        };

        _meterTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(75) };
        _meterTimer.Tick += (_, _) => UpdateMeters();
    }

    public void OpenFlyout(TrayFlyoutMode mode, double scale, TrayIconHost.RECT? iconRect)
    {
        _mode = mode;
        _uiScale = scale;
        _lastAnchorRect = iconRect;

        FlyoutScaleTransform.ScaleX = scale;
        FlyoutScaleTransform.ScaleY = scale;

        MixerModeGrid.Visibility = mode == TrayFlyoutMode.Mixer ? Visibility.Visible : Visibility.Collapsed;
        AudioModeGrid.Visibility = mode == TrayFlyoutMode.Audio ? Visibility.Visible : Visibility.Collapsed;
        if (mode == TrayFlyoutMode.Audio)
            TrayDisabledExpander.IsExpanded = false;
        else
            TrayHiddenAppsExpander.IsExpanded = false;

        RefreshContent(reposition: true);

        Show();
        PositionNearTray(_lastAnchorRect);
        Activate();

        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
            SetForegroundWindow(hwnd);

        if (mode == TrayFlyoutMode.Mixer)
        {
            _refreshTimer.Start();
            _meterTimer.Start();
        }
        else
        {
            _refreshTimer.Stop();
            _meterTimer.Stop();
        }
    }

    public void HideFlyout()
    {
        _refreshTimer.Stop();
        _meterTimer.Stop();
        _dragDevice = null;
        _dragApp = null;
        _micPeak = 0;
        _masterPeak = 0;
        TrayMicMeterTransform.ScaleX = 0;
        TrayMasterMeterTransform.ScaleX = 0;

        bool wasVisible = IsVisible;
        if (wasVisible)
            Hide();

        _apps.Clear();
        _hiddenApps.Clear();
        _peakBuffer.Clear();
        TrayActiveDevicesList.ItemsSource = null;
        TrayOfflineFavoritesList.ItemsSource = null;
        TrayOtherDisabledList.ItemsSource = null;

        if (wasVisible)
            _controller.OnTrayFlyoutHidden();
    }

    public void RefreshIfVisible(double scale)
    {
        _uiScale = scale;
        FlyoutScaleTransform.ScaleX = scale;
        FlyoutScaleTransform.ScaleY = scale;

        if (!IsVisible) return;

        for (int i = 0; i < _apps.Count; i++)
            _apps[i].NotifyThemeOrLanguageChanged();
        for (int i = 0; i < _hiddenApps.Count; i++)
            _hiddenApps[i].NotifyThemeOrLanguageChanged();

        RefreshContent(reposition: true);
    }

    public void RefreshContent(bool reposition)
    {
        var audio = _controller.AudioManagerInstance;
        if (audio == null) return;

        if (_mode == TrayFlyoutMode.Mixer)
            RefreshMixer(audio);
        else
            RefreshAudioDevices(audio);

        if (reposition)
            PositionNearTray(_lastAnchorRect);
    }

    private void UpdateMeters()
    {
        var audio = _controller.AudioManagerInstance;
        if (!IsVisible || _mode != TrayFlyoutMode.Mixer || audio == null)
            return;

        // 1. Живой уровень микрофона
        if (TrayMicSection.Visibility == Visibility.Visible)
        {
            float rawMic = (_micMuted || _micPercent <= 0)
                ? 0f
                : audio.GetEndpointPeakLevel(EDataFlow.eCapture, _micDeviceId);
            _micPeak = SmoothPeak(_micPeak, rawMic);
            TrayMicMeterTransform.ScaleX = _micPeak;
            TrayMicCard.BorderBrush = _micPeak > 0.015
                ? ThemeManager.GetBrush("CommsAccentBrush")
                : ThemeManager.GetBrush("CardBorderBrush");
        }

        // 2. Живой уровень общего вывода
        float rawMaster = (_masterMuted || _masterPercent <= 0)
            ? 0f
            : audio.GetEndpointPeakLevel(EDataFlow.eRender, _masterDeviceId);
        _masterPeak = SmoothPeak(_masterPeak, rawMaster);
        TrayMasterMeterTransform.ScaleX = _masterPeak;
        TrayMasterCard.BorderBrush = _masterPeak > 0.015
            ? ThemeManager.GetBrush("AccentSoftBorderBrush")
            : ThemeManager.GetBrush("CardBorderBrush");

        // 3. Живые уровни приложений (кэшированные метры без пересоздания COM)
        bool updateHidden = TrayHiddenAppsExpander.IsExpanded && _hiddenApps.Count > 0;
        if (_apps.Count > 0 || updateHidden)
        {
            audio.GetSessionPeakLevels(_peakBuffer);
            for (int i = 0; i < _apps.Count; i++)
            {
                var app = _apps[i];
                float peak = _peakBuffer.TryGetValue(app.ProcessId, out float p) ? p : 0f;
                app.UpdatePeakLevel(peak);
            }

            if (updateHidden)
            {
                for (int i = 0; i < _hiddenApps.Count; i++)
                {
                    var app = _hiddenApps[i];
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

    private void RefreshMixer(AudioManager audio)
    {
        _isUpdatingUi = true;
        try
        {
            // 1. Активный микрофон
            var mic = audio.GetDefaultCaptureVolume();
            _micMuted = mic.IsMuted;
            _micPercent = mic.VolumePercent;
            _micDeviceId = mic.HasDevice ? mic.DeviceId : null;
            TrayMicSection.Visibility = mic.HasDevice ? Visibility.Visible : Visibility.Collapsed;
            if (mic.HasDevice)
            {
                TrayMicDeviceName.Text = mic.DeviceTitle;
                TrayMicSlider.Value = mic.VolumePercent;
                ApplyMicVisuals(mic.VolumePercent, mic.IsMuted);
            }

            // 2. Общая громкость + выравнивание громкости
            var master = audio.GetMasterVolume(includeLoudness: true);
            _masterMuted = master.IsMuted;
            _masterPercent = master.VolumePercent;
            _masterDeviceId = master.HasDevice ? master.DeviceId : null;
            _masterLoudnessOn = master.IsLoudnessEqEnabled;

            TrayMasterDeviceName.Text = master.DeviceTitle;
            TrayMasterSlider.Value = master.VolumePercent;
            ApplyMasterVisuals(master.VolumePercent, master.IsMuted);
            UpdateMasterLoudnessVisual(master.HasDevice, master.IsLoudnessEqEnabled);

            // 3. Приложения (видимые + скрытые)
            var settings = _controller.Settings;
            var activeOutputs = audio.GetActiveRenderDevices(settings.RenderOrder);
            var groups = audio.GetAppSessionGroups(
                activeOutputs,
                settings.FavoriteApps,
                settings.HiddenApps,
                settings.AppOrder,
                cacheMeters: true);

            SyncAppCollection(_apps, groups.Visible);
            SyncAppCollection(_hiddenApps, groups.Hidden);

            TrayNoAppsText.Visibility = (_apps.Count == 0 && _hiddenApps.Count == 0)
                ? Visibility.Visible
                : Visibility.Collapsed;
            TrayHiddenAppsExpander.Visibility = _hiddenApps.Count > 0
                ? Visibility.Visible
                : Visibility.Collapsed;
            TrayHiddenAppsHeaderText.Text = Loc.Instance.FormatHiddenAppsHeader(_hiddenApps.Count);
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

    private void ApplyMicVisuals(int percent, bool isMuted)
    {
        bool effMuted = isMuted || percent <= 0;
        TrayMicPercentText.Text = effMuted ? Loc.Instance.MutedLabel : $"{percent}%";
        TrayMicSlider.Foreground = effMuted
            ? ThemeManager.GetBrush("TextSubtleBrush")
            : ThemeManager.GetBrush("CommsAccentBrush");
        TrayMicMuteIcon.Data = effMuted
            ? IconAssets.MicOffGeometry
            : IconAssets.MicOnGeometry;
        TrayMicFillClip.Rect = SafeClipRect(IconAssets.CreateMicFillClipRect(percent, isMuted));
    }

    private void ApplyMasterVisuals(int percent, bool isMuted)
    {
        bool effMuted = isMuted || percent <= 0;
        TrayMasterPercentText.Text = effMuted ? Loc.Instance.MutedLabel : $"{percent}%";
        TrayMasterSlider.Foreground = effMuted
            ? ThemeManager.GetBrush("TextSubtleBrush")
            : ThemeManager.GetBrush("AccentBrush");
        TrayMasterMuteIcon.Data = effMuted
            ? IconAssets.SpeakerOffGeometry
            : IconAssets.SpeakerOnGeometry;
        TrayMasterFillClip.Rect = SafeClipRect(IconAssets.CreateSpeakerFillClipRect(percent, isMuted));
    }

    private void UpdateMasterLoudnessVisual(bool hasDevice, bool enabled)
    {
        TrayMasterLoudnessBtn.Visibility = hasDevice ? Visibility.Visible : Visibility.Collapsed;
        TrayMasterLoudnessBtn.ToolTip = enabled
            ? Loc.Instance.LoudnessOnTooltip
            : Loc.Instance.LoudnessOffTooltip;
        TrayMasterLoudnessBtn.Background = enabled
            ? ThemeManager.GetBrush("AccentSoftBgBrush")
            : Brushes.Transparent;
        TrayMasterLoudnessPath.Stroke = enabled
            ? ThemeManager.GetBrush("AccentBrush")
            : ThemeManager.GetBrush("TextSubtleBrush");
    }

    private void RefreshAudioDevices(AudioManager audio)
    {
        var groups = audio.GetDeviceGroups(
            EDataFlow.eRender,
            _controller.Settings.Favorites,
            _controller.Settings.RenderOrder);

        TrayActiveDevicesList.ItemsSource = groups.Active;
        TrayNoActiveDevicesText.Visibility = groups.Active.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        TrayOfflineFavoritesList.ItemsSource = groups.OfflineFavorites;
        TrayOfflineFavoritesSection.Visibility = groups.OfflineFavorites.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        TrayOtherDisabledList.ItemsSource = groups.OtherDisabled;
        TrayDisabledExpander.Visibility = groups.OtherDisabled.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        TrayDisabledHeaderText.Text = Loc.Instance.FormatDisabledHeader(groups.OtherDisabled.Count);
    }

    private void PositionNearTray(TrayIconHost.RECT? iconRect)
    {
        POINT anchorPx;
        if (iconRect is { } r)
            anchorPx = new POINT { X = (r.Left + r.Right) / 2, Y = (r.Top + r.Bottom) / 2 };
        else
            GetCursorPos(out anchorPx);

        IntPtr hMon = MonitorFromPoint(anchorPx, MONITOR_DEFAULTTONEAREST);
        var monInfo = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        bool hasMon = hMon != IntPtr.Zero && GetMonitorInfo(hMon, ref monInfo);

        double dpiScale = GetMonitorDpiScale(hMon);

        Rect workDip = hasMon
            ? new Rect(
                monInfo.rcWork.Left / dpiScale,
                monInfo.rcWork.Top / dpiScale,
                (monInfo.rcWork.Right - monInfo.rcWork.Left) / dpiScale,
                (monInfo.rcWork.Bottom - monInfo.rcWork.Top) / dpiScale)
            : SystemParameters.WorkArea;

        double targetW = Math.Min(Math.Round(BaseInnerWidth * _uiScale + OuterBorderMargin), Math.Max(300, workDip.Width - 16));
        double maxH = Math.Max(260, workDip.Height - 16);

        double baseInnerH;
        if (_mode == TrayFlyoutMode.Mixer)
        {
            int visibleApps = _apps.Count;
            int hiddenExpanded = TrayHiddenAppsExpander.IsExpanded ? _hiddenApps.Count : 0;
            double micBlockH = TrayMicSection.Visibility == Visibility.Visible ? 84 : 0;
            double hiddenHeaderH = TrayHiddenAppsExpander.Visibility == Visibility.Visible ? 34 : 0;
            double appsH = visibleApps > 0 ? visibleApps * 62 : (hiddenHeaderH > 0 ? 4 : 46);

            baseInnerH = 166 + micBlockH + appsH + hiddenHeaderH + hiddenExpanded * 60;
        }
        else
        {
            int activeCount = TrayActiveDevicesList.Items.Count;
            int favCount = TrayOfflineFavoritesList.Items.Count;
            int disabledCount = TrayDisabledExpander.IsExpanded ? TrayOtherDisabledList.Items.Count : 0;

            baseInnerH = 74
                         + Math.Max(1, activeCount) * 56
                         + (favCount > 0 ? 30 + favCount * 50 : 0)
                         + (TrayDisabledExpander.Visibility == Visibility.Visible ? 36 + disabledCount * 50 : 0);
        }

        double minH = Math.Min(maxH, Math.Round(210 * _uiScale + OuterBorderMargin));
        double targetH = Math.Clamp(Math.Round(baseInnerH * _uiScale + OuterBorderMargin), minH, maxH);

        Width = targetW;
        Height = targetH;

        double anchorXDip = anchorPx.X / dpiScale;
        double anchorYDip = anchorPx.Y / dpiScale;

        double left = Math.Clamp(anchorXDip - targetW / 2.0, workDip.Left + 4, Math.Max(workDip.Left + 4, workDip.Right - targetW - 4));
        bool anchorInUpperHalf = anchorYDip < workDip.Top + workDip.Height / 2.0;
        double top = anchorInUpperHalf
            ? workDip.Top + 4
            : Math.Max(workDip.Top + 4, workDip.Bottom - targetH - 4);

        Left = left;
        Top = top;
    }

    private double GetMonitorDpiScale(IntPtr hMon)
    {
        if (hMon != IntPtr.Zero)
        {
            try
            {
                if (GetDpiForMonitor(hMon, MDT_EFFECTIVE_DPI, out uint dpiX, out _) == 0 && dpiX >= 72)
                    return dpiX / 96.0;
            }
            catch { }
        }

        var dpi = VisualTreeHelper.GetDpi(this);
        return dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
    }

    #region Window & Footer Events

    private void Window_Deactivated(object? sender, EventArgs e)
    {
        if (_isContextMenuOpen || _isDraggingItem)
            return;

        LastDeactivatedAt = DateTime.UtcNow;
        HideFlyout();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            HideFlyout();
            e.Handled = true;
        }
    }

    private void TrayDisabledExpander_Changed(object sender, RoutedEventArgs e)
    {
        if (IsVisible && _mode == TrayFlyoutMode.Audio)
            PositionNearTray(_lastAnchorRect);
    }

    private void TrayHiddenAppsExpander_Changed(object sender, RoutedEventArgs e)
    {
        if (IsVisible && _mode == TrayFlyoutMode.Mixer)
            PositionNearTray(_lastAnchorRect);
    }

    private void OpenMainWindow_Click(object sender, RoutedEventArgs e)
    {
        HideFlyout();
        _controller.ShowMainWindow();
    }

    private void Exit_Click(object sender, RoutedEventArgs e)
    {
        HideFlyout();
        _controller.HandleExitApplication();
    }

    #endregion

    #region Mixer, Microphone, Master Loudness & App Actions

    private void MicSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        var audio = _controller.AudioManagerInstance;
        if (_isUpdatingUi || audio == null) return;

        int percent = (int)Math.Round(e.NewValue);
        _micPercent = percent;
        ApplyMicVisuals(percent, _micMuted);
        audio.SetCaptureVolume(_micDeviceId, percent);
        _controller.NotifyExternalAudioChange();
    }

    private void MicMute_Click(object sender, RoutedEventArgs e)
    {
        var audio = _controller.AudioManagerInstance;
        if (audio == null) return;

        audio.SetCaptureMute(_micDeviceId, !_micMuted);
        RefreshContent(reposition: false);
        _controller.NotifyExternalAudioChange();
    }

    private void MasterSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        var audio = _controller.AudioManagerInstance;
        if (_isUpdatingUi || audio == null) return;

        int percent = (int)Math.Round(e.NewValue);
        _masterPercent = percent;
        ApplyMasterVisuals(percent, _masterMuted);
        audio.SetMasterVolume(percent);
        _controller.NotifyExternalAudioChange();
    }

    private void MasterMute_Click(object sender, RoutedEventArgs e)
    {
        var audio = _controller.AudioManagerInstance;
        if (audio == null) return;

        audio.SetMasterMute(!_masterMuted);
        RefreshContent(reposition: false);
        _controller.NotifyExternalAudioChange();
    }

    private async void MasterLoudness_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_masterDeviceId))
            return;

        bool nextState = !_masterLoudnessOn;
        _masterLoudnessOn = nextState;
        UpdateMasterLoudnessVisual(true, nextState);

        await _controller.HandleToggleLoudnessAsync(_masterDeviceId, !nextState);
        if (IsVisible && _mode == TrayFlyoutMode.Mixer)
            RefreshContent(reposition: false);
    }

    private void OnAppVolumeChangedByUser(AppSessionVm vm, int percent)
    {
        var audio = _controller.AudioManagerInstance;
        if (_isUpdatingUi || audio == null) return;

        audio.SetAppVolume(vm.ProcessId, vm.IsSystemSounds, percent);
        _controller.NotifyExternalAudioChange();
    }

    private void AppMute_Click(object sender, RoutedEventArgs e)
    {
        var audio = _controller.AudioManagerInstance;
        if (audio == null || sender is not Button { DataContext: AppSessionVm vm })
            return;

        audio.SetAppMute(vm.ProcessId, vm.IsSystemSounds, !vm.IsMuted);
        RefreshContent(reposition: false);
        _controller.NotifyExternalAudioChange();
    }

    private void AppFavorite_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: AppSessionVm vm })
        {
            _controller.HandleToggleFavoriteApp(vm.AppKey);
            RefreshContent(reposition: false);
        }
    }

    private void HideApp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: AppSessionVm vm })
        {
            _controller.HandleSetAppHidden(vm.AppKey, true);
            RefreshContent(reposition: true);
        }
    }

    private void ShowApp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: AppSessionVm vm })
        {
            _controller.HandleSetAppHidden(vm.AppKey, false);
            RefreshContent(reposition: true);
        }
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
        {
            _controller.HandleReorderApp(draggedKey, target.AppKey);
            RefreshContent(reposition: false);
        }

        e.Handled = true;
    }

    private void AppRoute_Click(object sender, RoutedEventArgs e)
    {
        var audio = _controller.AudioManagerInstance;
        if (audio == null || sender is not Button btn || btn.DataContext is not AppSessionVm vm)
            return;

        var activeOutputs = audio.GetActiveRenderDevices(_controller.Settings.RenderOrder);
        var menu = new ContextMenu
        {
            Style = (Style)Application.Current.FindResource("DarkContextMenuStyle"),
            PlacementTarget = btn,
            Placement = PlacementMode.Top,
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
            audio.SetAppOutputDevice(vm.ProcessId, null);
            RefreshContent(reposition: false);
            _controller.NotifyExternalAudioChange();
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
                    audio.SetAppOutputDevice(vm.ProcessId, targetId);
                    RefreshContent(reposition: false);
                    _controller.NotifyExternalAudioChange();
                };
                menu.Items.Add(item);
            }
        }

        _isContextMenuOpen = true;
        menu.Closed += (_, _) =>
        {
            _isContextMenuOpen = false;
            menu.Items.Clear();
            menu.PlacementTarget = null;
        };
        menu.IsOpen = true;
    }

    #endregion

    #region Audio Device Actions & Dedicated Handle Drag-Reorder

    private void Device_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: AudioDeviceInfo device } && device.IsActive && !device.IsDefault)
        {
            _controller.HandleSelectDefaultDevice(device.Id);
            RefreshContent(reposition: false);
        }
    }

    private void CommsDevice_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: AudioDeviceInfo device } && device.IsActive)
        {
            _controller.HandleSelectCommsDevice(device.Id);
            RefreshContent(reposition: false);
        }
    }

    private async void Loudness_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: AudioDeviceInfo device })
        {
            await _controller.HandleToggleLoudnessAsync(device.Id, device.IsLoudnessEqEnabled);
            if (IsVisible && _mode == TrayFlyoutMode.Audio)
                RefreshContent(reposition: false);
        }
    }

    private void DisableDevice_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: AudioDeviceInfo device })
        {
            _controller.HandleSetDeviceEnabled(device, false);
            RefreshContent(reposition: true);
        }
    }

    private void EnableDevice_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: AudioDeviceInfo device })
        {
            _controller.HandleSetDeviceEnabled(device, true);
            RefreshContent(reposition: true);
        }
    }

    private void Favorite_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: AudioDeviceInfo device })
        {
            _controller.HandleToggleFavorite(device, EDataFlow.eRender);
            RefreshContent(reposition: true);
        }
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
        {
            _controller.HandleReorderActiveDevice(EDataFlow.eRender, draggedId, target.Id);
            RefreshContent(reposition: false);
        }

        e.Handled = true;
    }

    #endregion

    #region Win32 Interop

    private const uint MONITOR_DEFAULTTONEAREST = 0x00000002;
    private const int MDT_EFFECTIVE_DPI = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X, Y;
    }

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
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    #endregion
}