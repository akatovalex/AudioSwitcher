using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace AudioSwitch;

internal static class DeviceSettingsMenu
{
    internal static ContextMenu Create(FrameworkElement target, string id, double scale)
    {
        var menu = new ContextMenu
        {
            Style = (Style)Application.Current.FindResource("DarkContextMenuStyle"),
            PlacementTarget = target,
            Placement = PlacementMode.MousePoint,
            LayoutTransform = new ScaleTransform(scale, scale)
        };
        var item = new MenuItem
        {
            Header = Loc.Instance.DeviceSettings,
            Tag = "DeviceSettings",
            Style = (Style)Application.Current.FindResource("DarkMenuItemStyle")
        };
        // Keep the endpoint selected at right-click time, even if the default changes.
        item.Click += (_, _) =>
        {
            if (!AudioManager.IsValidEndpointId(id)) return;
            if (!Launch("ms-settings:sound-properties?endpointId=" + Uri.EscapeDataString(id))
                && !Launch("ms-settings:sound-devices") && !Launch("ms-settings:sound"))
                MessageBox.Show(Loc.Instance.IsEnglish ? "Cannot open Windows sound settings."
                    : "Не удалось открыть настройки звука Windows.", "AudioSwitch");
        };
        menu.Items.Add(item);
        menu.Closed += (_, _) => menu.PlacementTarget = null;
        return menu;
    }

    private static bool Launch(string uri)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Trace.TraceWarning(ex.Message);
            return false;
        }
    }
}
