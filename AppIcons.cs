using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AudioSwitch;

internal static class AppIcons
{
    private static int Rgb(Color c) => c.R << 16 | c.G << 8 | c.B;

    internal static byte[] Pixels(IconKind kind, int size, int percent, bool muted,
        Color accent, Color ink, bool mic, Color dot)
    {
        if (kind != IconKind.Classic)
            return IconPixels.Render(kind, size, percent, muted, Rgb(accent), Rgb(ink), mic, Rgb(dot));

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(size / 256.0, size / 256.0));
            dc.DrawDrawing(IconAssets.CreateMegaphoneDrawing(percent, muted, accent, ink, mic, dot));
            dc.Pop();
        }
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        byte[] pixels = new byte[size * size * 4];
        bitmap.CopyPixels(pixels, size * 4, 0);
        return pixels;
    }

    internal static ImageSource Image(IconKind kind, Color ink, int size = 40,
        int percent = 72, bool muted = false, bool mic = false, bool preview = false)
    {
        if (kind == IconKind.Classic && !preview) return IconAssets.CreateMegaphoneImageSource();
        var pixels = Pixels(kind, size, percent, muted, IconAssets.GetAccentColor(), ink, mic, IconAssets.GetMicColor());
        var image = BitmapSource.Create(size, size, 96, 96, PixelFormats.Pbgra32, null, pixels, size * 4);
        image.Freeze();
        return image;
    }
}
