using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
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
    private const double OuterShadowMargin = 20.0;
    private const double MinUiScale = 0.8;
    private const double MaxUiScale = 1.8;

    private readonly AppSettings _settings;
    private readonly ObservableCollection<AppSessionVm> _appSessions = new();
    private readonly DispatcherTimer _mixerTimer;

    private AudioManager? _audioManager;
    private Action? _devicesChangedHandler;
    private EDataFlow _currentDeviceFlow = EDataFlow.eRender;
    private bool _isUpdatingUi;
    private bool _masterMuted;
    private bool _manualHeightOverride;
    private double _uiScale = 1.0;
    private string? _masterDeviceTitle;
    private string? _masterDeviceSubtitle;
    private DateTime _settingsPopupClosedAt = DateTime.MinValue;

    private static readonly SolidColorBrush ActiveSliderBrush = new((Color)ColorConverter.ConvertFromString("#10B981"));
    private static readonly SolidColorBrush MutedSliderBrush = new((Color)ColorConverter.ConvertFromString("#52525B"));

    internal static readonly Geometry SpeakerOnGeometry = Geometry.Parse(
        "M 3,9 L 7,9 L 12,4.5 L 12,19.5 L 7,15 L 3,15 Z M 15.5,8.5 A 5,5 0 0 1 15.5,15.5 M 18.5,5.5 A 9,9 0 0 1 18.5,18.5");
    internal static readonly Geometry SpeakerOffGeometry = Geometry.Parse(
        "M 3,9 L 7,9 L 12,4.5 L 12,19.5 L 7,15 L 3,15 Z M 16,9 L 21,15 M 21,9 L 16,15");

    public MainWindow()
    {
        _settings = SettingsStore.Load();
        _isUpdatingUi = true;
        InitializeComponent();
        Icon = CreateMegaphoneIcon();

        AppsList.ItemsSource = _appSessions;
        ApplyTabSelection(_settings.LastTab);

        double initialScale = Math.Clamp(_settings.UiScale, MinUiScale, MaxUiScale);
        ScaleSlider.Value = Math.Round(initialScale * 100);
        ApplyUiScale(initialScale, clampToMonitor: false);
        _isUpdatingUi = false;

        _mixerTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(750) };
        _mixerTimer.Tick += (_, _) =>
        {
            if (TabMixer.IsChecked == true && WindowState != WindowState.Minimized && Mouse.LeftButton != MouseButtonState.Pressed)
                RefreshMixer();
        };
    }

    #region Vector App Icon (Белый мегафон в чёрном круге)

    private static ImageSource CreateMegaphoneIcon()
    {
        var group = new DrawingGroup();

        group.Children.Add(new GeometryDrawing(
            Brushes.Black,
            null,
            new EllipseGeometry(new Point(128, 128), 120, 120)));

        var roundPen20 = new Pen(Brushes.White, 20)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        var roundPen18 = new Pen(Brushes.White, 18)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };

        group.Children.Add(new GeometryDrawing(null, roundPen20, new LineGeometry(new Point(60, 114), new Point(60, 138))));

        var cone = new StreamGeometry();
        using (var ctx = cone.Open())
        {
            ctx.BeginFigure(new Point(64, 104), true, true);
            ctx.LineTo(new Point(182, 62), true, false);
            ctx.LineTo(new Point(182, 190), true, false);
            ctx.LineTo(new Point(64, 148), true, false);
        }
        cone.Freeze();
        group.Children.Add(new GeometryDrawing(Brushes.White, null, cone));

        group.Children.Add(new GeometryDrawing(null, roundPen18, new LineGeometry(new Point(184, 66), new Point(184, 186))));
        group.Children.Add(new GeometryDrawing(null, roundPen18, new LineGeometry(new Point(84, 144), new Point(96, 188))));

        group.Freeze();
        var image = new DrawingImage(group);
        image.Freeze();
        return image;
    }

    #endregion

    #region Lifecycle, Position, Scaling & Auto-Height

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

        _audioManager = new AudioManager();
        _devicesChangedHandler = () => Dispatcher.BeginInvoke(RefreshCurrentView);
        _audioManager.DevicesChanged += _devicesChangedHandler;

        ProcessStartupElevatedCommand();

        RefreshCurrentView();
        _mixerTimer.Start();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        SaveWindowPosition();
        SettingsStore.Save(_settings);
    }

    private void Window_Closed(object? sender, EventArgs e)
    {
        _mixerTimer.Stop();
        if (_audioManager != null)
        {
            if (_devicesChangedHandler != null)
                _audioManager.DevicesChanged -= _devicesChangedHandler;
            _audioManager.Dispose();
            _audioManager = null;
        }
    }

    private void SaveWindowPosition()
    {
        if (WindowState != WindowState.Normal) return;
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero && GetWindowRect(hwnd, out var rect))
        {
            _settings.WindowX = rect.Left;
            _settings.WindowY = rect.Top;
        }
    }

    private void ApplyUiScale(double scale, bool clampToMonitor)
    {
        scale = Math.Clamp(Math.Round(scale, 2), MinUiScale, MaxUiScale);
        _uiScale = scale;
        _settings.UiScale = scale;

        RootScaleTransform.ScaleX = scale;
        RootScaleTransform.ScaleY = scale;
        ScaleResetBtn.Content = $"{(int)Math.Round(scale * 100)}%";

        double targetWidth = Math.Round(BaseInnerWidth * scale + OuterShadowMargin);
        double targetMinHeight = Math.Round(360 * scale + OuterShadowMargin);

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

        if (TabMixer.IsChecked == true)
            StretchForMixer();
        else
            StretchForDevices();

        if (clampToMonitor && WindowState == WindowState.Normal)
        {
            var work = GetCurrentMonitorWorkAreaDip();
            if (Left + Width > work.Right - 4)
                Left = Math.Max(work.Left + 4, work.Right - Width - 4);
            if (Top + Height > work.Bottom - 4)
                Top = Math.Max(work.Top + 4, work.Bottom - Height - 4);
        }
    }

    private void AutoStretchWindowHeight(double desiredWindowHeight)
    {
        if (_manualHeightOverride || WindowState != WindowState.Normal)
            return;

        var work = GetCurrentMonitorWorkAreaDip();
        double maxH = Math.Max(MinHeight, work.Height - 12);
        double minTargetH = Math.Min(maxH, Math.Round(420 * _uiScale + OuterShadowMargin));
        double targetH = Math.Clamp(desiredWindowHeight, minTargetH, maxH);

        if (Math.Abs(Height - targetH) > 6)
            Height = targetH;

        if (Top + Height > work.Bottom - 4)
            Top = Math.Max(work.Top + 4, work.Bottom - Height - 4);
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
        _manualHeightOverride = true;
        var work = GetCurrentMonitorWorkAreaDip();
        double maxH = Math.Max(MinHeight, work.Height - 12);
        Height = Math.Clamp(Height + e.VerticalChange, MinHeight, maxH);
    }

    #endregion

    #region Navigation & Refresh

    private void ApplyTabSelection(string? tabKey)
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
    }

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;

        _manualHeightOverride = false;

        if (TabMixer.IsChecked == true)
        {
            _settings.LastTab = "Mixer";
            MixerView.Visibility = Visibility.Visible;
            DevicesView.Visibility = Visibility.Collapsed;
        }
        else if (TabInput.IsChecked == true)
        {
            _settings.LastTab = "Input";
            _currentDeviceFlow = EDataFlow.eCapture;
            MixerView.Visibility = Visibility.Collapsed;
            DevicesView.Visibility = Visibility.Visible;
            DisabledExpander.IsExpanded = false;
        }
        else
        {
            _settings.LastTab = "Output";
            _currentDeviceFlow = EDataFlow.eRender;
            MixerView.Visibility = Visibility.Collapsed;
            DevicesView.Visibility = Visibility.Visible;
            DisabledExpander.IsExpanded = false;
        }

        SettingsStore.Save(_settings);
        RefreshCurrentView();
    }

    private void DisabledExpander_Changed(object sender, RoutedEventArgs e)
    {
        if (IsLoaded && TabMixer.IsChecked != true)
            StretchForDevices();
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

        var groups = _audioManager.GetDeviceGroups(_currentDeviceFlow, _settings.Favorites);

        ActiveDevicesList.ItemsSource = groups.Active;
        NoActiveDevicesText.Visibility = groups.Active.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        OfflineFavoritesList.ItemsSource = groups.OfflineFavorites;
        OfflineFavoritesSection.Visibility = groups.OfflineFavorites.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        OtherDisabledList.ItemsSource = groups.OtherDisabled;
        DisabledExpander.Visibility = groups.OtherDisabled.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        DisabledHeaderText.Text = $"Отключённые ({groups.OtherDisabled.Count})";

        StretchForDevices();
    }

    private void StretchForDevices()
    {
        int activeCount = ActiveDevicesList.Items.Count;
        int favCount = OfflineFavoritesList.Items.Count;
        int disabledCount = DisabledExpander.IsExpanded ? OtherDisabledList.Items.Count : 0;

        double baseInnerHeight = 100
                                 + activeCount * 56
                                 + (favCount > 0 ? 32 + favCount * 50 : 0)
                                 + (DisabledExpander.Visibility == Visibility.Visible ? 38 + disabledCount * 50 : 0);

        AutoStretchWindowHeight(Math.Round(baseInnerHeight * _uiScale + OuterShadowMargin));
    }

    private void StretchForMixer()
    {
        double baseInnerHeight = 175 + Math.Max(1, _appSessions.Count) * 63;
        AutoStretchWindowHeight(Math.Round(baseInnerHeight * _uiScale + OuterShadowMargin));
    }

    private void RefreshMixer()
    {
        if (_audioManager == null) return;

        _isUpdatingUi = true;
        try
        {
            var master = _audioManager.GetMasterVolume();
            _masterMuted = master.IsMuted;
            _masterDeviceTitle = master.HasDevice ? master.DeviceTitle : null;
            _masterDeviceSubtitle = master.HasDevice ? master.DeviceSubtitle : null;

            MasterDeviceName.Text = master.DeviceTitle;
            MasterSettingsBtn.Visibility = master.HasDevice ? Visibility.Visible : Visibility.Collapsed;
            MasterPercentText.Text = master.IsMuted ? "Выкл" : $"{master.VolumePercent}%";
            MasterSlider.Value = master.VolumePercent;
            MasterSlider.Foreground = master.IsMuted ? MutedSliderBrush : ActiveSliderBrush;
            MasterMuteIcon.Data = master.IsMuted ? SpeakerOffGeometry : SpeakerOnGeometry;

            var activeOutputs = _audioManager.GetActiveRenderDevices();
            var snapshots = _audioManager.GetAppSessions(activeOutputs);

            var aliveKeys = new HashSet<uint>(snapshots.Select(s => s.ProcessId));
            for (int i = _appSessions.Count - 1; i >= 0; i--)
            {
                if (!aliveKeys.Contains(_appSessions[i].ProcessId))
                    _appSessions.RemoveAt(i);
            }

            for (int i = 0; i < snapshots.Count; i++)
            {
                var snap = snapshots[i];
                var existing = _appSessions.FirstOrDefault(v => v.ProcessId == snap.ProcessId);

                if (existing != null)
                {
                    existing.UpdateFromSystem(snap);
                    int oldIdx = _appSessions.IndexOf(existing);
                    if (oldIdx != i && i < _appSessions.Count)
                        _appSessions.Move(oldIdx, i);
                }
                else
                {
                    var vm = new AppSessionVm(snap, OnAppVolumeChangedByUser);
                    if (i < _appSessions.Count)
                        _appSessions.Insert(i, vm);
                    else
                        _appSessions.Add(vm);
                }
            }

            NoAppsText.Visibility = _appSessions.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            StretchForMixer();
        }
        finally
        {
            _isUpdatingUi = false;
        }
    }

    #endregion

    #region Settings Popup & Scale Slider

    private void GeneralSettings_Click(object sender, RoutedEventArgs e)
    {
        if ((DateTime.UtcNow - _settingsPopupClosedAt).TotalMilliseconds < 200)
            return;

        const double popupWidth = 228;
        SettingsPopup.HorizontalOffset = Math.Max(4, MainCardBorder.ActualWidth - popupWidth - 4);
        SettingsPopup.VerticalOffset = Math.Round(48 * _uiScale) + 4;
        SettingsPopup.IsOpen = true;
    }

    private void SettingsPopup_Closed(object? sender, EventArgs e)
    {
        _settingsPopupClosedAt = DateTime.UtcNow;
        SaveWindowPosition();
        SettingsStore.Save(_settings);
    }

    private void ScaleSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isUpdatingUi) return;

        _manualHeightOverride = false;
        ApplyUiScale(e.NewValue / 100.0, clampToMonitor: true);
    }

    private void ScaleReset_Click(object sender, RoutedEventArgs e)
    {
        _manualHeightOverride = false;
        _isUpdatingUi = true;
        ScaleSlider.Value = 100;
        _isUpdatingUi = false;

        ApplyUiScale(1.0, clampToMonitor: true);
        SaveWindowPosition();
        SettingsStore.Save(_settings);
    }

    private void OpenClassicSounds_Click(object sender, RoutedEventArgs e)
    {
        SettingsPopup.IsOpen = false;
        int tabIndex = TabInput.IsChecked == true ? 1 : 0;
        OpenClassicSoundPanel(tabIndex);
    }

    private void OpenWindowsSoundSettings_Click(object sender, RoutedEventArgs e)
    {
        SettingsPopup.IsOpen = false;
        OpenWindowsSoundSettings();
    }

    #endregion

    #region User Actions — Devices, Favorites, Power, Loudness & Device Settings

    private void Device_Click(object sender, RoutedEventArgs e)
    {
        if (_audioManager == null) return;
        if (sender is Button { DataContext: AudioDeviceInfo device } && device.IsActive && !device.IsDefault)
        {
            _audioManager.SetDefaultDevice(device.Id);
            RefreshDevices();
        }
    }

    private void Favorite_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: AudioDeviceInfo device })
            return;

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
                Flow = _currentDeviceFlow
            };
        }

        SettingsStore.Save(_settings);
        RefreshDevices();
    }

    private void EnableDevice_Click(object sender, RoutedEventArgs e)
    {
        if (_audioManager == null || sender is not Button { DataContext: AudioDeviceInfo device })
            return;

        int hr = _audioManager.SetDeviceEnabled(device.Id, true);
        if (hr == AudioManager.E_ACCESSDENIED)
        {
            RestartElevatedForAction("visibility", device.Id, "1");
            return;
        }
        RefreshDevices();
    }

    private void DisableDevice_Click(object sender, RoutedEventArgs e)
    {
        if (_audioManager == null || sender is not Button { DataContext: AudioDeviceInfo device })
            return;

        int hr = _audioManager.SetDeviceEnabled(device.Id, false);
        if (hr == AudioManager.E_ACCESSDENIED)
        {
            RestartElevatedForAction("visibility", device.Id, "0");
            return;
        }
        RefreshDevices();
    }

    private void Loudness_Click(object sender, RoutedEventArgs e)
    {
        if (_audioManager == null || sender is not Button { DataContext: AudioDeviceInfo device })
            return;

        bool nextState = !device.IsLoudnessEqEnabled;
        int hr = _audioManager.SetLoudnessEqualization(device.Id, nextState);
        if (hr == AudioManager.E_ACCESSDENIED)
        {
            RestartElevatedForAction("loudness", device.Id, nextState ? "1" : "0");
            return;
        }
        RefreshDevices();
    }

    private void DeviceSettings_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: AudioDeviceInfo device })
            return;

        _ = OpenDevicePropertiesAsync(device.Title, device.Subtitle, _currentDeviceFlow);
    }

    private void MasterSettings_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_masterDeviceTitle))
            return;

        _ = OpenDevicePropertiesAsync(_masterDeviceTitle, _masterDeviceSubtitle ?? string.Empty, EDataFlow.eRender);
    }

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
            Process.Start(psi);
        }
        catch { }
    }

    private static void OpenWindowsSoundSettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "ms-settings:sound",
                UseShellExecute = true
            });
        }
        catch { }
    }

    private static Task OpenDevicePropertiesAsync(string title, string subtitle, EDataFlow flow)
    {
        int tabIndex = flow == EDataFlow.eCapture ? 1 : 0;
        OpenClassicSoundPanel(tabIndex);

        return Task.Run(() =>
        {
            try
            {
                var sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < 2800)
                {
                    if (TryOpenPropertiesInMmsys(title, subtitle))
                        return;

                    Thread.Sleep(100);
                }
            }
            catch { }
        });
    }

    private static bool TryOpenPropertiesInMmsys(string title, string subtitle)
    {
        var dialogs = AutomationElement.RootElement.FindAll(
            TreeScope.Children,
            new PropertyCondition(AutomationElement.ClassNameProperty, "#32770"));

        foreach (AutomationElement dlg in dialogs)
        {
            if (!IsRundllProcess(dlg.Current.ProcessId))
                continue;

            var tabControl = dlg.FindFirst(
                TreeScope.Children,
                new PropertyCondition(AutomationElement.ClassNameProperty, "SysTabControl32"));
            if (tabControl == null)
                continue;

            var subPages = dlg.FindAll(
                TreeScope.Children,
                new PropertyCondition(AutomationElement.ClassNameProperty, "#32770"));

            foreach (AutomationElement page in subPages)
            {
                var listView = page.FindFirst(
                    TreeScope.Children,
                    new PropertyCondition(AutomationElement.ClassNameProperty, "SysListView32"));
                if (listView == null)
                    continue;

                var items = listView.FindAll(
                    TreeScope.Children,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem));
                if (items.Count == 0)
                    return false;

                AutomationElement? bestMatch = null;
                foreach (AutomationElement item in items)
                {
                    var texts = CollectItemTexts(item);
                    bool titleMatches = texts.Any(t =>
                        t.Equals(title, StringComparison.CurrentCultureIgnoreCase) ||
                        t.Contains(title, StringComparison.CurrentCultureIgnoreCase));

                    if (!titleMatches)
                        continue;

                    bestMatch ??= item;

                    if (string.IsNullOrEmpty(subtitle) || texts.Any(t =>
                            t.Equals(subtitle, StringComparison.CurrentCultureIgnoreCase) ||
                            t.Contains(subtitle, StringComparison.CurrentCultureIgnoreCase)))
                    {
                        bestMatch = item;
                        break;
                    }
                }

                if (bestMatch == null)
                    return true;

                if (bestMatch.TryGetCurrentPattern(ScrollItemPattern.Pattern, out object scrollObj) &&
                    scrollObj is ScrollItemPattern scrollPattern)
                {
                    try { scrollPattern.ScrollIntoView(); } catch { }
                }

                if (bestMatch.TryGetCurrentPattern(SelectionItemPattern.Pattern, out object selObj) &&
                    selObj is SelectionItemPattern selPattern)
                {
                    selPattern.Select();
                    Thread.Sleep(60);
                }

                var propsBtn = FindPropertiesButton(page);
                if (propsBtn != null &&
                    propsBtn.TryGetCurrentPattern(InvokePattern.Pattern, out object invObj) &&
                    invObj is InvokePattern invPattern)
                {
                    invPattern.Invoke();
                }

                return true;
            }
        }

        return false;
    }

    private static List<string> CollectItemTexts(AutomationElement item)
    {
        var texts = new List<string>();
        string rootName = item.Current.Name;
        if (!string.IsNullOrWhiteSpace(rootName))
            texts.Add(rootName.Trim());

        var children = item.FindAll(TreeScope.Children, System.Windows.Automation.Condition.TrueCondition);
        foreach (AutomationElement child in children)
        {
            string name = child.Current.Name;
            if (!string.IsNullOrWhiteSpace(name))
                texts.Add(name.Trim());
        }

        return texts;
    }

    private static AutomationElement? FindPropertiesButton(AutomationElement tabPage)
    {
        var buttons = tabPage.FindAll(
            TreeScope.Children,
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));

        AutomationElement? rightmostEnabled = null;
        double maxRight = double.NegativeInfinity;

        foreach (AutomationElement btn in buttons)
        {
            if (!btn.Current.IsEnabled)
                continue;

            string cleanName = (btn.Current.Name ?? string.Empty).Replace("&", string.Empty).Trim();
            if (cleanName.Contains("Свойства", StringComparison.CurrentCultureIgnoreCase) ||
                cleanName.Contains("Properties", StringComparison.CurrentCultureIgnoreCase))
            {
                return btn;
            }

            var rect = btn.Current.BoundingRectangle;
            if (!rect.IsEmpty && rect.Right > maxRight)
            {
                maxRight = rect.Right;
                rightmostEnabled = btn;
            }
        }

        return rightmostEnabled;
    }

    private static bool IsRundllProcess(int pid)
    {
        try
        {
            using var proc = Process.GetProcessById(pid);
            return proc.ProcessName.Equals("rundll32", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private void ProcessStartupElevatedCommand()
    {
        if (_audioManager == null) return;
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 3; i++)
        {
            if (args[i] != "--elevated-op")
                continue;

            string op = args[i + 1];
            string devId = args[i + 2];
            string rawVal = args[i + 3];

            if (!AudioManager.IsValidEndpointId(devId) || (rawVal != "0" && rawVal != "1"))
                break;

            bool val = rawVal == "1";
            if (op == "visibility")
                _audioManager.SetDeviceEnabled(devId, val);
            else if (op == "loudness")
                _audioManager.SetLoudnessEqualization(devId, val);
            break;
        }
    }

    private void RestartElevatedForAction(string op, string deviceId, string val)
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
            string entryDll = Environment.GetCommandLineArgs()[0];
            psi.ArgumentList.Add(entryDll);
        }

        psi.ArgumentList.Add("--elevated-op");
        psi.ArgumentList.Add(op);
        psi.ArgumentList.Add(deviceId);
        psi.ArgumentList.Add(val);

        try
        {
            Process.Start(psi);
            Application.Current.Shutdown();
        }
        catch (Win32Exception)
        {
            // Пользователь отменил UAC
        }
    }

    #endregion

    #region User Actions — Mixer & Per-App Routing

    private void MasterSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isUpdatingUi || _audioManager == null) return;

        int percent = (int)Math.Round(e.NewValue);
        MasterPercentText.Text = _masterMuted ? "Выкл" : $"{percent}%";
        _audioManager.SetMasterVolume(percent);
    }

    private void MasterMute_Click(object sender, RoutedEventArgs e)
    {
        if (_audioManager == null) return;
        _audioManager.SetMasterMute(!_masterMuted);
        RefreshMixer();
    }

    private void OnAppVolumeChangedByUser(AppSessionVm vm, int percent)
    {
        if (_isUpdatingUi || _audioManager == null) return;
        _audioManager.SetAppVolume(vm.ProcessId, vm.IsSystemSounds, percent);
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

        var activeOutputs = _audioManager.GetActiveRenderDevices();
        var menu = new ContextMenu
        {
            Style = (Style)FindResource("DarkContextMenuStyle"),
            PlacementTarget = btn,
            Placement = PlacementMode.Bottom,
            LayoutTransform = new ScaleTransform(_uiScale, _uiScale)
        };

        var itemStyle = (Style)FindResource("DarkMenuItemStyle");

        var defaultItem = new MenuItem
        {
            Header = "По умолчанию",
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
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#262630")),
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

        menu.IsOpen = true;
    }

    #endregion

    #region Top Bar Controls & Win32 Interop

    private void TopBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            SettingsPopup.IsOpen = false;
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

    #endregion
}

public sealed class AppSessionVm : INotifyPropertyChanged
{
    private static readonly SolidColorBrush ActiveBrush = new((Color)ColorConverter.ConvertFromString("#10B981"));
    private static readonly SolidColorBrush MutedBrush = new((Color)ColorConverter.ConvertFromString("#52525B"));

    private readonly Action<AppSessionVm, int> _onUserVolumeChange;
    private bool _suppressCallback;

    private string _name = string.Empty;
    private int _volume;
    private bool _isMuted;
    private ImageSource? _icon;
    private string? _routedDeviceId;
    private string? _routedDeviceName;

    public uint ProcessId { get; }
    public bool IsSystemSounds { get; }
    public bool CanRoute => !IsSystemSounds;

    public string Name
    {
        get => _name;
        private set { if (_name != value) { _name = value; OnPropertyChanged(); OnPropertyChanged(nameof(Initial)); } }
    }

    public string Initial => string.IsNullOrEmpty(Name) ? "?" : Name[..1].ToUpperInvariant();

    public ImageSource? Icon
    {
        get => _icon;
        private set { if (_icon != value) { _icon = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasNoIcon)); } }
    }

    public bool HasNoIcon => Icon == null;

    public int Volume
    {
        get => _volume;
        set
        {
            int clamped = Math.Clamp(value, 0, 100);
            if (_volume == clamped) return;
            _volume = clamped;
            OnPropertyChanged();
            OnPropertyChanged(nameof(PercentText));
            if (!_suppressCallback)
                _onUserVolumeChange(this, clamped);
        }
    }

    public bool IsMuted
    {
        get => _isMuted;
        private set
        {
            if (_isMuted == value) return;
            _isMuted = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(MuteIconGeometry));
            OnPropertyChanged(nameof(PercentText));
            OnPropertyChanged(nameof(SliderBrush));
        }
    }

    public string? RoutedDeviceId
    {
        get => _routedDeviceId;
        private set
        {
            if (_routedDeviceId == value) return;
            _routedDeviceId = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasCustomRoute));
            OnPropertyChanged(nameof(RouteTooltip));
        }
    }

    public string? RoutedDeviceName
    {
        get => _routedDeviceName;
        private set
        {
            if (_routedDeviceName == value) return;
            _routedDeviceName = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(RouteTooltip));
        }
    }

    public bool HasCustomRoute => !string.IsNullOrEmpty(RoutedDeviceId);
    public string RouteTooltip => HasCustomRoute
        ? $"Вывод: {RoutedDeviceName} (кликните, чтобы изменить)"
        : "Вывод: По умолчанию (кликните, чтобы выбрать устройство)";

    public Geometry MuteIconGeometry => IsMuted ? MainWindow.SpeakerOffGeometry : MainWindow.SpeakerOnGeometry;
    public string PercentText => IsMuted ? "Выкл" : $"{Volume}%";
    public Brush SliderBrush => IsMuted ? MutedBrush : ActiveBrush;

    public AppSessionVm(AppSessionSnapshot snap, Action<AppSessionVm, int> onUserVolumeChange)
    {
        ProcessId = snap.ProcessId;
        IsSystemSounds = snap.IsSystemSounds;
        _onUserVolumeChange = onUserVolumeChange;
        UpdateFromSystem(snap);
    }

    public void UpdateFromSystem(AppSessionSnapshot snap)
    {
        _suppressCallback = true;
        try
        {
            Name = snap.Name;
            Icon = snap.Icon;
            Volume = snap.VolumePercent;
            IsMuted = snap.IsMuted;
            RoutedDeviceId = snap.RoutedDeviceId;
            RoutedDeviceName = snap.RoutedDeviceName;
        }
        finally
        {
            _suppressCallback = false;
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}