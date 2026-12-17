using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Lumen.Tests;

internal static class TestImages
{
    public static string Png(
        string directory,
        string name,
        int width = 320,
        int height = 240,
        uint color = 0xFF30B4A0,
        uint accent = 0xFFF4D35E)
    {
        var path = Path.Combine(directory, name);
        using var bitmap = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
        using (var context = bitmap.CreateDrawingContext())
        {
            var top = Color.FromUInt32(color);
            var bottom = Darken(top, 0.55);
            var gradient = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(top, 0),
                    new GradientStop(bottom, 1),
                },
            };
            context.FillRectangle(gradient, new Rect(0, 0, width, height));
            var accentColor = Color.FromUInt32(accent);
            context.DrawEllipse(
                new SolidColorBrush(Color.FromArgb(120, accentColor.R, accentColor.G, accentColor.B)),
                null,
                new Point(width * 0.72, height * 0.28),
                width * 0.17,
                width * 0.17);
            context.DrawEllipse(
                new SolidColorBrush(Color.FromArgb(36, 255, 255, 255)),
                null,
                new Point(width * 0.22, height * 0.68),
                width * 0.27,
                width * 0.27);
            context.FillRectangle(
                new SolidColorBrush(Color.FromArgb(190, accentColor.R, accentColor.G, accentColor.B)),
                new Rect(width * 0.12, height * 0.72, width * 0.42, height * 0.1));
        }
        bitmap.Save(path, PngBitmapEncoderOptions.Default);
        return path;
    }

    private static Color Darken(Color color, double factor)
        => Color.FromArgb(
            255,
            (byte)(color.R * factor),
            (byte)(color.G * factor),
            (byte)(color.B * factor));
}
