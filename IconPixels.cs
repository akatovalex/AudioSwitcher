namespace AudioSwitch;

internal enum IconKind { Ring, Speaker, Wave, Dial, Classic, Tree }

// Rasterize on a 16-unit grid. WPF and the shell both accept premultiplied BGRA.
internal static class IconPixels
{
    // Use the same value as the notification icon. The window caches only 48 bitmaps.
    internal static int TaskbarVolume(int percent, bool muted) => muted ? 0 : Math.Clamp(percent, 0, 100);

    internal static IconKind Parse(string? key) => key switch
    {
        "Speaker" => IconKind.Speaker,
        "Wave" => IconKind.Wave,
        "Dial" => IconKind.Dial,
        "Classic" => IconKind.Classic,
        "Tree" => IconKind.Tree,
        _ => IconKind.Ring
    };

    internal static int TreeStage(int percent,bool muted)=>(TaskbarVolume(percent,muted)+9)/10;

    private static int Blend(int a,int b,int percent)
    {
        int Channel(int shift)=>(((a>>shift&255)*(100-percent)+(b>>shift&255)*percent+50)/100)<<shift;
        return Channel(16)|Channel(8)|Channel(0);
    }

    // Nine lamps in three tiers, with the tenth step lighting the star.
    private static readonly (double X,double Y)[] Lamps=[
        (3.25,11.95),(6.1,12.7),(9,12.4),(11.75,11.55),
        (5.1,8.65),(8,9.25),(10.85,8.55),(6.65,5.65),(9.35,5.65)
    ];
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
        int stage=TreeStage(percent,muted);
        int pine=Blend(0x10644c,accent,30);
        int edge=Blend(0x28a77a,light?0x103e32:0xc0ffdf,light?54:40);
        int unlit=Blend(pine,0x08251e,63);
        int cool=Blend(accent,0xffffff,68);
        int warm=light?0xffb721:0xffd05a;
        int Tree(double x,double y)
        {
            double dx=Math.Abs(x-8);
            if(y>=14 && y<=15.8 && dx<1.35)return light?0x734524:0xe4ab66;
            double sy=Math.Abs(y-1.94);
            if(dx+sy+Math.Min(dx,sy)*1.3<=1.95)return stage==10?warm:edge;
            if(y<1.7 || y>14.25)return -1;
            double extent=y<6.96?(y-1.7)*.79:y<10.3?(y-3.8)*.87:(y-6.2)*.94;
            if(dx>extent)return -1;
            for(int i=0;i<Lamps.Length;i++)
            {
                var lamp=Lamps[i];
                double d=Sq(x-lamp.X)+Sq(y-lamp.Y);
                if(d<1.13)
                {
                    if(i>=stage)return unlit;
                    return (i%3) switch {0=>warm,1=>cool,_=>0xff7379};
                }
                if(i<stage && d<1.72)return 0x16342e;
            }
            if(dx>extent-.72 || y is >6.45 and <6.96 or >9.77 and <10.3 or >13.63)return edge;
            return pine;
        }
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

            if (kind == IconKind.Tree) return Tree(x,y);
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
