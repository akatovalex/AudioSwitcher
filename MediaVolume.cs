using System.Windows;
using System.Windows.Controls;

namespace AudioSwitch;

// Both mini views control the current output, exactly like the normal mixer.
internal static class MediaVolume
{
    internal static void ApplyLabels(bool mini, AppSettings settings, Grid header,
        TextBlock name, TextBlock percentage, TextBlock inlinePercentage)
    {
        var labels=OutputLabels.For(mini,settings);
        header.Visibility=name.Visibility=labels.Name ? Visibility.Visible : Visibility.Collapsed;
        percentage.Visibility=labels.HeaderPercent ? Visibility.Visible : Visibility.Collapsed;
        inlinePercentage.Visibility=labels.InlinePercent ? Visibility.Visible : Visibility.Collapsed;
    }
}
