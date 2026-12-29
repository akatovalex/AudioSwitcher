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

    // A media session or an app row may change height without a tab click. Use the
    // current physical edge on every pass, including after a manual move or DPI change.
    internal static (double Top,double Height) FitLive(bool reverse,double top,double bottom,
        double? beforeResize,double desired,double minimum,double workTop,double workBottom,double dpi)
    {
        if (!reverse) return Place(top,null,desired,minimum,workTop,workBottom);
        double anchor=beforeResize??bottom;
        double height=Math.Ceiling(desired*dpi)/dpi;
        return Place(top,anchor,height,minimum,workTop,workBottom);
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
            // An edge already flush with the taskbar must not jump by the default inset.
            double bottom = Math.Clamp(anchor, Math.Min(start+minimum,workBottom), workBottom);
            double height = Math.Clamp(desired, minimum, Math.Max(minimum, bottom - start));
            return (bottom - height, height);
        }
        double fit = Math.Clamp(desired, minimum, Math.Max(minimum, end - start));
        double top = double.IsFinite(currentTop) ? currentTop : (start + end - fit) / 2;
        if (top>=workTop && top<start) start=top;
        return (Math.Clamp(top, start, Math.Max(start, end - fit)), fit);
    }

    // Round both edges, not top and height independently: the anchored bottom
    // must remain on the same physical pixel across fractional-DPI layout passes.
    internal static (int Top, int Bottom) VerticalPixels(double top, double height, double scale) =>
        ((int)Math.Round(top * scale), (int)Math.Round((top + height) * scale));

    internal static bool IsExternalSize(double width, double height, double preferredWidth, double workHeight) =>
        Math.Abs(width - preferredWidth) > 2 || Math.Abs(height - workHeight) <= 16;

    internal static (int X, int Y) ScreenPoint(long packed) =>
        (unchecked((short)packed), unchecked((short)(packed >> 16)));

    internal static double MicSpace(double free, double full, double apps)
    {
        double spare=free-Math.Ceiling(apps);
        return spare<30 ? 0 : Math.Min(full,spare);
    }

    internal static double? ValidMiniHeight(double? height) =>
        height is double h && double.IsFinite(h) && h >= 96 && h <= 2000 ? h : null;

    internal static int ClampOrigin(int origin, int extent, int start, int end) =>
        (int)Math.Clamp((long)origin, start, Math.Max((long)start, (long)end - Math.Max(1, extent)));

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
