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
    Audio,
    Microphones,
    Mini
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
    private readonly HashSet<uint> _visiblePeaks=new();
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
    internal double MonitorHeight { get; private set; } = SystemParameters.WorkArea.Height;
    public TrayFlyoutMode LastMode => _mode;

    public TrayFlyoutWindow(MainWindow controller)
    {
        _controller = controller;
        InitializeComponent();
        _tabs=new TabLayout(NavHost,NavMixer,NavAudio,NavMicrophones,TrayMini);
        _controller.SetupMenus(this);
        Closed+=(_,_)=>_glass?.Dispose();
        TrayMedia.TraySurface=true;
        TrayMedia.SetPlace(PlayerPlace.TrayMixer);
        TrayMedia.SetEdge(true);
        TrayMedia.AlignAction(TrayMasterLoudnessBtn,TrayMasterCard,TrayMasterHeader,TrayMasterVolumeRow);
        TrayMasterActions.SizeChanged+=ListSizeChanged;
        SetMedia();
        TrayAppsList.ItemsSource = _apps;
        TrayHiddenAppsList.ItemsSource = _hiddenApps;

        _refreshTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(850) };
        _refreshTimer.Tick += (_, _) =>
        {
            if (!IsVisible || Mouse.LeftButton == MouseButtonState.Pressed || _isContextMenuOpen || _controller.VolumeBusy) return;
            if (_controller.AudioManagerInstance is { } audio) RefreshMixer(audio);
        };

        _meterTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(75) };
        _meterTimer.Tick += (_, _) => { if (Mouse.Captured is not VolumeSlider) UpdateMeters(); };
    }

    protected override void OnDpiChanged(DpiScale oldDpi,DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi,newDpi);
        DisplayInfo.Clear();
        if (IsVisible) Dispatcher.BeginInvoke(DispatcherPriority.Loaded,_controller.RefreshTrayDisplay);
    }

    private EDataFlow DeviceFlow => _mode == TrayFlyoutMode.Microphones
        ? EDataFlow.eCapture : EDataFlow.eRender;

    private void SetMedia()
    {
        var s=_controller.Settings;
        CardAppearance.Apply(this,s);
        _tabs?.Set(s.TrayTabs,s.HideMiniLabel);
        Percentage.Apply(this,s.Percent(_mode==TrayFlyoutMode.Mini?SurfaceMode.Mini:SurfaceMode.Tray));
        UpdateGlass();
        UpdateSelectors();
        Resources["DeviceLoudnessVisibility"] = s.LoudnessButton==LoudnessPosition.Hidden
            ? Visibility.Collapsed : Visibility.Visible;
        TrayMedia.Configure(_controller.Media,s);
        SetOutputLabels(_mode==TrayFlyoutMode.Mini);
    }
    private void SetOutputLabels(bool mini)
    {
        MediaVolume.ApplyLabels(mini ? SurfaceMode.Mini : SurfaceMode.Tray,_controller.Settings,TrayMasterHeader,TrayMasterDeviceName,
            TrayMasterPercentText,TrayMasterInlinePercent);
        ContentHeight.InvalidatePath(TrayMasterHeader,TrayMasterCard);
    }

    internal void OpenPreferences() => Dispatcher.BeginInvoke(DispatcherPriority.Loaded,()=> {
        if (IsVisible) _controller.OpenSettings(TrayFooter);
    });

    internal void ApplyMediaSettings()
    {
        SetMedia();
        ConfigureMeters();
        QueueResize();
    }

    private void TrayTab_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsVisible || sender is not RadioButton { Tag: string key }
            || !Enum.TryParse<TrayFlyoutMode>(key, out var mode) || mode == _mode) return;
        OpenFlyout(mode, _lastAnchorRect);
    }

    public void OpenFlyout(TrayFlyoutMode mode, TrayIconHost.RECT? iconRect)
    {
        _mode = mode;
        double scale=_controller.FlyoutScale(mode);
        // Keep the current media session attached while switching tabs.
        if(!IsVisible)SetMedia();
        else
        {
            Percentage.Apply(this,_controller.Settings.Percent(mode==TrayFlyoutMode.Mini?SurfaceMode.Mini:SurfaceMode.Tray));
            UpdateGlass();
        }
        if (_controller.Settings.LastTrayTab!=mode.ToString())
        {
            _controller.Settings.LastTrayTab=mode.ToString();
            SettingsStore.Save(_controller.Settings);
        }
        DeviceScroll.ScrollToTop();
        if(_controller.Settings.PrioritizePlayingApps && mode==TrayFlyoutMode.Mixer)TrayAppsScroll.ScrollToBottom();
        else TrayAppsScroll.ScrollToTop();
        var tab = mode switch
        {
            TrayFlyoutMode.Mixer => NavMixer,
            TrayFlyoutMode.Mini => TrayMini,
            TrayFlyoutMode.Microphones => NavMicrophones,
            _ => NavAudio
        };
        tab.IsChecked = true;
        _dragDevice = null;
        _dragApp = null;
        _uiScale = scale;
        _lastAnchorRect = iconRect;

        FlyoutScaleTransform.ScaleX = scale;
        FlyoutScaleTransform.ScaleY = scale;

        ApplyTabLayout(mode);

        RefreshContent(reposition: true);

        if (IsVisible) return;
        Show();
        UpdateGlass();
        QueueResize();
        Activate();

        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
            SetForegroundWindow(hwnd);

        _refreshTimer.Start();
        ConfigureMeters();
    }

    internal void ApplyTabLayout(TrayFlyoutMode mode)
    {
        _mode=mode;
        UpdateSelectors();
        bool mini = mode == TrayFlyoutMode.Mini;
        bool mixer = mode == TrayFlyoutMode.Mixer;
        bool inputs = mode == TrayFlyoutMode.Microphones;
        TrayAppsPanel.Visibility = mixer ? Visibility.Visible : Visibility.Collapsed;
        TrayAppsHeading.Visibility = TrayMicHeading.Visibility = Visibility.Collapsed;
        DeviceScroll.Visibility = mixer || mini ? Visibility.Collapsed : Visibility.Visible;
        TrayMasterCard.Visibility = inputs ? Visibility.Collapsed : Visibility.Visible;
        Grid.SetRow(TrayMicSection, inputs ? 3 : 0);
        TrayMicSection.Margin = new Thickness(0, 0, 0, mixer ? 6 : 0);
        TrayMicSection.Visibility = inputs || mixer ? Visibility.Visible : Visibility.Collapsed;
        // Set visibility first so the first measurement after Mini cannot
        // reuse a collapsed header or the compact media height.
        SetOutputLabels(mini);
        TrayMedia.Compact(mini);
        TrayMedia.SetPlace(mini?PlayerPlace.TrayMini:mixer?PlayerPlace.TrayMixer:PlayerPlace.TrayAudio);
        ContentHeight.InvalidatePath(TrayMedia,TrayMasterCard);
        ContentHeight.InvalidatePath(TrayMicHeading,TrayMicSection);
        if (IsVisible) ConfigureMeters();
        if (mode != TrayFlyoutMode.Mixer)
            TrayDisabledExpander.IsExpanded = false;
        else
            TrayHiddenAppsExpander.IsExpanded = false;
    }

    private void TrayAppsScrollChanged(object sender,ScrollChangedEventArgs e)
    {
        if(e.OriginalSource!=TrayAppsScroll || _mode!=TrayFlyoutMode.Mixer ||
           !_controller.Settings.PrioritizePlayingApps || _isDraggingItem ||
           (e.ViewportHeightChange==0 && e.ExtentHeightChange==0))return;
        double lastEnd=e.ExtentHeight-e.ExtentHeightChange-e.ViewportHeight+e.ViewportHeightChange;
        if(e.VerticalOffset-e.VerticalChange>=lastEnd-1)TrayAppsScroll.ScrollToBottom();
    }

    public void HideFlyout()
    {
        _controller.CloseTraySettings();
        _refreshTimer.Stop();
        _meterTimer.Stop();
        _dragDevice = null;
        _dragApp = null;
        _micPeak = 0;
        _masterPeak = 0;
        TrayMicMeterTransform.ScaleX = 0;
        TrayMasterMeterTransform.ScaleX = 0;

        _glass?.Dispose();
        _glass=null;
        bool wasVisible = IsVisible;
        if (wasVisible)
            Hide();

        _apps.Clear();
        _hiddenApps.Clear();
        _peakBuffer.Clear();
        TrayActiveDevicesList.ItemsSource = null;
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

        RefreshMixer(audio);
        if (_mode is TrayFlyoutMode.Audio or TrayFlyoutMode.Microphones)
            RefreshAudioDevices(audio);

        if (!IsVisible && reposition) PositionNearTray(_lastAnchorRect);
        else if (reposition || (_lastAnchorRect.HasValue && !_isDraggingItem && !_controller.VolumeBusy))
            QueueResize();
    }

    private void ConfigureMeters()
    {
        if (_meterTimer==null) return;
        var options=_controller.Settings;
        _meterTimer.Interval=TimeSpan.FromMilliseconds(options.ReduceLoad ? 150 : 75);
        bool mini=_mode==TrayFlyoutMode.Mini;
        if (!options.NeedPeaksFor(mini)) _meterTimer.Stop();
        else if (IsLoaded && IsVisible && WindowState!=WindowState.Minimized && !_meterTimer.IsEnabled) _meterTimer.Start();
        foreach(var app in _apps) app.SetMeterMode(options);
        foreach(var app in _hiddenApps) app.SetMeterMode(options);
        if (!options.SignalMetersFor(mini))
        {
            _masterPeak=_micPeak=0;
            MeterMotion.Clear(TrayMasterMeterTransform);
            MeterMotion.Clear(TrayMicMeterTransform);
        }
        CardAppearance.Highlight(TrayMasterCard,options.HighlightActivity && _masterPeak>0.015,"AccentSoftBorderBrush");
        CardAppearance.Highlight(TrayMicCard,options.HighlightActivity && _micPeak>0.015,"CommsAccentBrush");
    }

    private void UpdateMeters()
    {
        var audio = _controller.AudioManagerInstance;
        if (!IsVisible || audio == null || !_controller.Settings.NeedPeaksFor(_mode==TrayFlyoutMode.Mini))
            return;

        // 1. Живой уровень микрофона
        if (TrayMicSection.Visibility == Visibility.Visible)
        {
            float rawMic = (_micDeviceId == null || _micMuted || _micPercent <= 0)
                ? 0f
                : audio.GetEndpointPeakLevel(EDataFlow.eCapture, _micDeviceId);
            _micPeak = SmoothPeak(_micPeak, rawMic);
            MeterMotion.Show(TrayMicMeterTransform, _micPeak, _controller.Settings);
            CardAppearance.Highlight(TrayMicCard,_controller.Settings.HighlightActivity && _micPeak>0.015,"CommsAccentBrush");
        }

        // 2. Живой уровень общего вывода
        if (_mode == TrayFlyoutMode.Microphones) return;
        float rawMaster = (_masterDeviceId == null || _masterMuted || _masterPercent <= 0)
            ? 0f
            : audio.GetEndpointPeakLevel(EDataFlow.eRender, _masterDeviceId);
        _masterPeak = SmoothPeak(_masterPeak, rawMaster);
        if (_controller.Settings.SignalMetersFor(_mode==TrayFlyoutMode.Mini))
            MeterMotion.Show(TrayMasterMeterTransform, _masterPeak, _controller.Settings);
        CardAppearance.Highlight(TrayMasterCard,_controller.Settings.HighlightActivity && _masterPeak>0.015,"AccentSoftBorderBrush");

        // 3. Живые уровни приложений (кэшированные метры без пересоздания COM)
        if (_mode != TrayFlyoutMode.Mixer) return;
        bool updateHidden = TrayHiddenAppsExpander.IsExpanded && _hiddenApps.Count > 0;
        if (_apps.Count > 0 || updateHidden)
        {
            _visiblePeaks.Clear();
            foreach (var row in _apps) if (row.OnScreen) _visiblePeaks.Add(row.ProcessId);
            if (updateHidden)
                foreach (var row in _hiddenApps) if (row.OnScreen) _visiblePeaks.Add(row.ProcessId);
            audio.GetSessionPeakLevels(_peakBuffer,_visiblePeaks);
            for (int i = 0; i < _apps.Count; i++)
            {
                var app = _apps[i];
                if (!app.OnScreen) continue;
                float peak = _peakBuffer.TryGetValue(app.ProcessId, out float p) ? p : 0f;
                _controller.Media.ObserveAudio(app,peak);
                app.UpdatePeakLevel(peak);
            }

            if (updateHidden)
            {
                for (int i = 0; i < _hiddenApps.Count; i++)
                {
                    var app = _hiddenApps[i];
                    if (!app.OnScreen) continue;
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
        if (_controller.VolumeBusy || _isDraggingItem) return;
        _controller.Media.Probe();
        TrayMedia.RefreshOverlay();
        _isUpdatingUi = true;
        try
        {
            if (_mode is TrayFlyoutMode.Mixer or TrayFlyoutMode.Microphones)
            {
                // 1. Активный микрофон
                var mic = audio.GetDefaultCaptureVolume();
                _micMuted = mic.IsMuted;
                _micPercent = mic.VolumePercent;
                _micDeviceId = mic.HasDevice ? mic.DeviceId : null;
                TrayMicSection.Visibility = _mode == TrayFlyoutMode.Microphones || (_mode == TrayFlyoutMode.Mixer && mic.HasDevice)
                    ? Visibility.Visible : Visibility.Collapsed;
                TrayMicCard.IsEnabled = mic.HasDevice;
                if (!mic.HasDevice)
                {
                    TrayMicMeterTransform.ScaleX = _micPeak = 0;
                    CardAppearance.Highlight(TrayMicCard,false,"CommsAccentBrush");
                    TrayMicDeviceName.ToolTip=null;
                    TrayMicDeviceName.Text = Loc.Instance.NoActiveMicShort;
                    TrayMicSlider.Value = 0;
                    ApplyMicVisuals(0, true);
                }
                else
                {
                    DeviceCaption.Show(TrayMicDeviceName,mic,_controller.Settings.HideProvider);
                    TrayMicSlider.Value = mic.VolumePercent;
                    ApplyMicVisuals(mic.VolumePercent, mic.IsMuted);
                }
            }
            if (_mode != TrayFlyoutMode.Microphones)
            {
                // 2. Общая громкость + выравнивание громкости
                var master = audio.GetMasterVolume(includeLoudness: true);
                _masterMuted = master.IsMuted;
                _masterPercent = master.VolumePercent;
                _masterDeviceId = master.HasDevice ? master.DeviceId : null;
                _masterLoudnessOn = master.IsLoudnessEqEnabled;

                DeviceCaption.Show(TrayMasterDeviceName,master,_controller.Settings.HideProvider);
                TrayMasterCard.IsEnabled = master.HasDevice;
                TrayMasterSlider.Value = master.VolumePercent;
                ApplyMasterVisuals(master.VolumePercent, master.IsMuted);
                UpdateMasterLoudnessVisual(master.HasDevice, master.IsLoudnessEqEnabled);
            }

            if (_mode != TrayFlyoutMode.Mixer) return;

            // 3. Приложения (видимые + скрытые)
            var settings = _controller.Settings;
            var activeOutputs = audio.GetActiveRenderDevices(settings.RenderOrder);
            var groups = audio.GetAppSessionGroups(
                activeOutputs,
                settings.FavoriteApps,
                settings.HiddenApps,
                settings.AppOrder,
                cacheMeters: settings.NeedPeaks, sampleForOrder: settings.PrioritizePlayingApps);
            if(settings.PrioritizePlayingApps)_controller.Media.SortApps(groups.Visible,true);

            SyncAppCollection(_apps, groups.Visible);
            SyncAppCollection(_hiddenApps, groups.Hidden);
            foreach(var app in _apps) app.SetMeterMode(_controller.Settings);
            foreach(var app in _hiddenApps) app.SetMeterMode(_controller.Settings);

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
        TrayMasterPercentText.Text = isMuted ? Loc.Instance.MutedLabel : $"{percent}%";
        string action=Loc.Instance.IsEnglish?(isMuted?"Unmute output":"Mute output"):
            (isMuted?"Включить звук устройства":"Выключить звук устройства");
        if(!Equals(TrayMasterMuteBtn.ToolTip,action))
        {
            TrayMasterMuteBtn.ToolTip=action;
            System.Windows.Automation.AutomationProperties.SetName(TrayMasterMuteBtn,action);
        }
        TrayMasterSlider.Foreground = effMuted
            ? ThemeManager.GetBrush("TextSubtleBrush")
            : ThemeManager.GetBrush("AccentBrush");
        TrayMasterMuteIcon.Data = isMuted
            ? IconAssets.SpeakerOffGeometry
            : IconAssets.SpeakerOnGeometry;
        TrayMasterFillClip.Rect = SafeClipRect(IconAssets.CreateSpeakerFillClipRect(percent, isMuted));
    }

    private void UpdateMasterLoudnessVisual(bool hasDevice, bool enabled)
    {
        TrayMedia.SetActionAvailable(hasDevice);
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

    private string? _deviceListLanguage;

    private void RefreshAudioDevices(AudioManager audio)
    {
        var groups = audio.GetDeviceGroups(
            DeviceFlow,
            _controller.Settings.Favorites,
            DeviceFlow == EDataFlow.eCapture ? _controller.Settings.CaptureOrder : _controller.Settings.RenderOrder);

        bool languageChanged = _deviceListLanguage != _controller.Settings.Language;
        _deviceListLanguage = _controller.Settings.Language;
        bool activeChanged = languageChanged || TrayActiveDevicesList.ItemsSource is not IEnumerable<AudioDeviceInfo> active || !active.SequenceEqual(groups.Active);
        if (activeChanged) TrayActiveDevicesList.ItemsSource = groups.Active;
        TrayNoActiveDevicesText.Visibility = groups.Active.Count == 0 ? Visibility.Visible : Visibility.Collapsed;


        bool disabledChanged = languageChanged || TrayOtherDisabledList.ItemsSource is not IEnumerable<AudioDeviceInfo> disabled || !disabled.SequenceEqual(groups.Disabled);
        if (disabledChanged) TrayOtherDisabledList.ItemsSource = groups.Disabled;
        TrayDisabledExpander.Visibility = groups.Disabled.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        TrayDisabledHeaderText.Text = Loc.Instance.FormatDisabledHeader(groups.Disabled.Count);
    }

    internal double MeasureTabHeight(double width, double limit)
    {
        bool mixer = TrayAppsPanel.Visibility == Visibility.Visible;
        if(mixer) TrayAppStack.InvalidateMeasure();
        return ContentHeight.Measure((Border)Content, TrayBody, mixer ? TrayAppStack : TrayDeviceStack,
            mixer ? TrayAppsHeading : null, TrayMasterCard, TrayMicSection,
            width, _uiScale, 0, limit, footer: TrayFooter,
            deviceHeight: mixer ? null : DeviceScroll.Visibility!=Visibility.Visible ? 0 : ContentHeight.Devices(TrayActiveDevicesList, TrayOtherDisabledList,
                TrayDisabledExpander, TrayNoActiveDevicesText));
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

        MonitorHeight = workDip.Height;
        double targetH = MeasureTabHeight(targetW, maxH);


        double anchorXDip = anchorPx.X / dpiScale;
        double anchorYDip = anchorPx.Y / dpiScale;

        double left = Math.Clamp(anchorXDip - targetW / 2.0, workDip.Left + 4, Math.Max(workDip.Left + 4, workDip.Right - targetW - 4));
        bool anchorInUpperHalf = anchorYDip < workDip.Top + workDip.Height / 2.0;
        double top = anchorInUpperHalf
            ? workDip.Top + 4
            : Math.Max(workDip.Top + 4, workDip.Bottom - targetH - 4);

        // Apply new position and size in a single native operation.
        if (IsVisible && new WindowInteropHelper(this).Handle is var hwnd && hwnd != IntPtr.Zero)
        {
            var pixels = LayoutOrder.VerticalPixels(top, targetH, dpiScale);
            int x = (int)Math.Round(left * dpiScale);
            int w = (int)Math.Round(targetW * dpiScale);
            if (GetWindowRect(hwnd, out var rect) && rect.Left == x && rect.Right == x+w &&
                rect.Top == pixels.Top && rect.Bottom == pixels.Bottom) return;
            if (SetWindowPos(hwnd, IntPtr.Zero, x, pixels.Top, w, pixels.Bottom - pixels.Top,
                0x0004 | 0x0010)) return;
        }
        Width = targetW;
        Height = targetH;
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
        if (_isContextMenuOpen || _isDraggingItem || _controller.TrayHeld)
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
        if (IsVisible && _mode != TrayFlyoutMode.Mixer)
            QueueResize();
    }

    private void TrayHiddenAppsExpander_Changed(object sender, RoutedEventArgs e)
    {
        if (IsVisible && _mode == TrayFlyoutMode.Mixer)
            QueueResize();
    }

    internal void ApplicationPlayerHeightChanged(MixerPlayers host)
    {
        ContentHeight.InvalidatePath(host,TrayAppStack);
        QueueResize();
    }

    private bool _resizeQueued;

    private void ListSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.HeightChanged) QueueResize();
    }

    private void QueueResize()
    {
        if (_resizeQueued || !IsVisible) return;
        _resizeQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            // Keep the guard through measurement. SizeChanged can fire synchronously.
            try { if (IsVisible) PositionNearTray(_lastAnchorRect); }
            finally { _resizeQueued=false; }
        });
    }

    private void TraySettings_Click(object sender, RoutedEventArgs e) => _controller.OpenSettings(TrayFooter);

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
        audio.QueueEndpointVolume(_micDeviceId, percent);
        _controller.ScheduleSystemAudioRefresh();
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
        audio.QueueEndpointVolume(_masterDeviceId, percent);
        _controller.ScheduleSystemAudioRefresh();
    }

    private void MasterMute_Click(object sender, RoutedEventArgs e)
    {
        _controller.TogglePlaybackMute(_masterDeviceId);
        RefreshContent(reposition:false);
    }

    private async void MasterLoudness_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_masterDeviceId))
            return;

        if(_controller.ChangingEffects)return;
        bool nextState = !_masterLoudnessOn;
        _masterLoudnessOn = nextState;
        UpdateMasterLoudnessVisual(true, nextState);

        await _controller.HandleToggleLoudnessAsync(_masterDeviceId, !nextState);
        if(IsVisible) QueueResize();
    }

    private void OnAppVolumeChangedByUser(AppSessionVm vm, int percent)
    {
        var audio = _controller.AudioManagerInstance;
        if (_isUpdatingUi || audio == null) return;

        audio.QueueSessionVolume(vm.ProcessId, vm.IsSystemSounds, percent);
        _controller.ScheduleSystemAudioRefresh();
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
                    Header = dev.HasSubtitle && !_controller.Settings.HideMenuProvider?dev.Title+" · "+dev.Subtitle:dev.Title,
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
        _controller.HoldMenu(this,menu);
        menu.IsOpen = true;
    }

    #endregion

    #region Audio Device Actions & Dedicated Handle Drag-Reorder

    private void DeviceSettings_RightClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement card) return;
        string? id = card == TrayMasterCard ? _masterDeviceId
            : card == TrayMicCard ? _micDeviceId : (card.DataContext as AudioDeviceInfo)?.Id;
        if (!AudioManager.IsValidEndpointId(id)) return;
        e.Handled = true;
        var menu = DeviceSettingsMenu.Create(card, id!, _uiScale);
        _isContextMenuOpen = true;
        menu.Closed += (_, _) =>
        {
            _isContextMenuOpen = false;
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                if (IsVisible && !IsActive && !_isContextMenuOpen) HideFlyout();
            });
        };
        _controller.HoldMenu(this,menu);
        menu.IsOpen = true;
    }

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
            _controller.HandleToggleFavorite(device, DeviceFlow);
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
            _controller.HandleReorderActiveDevice(DeviceFlow, draggedId, target.Id);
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
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);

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
