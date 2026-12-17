using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Lumen.Components;
using Lumen.Controls;
using Xunit;

namespace Lumen.Tests;

public sealed class ImageProbeTests
{
    [AvaloniaFact]
    public async Task Pngs_can_be_decoded_on_a_background_task()
    {
        var path = TestImages.Png(TestData.NewDirectory(), "decode.png", 320, 240);

        var bitmap = await Task.Run(() =>
        {
            using var stream = File.OpenRead(path);
            return new Bitmap(stream);
        });

        using (bitmap) Assert.Equal(new PixelSize(320, 240), bitmap.PixelSize);
    }

    [AvaloniaFact]
    public void Arazor_can_use_the_custom_zoomable_control_with_a_bitmap_binding()
    {
        var path = TestImages.Png(TestData.NewDirectory(), "probe.png", 320, 240);
        using var bitmap = new Bitmap(path);
        var window = new Window
        {
            Width = 520,
            Height = 420,
            Content = new ImageProbe { Picture = bitmap },
        };
        window.Show();
        TestUi.Settle(window);

        var control = TestUi.Find<ZoomableImage>(window);
        Assert.Same(bitmap, control.Source);
        Assert.True(control.Bounds.Width > 0 && control.Bounds.Height > 0);
        window.Close();
    }
}
