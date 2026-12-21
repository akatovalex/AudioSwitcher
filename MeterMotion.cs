using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AudioSwitch;

internal static class MeterMotion
{
    public static void Clear(ScaleTransform meter)
    {
        if (meter.HasAnimatedProperties) meter.BeginAnimation(ScaleTransform.ScaleXProperty,null);
        meter.ScaleX=0;
    }

    // Interpolate between endpoint samples on the compositor, without making
    // a Core Audio call on every frame. Never stack animation clocks.
    public static void Show(ScaleTransform meter, double level, AppSettings settings)
    {
        if (!settings.SignalMeters) level=0;
        var from = meter.ScaleX;
        meter.ScaleX = level;
        if (settings.ReduceLoad || Math.Abs(from - level) < .002)
        {
            if (meter.HasAnimatedProperties) meter.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            return;
        }
        meter.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(
            from, level, TimeSpan.FromMilliseconds(72)) { FillBehavior = FillBehavior.Stop });
    }
}
