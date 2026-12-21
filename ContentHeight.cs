using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AudioSwitch;

internal static class ContentHeight
{
    // WPF can defer propagation of a child height change until the next
    // dispatcher pass. Refresh the path to the measured card synchronously
    // on transitions without invalidating device/item templates or the window.
    internal static void InvalidatePath(FrameworkElement child,FrameworkElement card)
    {
        for (DependencyObject? node=child;node!=null;node=VisualTreeHelper.GetParent(node))
        {
            if (node is UIElement element) element.InvalidateMeasure();
            if (node==card) break;
        }
        card.InvalidateMeasure();
    }

    // Device geometry must be available in the same turn as ItemsSource changes.
    // DesiredSize of the previous tab can remain cached until the next layout pass.
    internal static double Devices(ItemsControl active, ItemsControl offline, Expander section, FrameworkElement empty)
    {
        double rows = LayoutOrder.DeviceRows(active.Items.Cast<AudioDeviceInfo>(),
            offline.Items.Cast<AudioDeviceInfo>(), section.Visibility == Visibility.Visible,
            section.IsExpanded, section.Margin.Top + section.Margin.Bottom);
        if (active.Items.Count == 0 && empty.Visibility == Visibility.Visible)
            rows += NaturalHeight(empty, double.PositiveInfinity);
        return rows;
    }

    internal static double Measure(Border frame, FrameworkElement body, FrameworkElement list,
        FrameworkElement? heading, FrameworkElement speaker, FrameworkElement microphone,
        double width, double scale, double min, double max, double barHeight = 0,
        FrameworkElement? footer = null, double? deviceHeight = null)
    {
        var edges = frame.Margin;
        var border = frame.BorderThickness;
        double frameHeight = edges.Top + edges.Bottom + border.Top + border.Bottom;
        double innerWidth = (width - edges.Left - edges.Right - border.Left - border.Right) / scale;
        double listWidth = innerWidth - body.Margin.Left - body.Margin.Right;
        double height = body.Margin.Top + body.Margin.Bottom + barHeight
            + NaturalHeight(footer, innerWidth)
            + NaturalHeight(speaker, listWidth)
            + NaturalHeight(microphone, listWidth)
            + NaturalHeight(heading, listWidth)
            + (deviceHeight ?? NaturalHeight(list, listWidth));
        return LayoutOrder.FitHeight(frameHeight, height, scale, min, max);
    }

    private static double NaturalHeight(FrameworkElement? block, double width)
    {
        if (block == null || block.Visibility == Visibility.Collapsed) return 0;
        block.Measure(new Size(Math.Max(1, width), double.PositiveInfinity));
        return block.DesiredSize.Height;
    }
}
