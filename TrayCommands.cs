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

    private void OnTrayRightClick()
    {
        if (!_settings.TrayQuickMenu) { ToggleTrayFlyout(TrayFlyoutMode.Audio); return; }
        if (_isExplicitExit || _audioManager == null) return;
        if (_quickMenu?.IsOpen == true) { CloseQuickMenu(); return; }
        _trayFlyout?.HideFlyout();
        var menu = new ContextMenu
        {
            Style = (Style)Application.Current.FindResource("DarkContextMenuStyle"),
            Placement = PlacementMode.MousePoint,
            MaxHeight = Math.Min(400, SystemParameters.WorkArea.Height * .75 / _uiScale),
            LayoutTransform = new ScaleTransform(_uiScale, _uiScale)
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
        var devices = _audioManager.GetActiveRenderDevices(_settings.RenderOrder);
        foreach (var endpoint in devices)
        {
            var name = endpoint.HasSubtitle ? endpoint.Title + " · " + endpoint.Subtitle : endpoint.Title;
            var entry = Entry(name, "Output", () => HandleSelectDefaultDevice(endpoint.Id));
            entry.IsChecked = endpoint.IsDefault;
        }
        if (devices.Count == 0) Entry(Loc.Instance.NoActiveDevicesText,"Output",()=>{}).IsEnabled=false;
        menu.Items.Add(new Separator());
        Entry(Loc.Instance.ShowMain,"ShowMain",OnTrayMiddleClick);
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
