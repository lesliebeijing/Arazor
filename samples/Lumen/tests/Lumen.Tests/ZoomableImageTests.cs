using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Lumen.Controls;
using Xunit;

namespace Lumen.Tests;

public sealed class ZoomableImageTests
{
    [AvaloniaFact]
    public void Wheel_zoom_is_anchored_and_fit_and_actual_size_are_reachable()
    {
        var (window, control, bitmap) = OpenControl();
        using (bitmap)
        {
            Assert.Equal(1.0, control.Zoom);
            Assert.Equal(0, control.Offset.X);
            Assert.Equal(0, control.Offset.Y);
            var anchor = ToWindow(control, new Point(control.Bounds.Width * 0.3, control.Bounds.Height * 0.4));
            Assert.True(anchor.HasValue);

            window.MouseWheel(anchor.Value, new Vector(0, 1), RawInputModifiers.None);
            TestUi.Settle(window);

            Assert.True(control.Zoom > 1.0);
            Assert.True(control.ZoomPercent > 100);
            control.FitToWindow();
            Assert.Equal(1.0, control.Zoom);
            Assert.Equal(0, control.Offset.X);

            control.ZoomToActual();
            Assert.InRange(control.ZoomPercent, 99.5, 100.5);
            control.ZoomOut();
            Assert.True(control.Zoom < 1.0 / Math.Min(control.Bounds.Width / 320.0, control.Bounds.Height / 240.0));
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Dragging_pans_within_clamped_bounds_and_a_new_source_resets_the_view()
    {
        var directory = TestData.NewDirectory();
        var firstPath = TestImages.Png(directory, "first.png", 320, 240);
        var secondPath = TestImages.Png(directory, "second.png", 320, 240);
        using var first = new Bitmap(firstPath);
        using var second = new Bitmap(secondPath);
        var control = new ZoomableImage { Source = first };
        var window = new Window { Width = 500, Height = 400, Content = control };
        window.Show();
        TestUi.Settle(window);

        control.ZoomTo(3.0, new Point(control.Bounds.Width / 2, control.Bounds.Height / 2));
        var center = ToWindow(control, new Point(control.Bounds.Width / 2, control.Bounds.Height / 2));
        Assert.True(center.HasValue);
        window.MouseDown(center.Value, MouseButton.Left, RawInputModifiers.None);
        TestUi.Settle(window);
        window.MouseMove(center.Value + new Vector(500, 400), RawInputModifiers.LeftMouseButton);
        TestUi.Settle(window);
        window.MouseUp(center.Value + new Vector(500, 400), MouseButton.Left, RawInputModifiers.None);
        TestUi.Settle(window);

        var fit = Math.Min(control.Bounds.Width / 320.0, control.Bounds.Height / 240.0);
        var maxX = (320 * fit * control.Zoom - control.Bounds.Width) / 2;
        var maxY = (240 * fit * control.Zoom - control.Bounds.Height) / 2;
        Assert.InRange(control.Offset.X, -maxX, maxX);
        Assert.InRange(control.Offset.Y, -maxY, maxY);
        Assert.True(control.Offset.X > 0 || control.Offset.Y > 0);

        control.Source = second;
        Assert.Equal(1.0, control.Zoom);
        Assert.Equal(0, control.Offset.X);
        Assert.Equal(0, control.Offset.Y);
        window.Close();
    }

    private static (Window Window, ZoomableImage Control, Bitmap Bitmap) OpenControl()
    {
        var path = TestImages.Png(TestData.NewDirectory(), "zoom.png", 320, 240);
        var bitmap = new Bitmap(path);
        var control = new ZoomableImage { Source = bitmap };
        var window = new Window { Width = 500, Height = 400, Content = control };
        window.Show();
        TestUi.Settle(window);
        Assert.True(control.Bounds.Width > 0 && control.Bounds.Height > 0);
        return (window, control, bitmap);
    }

    private static Point? ToWindow(Control control, Point point)
        => control.TranslatePoint(point, TopLevel.GetTopLevel(control)!);
}
