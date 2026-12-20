namespace AudioSwitch;

internal enum IconKind { Ring, Speaker, Wave, Dial, Classic }

// Rasterize on a 16-unit grid. WPF and the shell both accept premultiplied BGRA.
internal static class IconPixels
{
    // Small taskbar glyphs need not be regenerated for every one-percent change.
    // Keep nonzero volume distinct from silence and preserve the maximum endpoint.
    internal static int TaskbarVolume(int percent, bool muted)
    {
        int value = Math.Clamp(percent, 0, 100);
        return muted || value == 0 ? 0 : Math.Min(100, ((value + 4) / 5) * 5);
    }

    internal static IconKind Parse(string? key) => key switch
    {
        "Speaker" => IconKind.Speaker,
        "Wave" => IconKind.Wave,
        "Dial" => IconKind.Dial,
        "Classic" => IconKind.Classic,
        _ => IconKind.Ring
    };

    internal static byte[] Render(IconKind kind, int size, int percent, bool muted,
        int accent, int ink, bool mic, int dot)
    {
        if (kind == IconKind.Classic) throw new ArgumentException("Use the classic vector drawing.");
        if (size is < 1 or > 256) throw new ArgumentOutOfRangeException(nameof(size));
        double level = muted ? 0 : Math.Clamp(percent, 0, 100) / 100d;
        double dialAngle = Math.PI * (.75 + 1.5 * level);
        double cos = Math.Cos(dialAngle), sin = Math.Sin(dialAngle);
        bool light = (ink & 255) < 128;
        int track = light ? 0x98a3b1 : 0x647182;
        const int dark = 0x171b23;
        int Pixel(double x, double y)
        {
            if (mic)
            {
                double d = Sq(x - 13.35) + Sq(y - 13.35);
                if (d < 4.8) return dot;
                if (d < 7.5) return light ? 0xffffff : dark;
            }

            double dx = x - 8, dy = y - 8, ay = Math.Abs(dy);
            if (level == 0 || kind == IconKind.Speaker)
            {
                if (x >= .6 && x <= 8.8 && ay < 3 + Math.Max(0, x - 4) * .76)
                    return level > 0 && y >= 14.7 - 13.4 * level ? accent : ink;
                if (level == 0)
                    return Math.Abs(ay - Math.Abs(x - 12.65)) < 1.18 && ay + Math.Abs(x - 12.65) < 4.65 ? ink : -1;
                if (x > 10 && ay <= 2.9 && Math.Abs(x - 11.95 + dy * dy * .15) < .85)
                    return level > .33 ? accent : ink;
                if (x > 12.2 && ay <= 5.15 && Math.Abs(x - 14.72 + dy * dy * .075) < .82)
                    return level > .7 ? accent : ink;
                return -1;
            }

            if (kind == IconKind.Wave)
            {
                int i = (int)((x - .5) / 3);
                double h = i switch { 0 => 4, 1 => 10, 2 => 15, 3 => 8, _ => 5 };
                return i < 5 && Sq(x - (2 + i * 3)) + Sq(Math.Max(0, ay - (h - 2) * level / 2)) <= 1
                    ? i is 0 or 4 ? ink : accent : -1;
            }

            double r2 = Sq(dx) + Sq(dy);
            if (r2 > Sq(7.88)) return -1;
            if (kind == IconKind.Dial)
            {
                if (r2 > Sq(5.92))
                {
                    double angle = (Math.Atan2(dy, dx) + Math.PI * 1.25) % Math.Tau;
                    if (angle <= Math.PI * 1.5) return angle <= Math.PI * 1.5 * level ? accent : track;
                    return r2 > Sq(6.5) ? -1 : dark;
                }
                // A bright radial mark engraved into the face of the knob.
                double along = dx * cos + dy * sin;
                return Sq(Math.Max(0, Math.Max(1.1 - along, along - 4.6))) + Sq(dx * sin - dy * cos) < .92
                    ? 0xffffff : dark;
            }
            if (r2 >= Sq(5.94))
            {
                double arc = (Math.Atan2(dx, -dy) + Math.Tau) % Math.Tau;
                return arc <= Math.Tau * level ? accent : track;
            }
            if (x >= 3.9 && x <= 9 && ay <= 1.8 + Math.Max(0, x - 6) * .77) return ink;
            return x > 10 && ay < 2.1 && Math.Abs(x - 11.55 + .2 * dy * dy) < .74 ? ink : -1;
        }

        const int samples = 4, count = samples * samples;
        var pixels = new byte[size * size * 4];
        double step = 16d / (size * samples);
        int k = 0;
        for (int y = 0; y < size; ++y)
        for (int x = 0; x < size; ++x)
        {
            int r = 0, g = 0, b = 0, a = 0;
            for (int j = 0; j < samples; ++j)
            for (int i = 0; i < samples; ++i)
            {
                int color = Pixel((samples * x + i + .5) * step, (samples * y + j + .5) * step);
                if (color < 0) continue;
                b += color & 255;
                g += (color >> 8) & 255;
                r += (color >> 16) & 255;
                a += 255;
            }
            pixels[k++] = (byte)((b + count/2) / count);
            pixels[k++] = (byte)((g + count/2) / count);
            pixels[k++] = (byte)((r + count/2) / count);
            pixels[k++] = (byte)((a + count/2) / count);
        }
        return pixels;
    }

    private static double Sq(double value) => value * value;
}
