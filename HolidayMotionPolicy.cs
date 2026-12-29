namespace AudioSwitch;

// Keep visibility decisions independent of WPF so profiles and accessibility rules can be tested together.
internal static class HolidayMotionPolicy
{
    internal static bool Paused(AppSettings settings) => settings.PauseHolidayMotion || settings.ReduceLoad;

    internal static bool ShowSnow(DecorationMode snow, DateTime localDate, bool highContrast) =>
        !highContrast && SeasonalPolicy.Enabled(snow, localDate);

    internal static (bool Lights, bool Snow) Resolve(
        DecorationMode lights, DecorationMode snow, DateTime localDate,
        bool upperStrand, bool lowerStrand, bool paused, bool highContrast, bool windowsAnimations)
    {
        if (paused || highContrast || !windowsAnimations) return (false, false);
        return ((upperStrand || lowerStrand) && SeasonalPolicy.Enabled(lights,localDate),
            ShowSnow(snow,localDate,highContrast));
    }

    internal const int Phases = 8;
    internal const int Samples = 32;
    internal const double CycleSeconds = 4.8;

    // A moving wave of light, with no fully dark frame and no abrupt change at the seam.
    internal static double Brightness(int phase, int sample) =>
        .67 + .33 * Math.Cos(Math.Tau * ((double)sample / Samples - (double)phase / Phases));

    // Each layer repeats a fixed patch of snow, regardless of the size of the desktop.
    internal readonly record struct SnowLayer(int Width, int Height, int Count, double Speed,
        double Drift, double DriftSeconds, double Opacity, double Radius, int Seed);

    internal static IReadOnlyList<SnowLayer> Snow { get; } = [
        new(373, 257, 54, 9,  5, 7.5, .16, 1.0, 124),
        new(431, 313, 39, 15, 9, 6.0, .20, 2.8, 425),
        new(509, 367, 27, 23, 13, 5.2, .26, 4.2, 726)
    ];
}
