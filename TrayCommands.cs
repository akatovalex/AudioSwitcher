using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Interop;
using System.Windows.Threading;

namespace AudioSwitch;

public partial class MainWindow
{
    private ContextMenu? _quickMenu;

    private void Window_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle || _isExplicitExit) return;
        e.Handled = true;
        if (Mouse.Captured != null) Mouse.Capture(null);
        MiniToggle_Click(this, e);
    }

    private void OnTrayMiddleClick()
    {
        if (_isExplicitExit) return;
        CloseQuickMenu();
        bool leavingMini = _miniActive;
        if (leavingMini) MiniToggle_Click(this, new RoutedEventArgs());
        ShowMainWindow();
        if (leavingMini) RestoreModePosition();
    }

    private void CloseQuickMenu()
    {
        if (_quickMenu != null) _quickMenu.IsOpen = false;
    }

    private int FillDevices(ContextMenu menu,bool inputs)
    {
        if (_audioManager==null) return 0;
        var items=_audioManager.GetActiveDevices(inputs ? EDataFlow.eCapture : EDataFlow.eRender,
            inputs ? _settings.CaptureOrder : _settings.RenderOrder);
        foreach(var d in items)
        {
            string label=d.HasSubtitle ? d.Title+" · "+d.Subtitle : d.Title;
            var entry=new MenuItem { Header=label, ToolTip=label, MaxWidth=310,
                Style=(Style)FindResource("DarkMenuItemStyle"), IsChecked=d.IsDefault,
                Tag=inputs ? "Input" : "Output" };
            entry.Click+=(_,_)=> { menu.IsOpen=false; Dispatcher.BeginInvoke(()=>HandleSelectDefaultDevice(d.Id)); };
            menu.Items.Add(entry);
        }
        return items.Count;
    }

    private void OnTrayRightClick()
    {
        if (!_settings.TrayQuickMenu) { ToggleTrayFlyout(TrayFlyoutMode.Audio); return; }
        if (_isExplicitExit || _audioManager == null) return;
        if (_quickMenu?.IsOpen == true) { CloseQuickMenu(); return; }
        _trayFlyout?.HideFlyout();
        _trayDisplay=DisplayInfo.Cursor();
        double menuScale=FlyoutScale(TrayFlyoutMode.Mixer);
        var menu = new ContextMenu
        {
            Style = (Style)Application.Current.FindResource("DarkContextMenuStyle"),
            Placement = PlacementMode.MousePoint,
            MaxHeight = Math.Min(400, SystemParameters.WorkArea.Height * .75 / menuScale),
            LayoutTransform = new ScaleTransform(menuScale, menuScale)
        };
        _quickMenu = menu;
        var style = (Style)Application.Current.FindResource("DarkMenuItemStyle");
        MenuItem Entry(string title,string tag, Action action)
        {
            var item = new MenuItem { Header=title, Tag=tag, Style=style, MaxWidth=330 };
            item.Click += (_,_) => { menu.IsOpen = false; Dispatcher.BeginInvoke(DispatcherPriority.Normal,action); };
            menu.Items.Add(item);
            return item;
        }
        int inputs=FillDevices(menu,true);
        if (inputs>0) menu.Items.Add(new Separator());
        int outputs=FillDevices(menu,false);
        if (inputs+outputs==0) Entry(Loc.Instance.NoActiveDevicesText,"Output",()=>{}).IsEnabled=false;
        menu.Items.Add(new Separator());
        Entry(Loc.Instance.ShowMain,"ShowMain",OnTrayMiddleClick);
        Entry(Loc.Instance.SettingsTooltip,"DeviceSettings",()=> {
            if (_trayFlyout==null || _trayIconHost==null) return;
            _trayFlyout.OpenFlyout(Enum.Parse<TrayFlyoutMode>(_settings.TrayStart()),
                _trayIconHost.TryGetIconScreenRect(out var rect) ? rect : null);
            _trayFlyout.OpenPreferences();
        });
        Entry(Loc.Instance.ExitLabel,"Exit",HandleExitApplication);
        menu.Opened += (_,_) =>
        {
            if (PresentationSource.FromVisual(menu) is HwndSource source) SetForegroundWindow(source.Handle);
        };
        menu.Closed += (_,_) =>
        {
            if (_quickMenu == menu) _quickMenu = null;
            menu.Items.Clear();
        };
        menu.IsOpen = true;
    }
}
