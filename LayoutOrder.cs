namespace AudioSwitch;

// The fixed middle row contains the scrollable list on every tab.
internal readonly record struct LayoutOrder(int Bar, int Speaker, int Microphone)
{
    public static LayoutOrder For(bool reverse, bool inputs) =>
        new(reverse ? 1 : 0, reverse ? 2 : 0, inputs != reverse ? 0 : 2);

    // The window frame is outside the scale transform. Allow one DIP for
    // fractional font metrics and per-monitor pixel rounding.
    internal static double FitHeight(double frame, double content, double scale, double min, double max) =>
        Math.Clamp(Math.Ceiling(frame + content * scale + 1), min, Math.Max(min, max));

    internal static double DeviceRows(IEnumerable<AudioDeviceInfo> active,
        IEnumerable<AudioDeviceInfo> offline, bool showSection, bool expanded, double headerMargin)
    {
        double height = active.Sum(row => row.ActiveCardHeight + 6);
        if (showSection)
        {
            height += 28 + headerMargin;
            if (expanded) height += 4 + offline.Sum(row => row.OfflineCardHeight + 5);
        }
        return height;
    }

    // In reversed mode retain the bottom edge through both layout passes.
    // The viewport scrolls if there is insufficient room above the tab strip.
    internal static (double Top, double Height) Place(double currentTop, double? fixedBottom,
        double desired, double minimum, double workTop, double workBottom)
    {
        double start = workTop + 4;
        double end = Math.Max(start + minimum, workBottom - 4);
        if (fixedBottom is double anchor && double.IsFinite(anchor))
        {
            double bottom = Math.Clamp(anchor, start + minimum, end);
            double height = Math.Clamp(desired, minimum, Math.Max(minimum, bottom - start));
            return (bottom - height, height);
        }
        double fit = Math.Clamp(desired, minimum, Math.Max(minimum, end - start));
        double top = double.IsFinite(currentTop) ? currentTop : (start + end - fit) / 2;
        return (Math.Clamp(top, start, Math.Max(start, end - fit)), fit);
    }

    internal static double SliderValue(double fraction, double min, double max, double step)
    {
        double delta = Math.Clamp(fraction, 0, 1) * (max - min);
        if (step > 0 && double.IsFinite(step))
            delta = Math.Round(delta / step, MidpointRounding.AwayFromZero) * step;
        return Math.Clamp(min + delta, min, max);
    }

    internal static double Position(double x, double width, double thumb) =>
        width <= thumb ? 0 : Math.Clamp((x - thumb / 2) / (width - thumb), 0, 1);
}
