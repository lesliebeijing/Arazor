using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Xunit;

namespace Lumen.Tests;

public sealed class ScreenshotTests
{
    [AvaloniaFact]
    public void Saves_the_sample_screenshot_when_requested()
    {
        var output = Environment.GetEnvironmentVariable(TestData.ScreenshotEnvironmentVariable);
        if (string.IsNullOrWhiteSpace(output)) return;

        var directory = TestData.NewDirectory();
        TestImages.Png(directory, "alpine-dawn.png", 1600, 1000, 0xFF1D4ED8, 0xFF93C5FD);
        TestImages.Png(directory, "canopy.png", 1280, 1600, 0xFF047857, 0xFFFDE68A);
        TestImages.Png(directory, "coral-bay.png", 1600, 1000, 0xFFBE123C, 0xFFFDBA74);
        TestImages.Png(directory, "ember.png", 1800, 1100, 0xFF92400E, 0xFFFBBF24);
        TestImages.Png(directory, "fogline.png", 1400, 1000, 0xFF334155, 0xFFCBD5E1);
        TestImages.Png(directory, "night-tide.png", 1600, 1100, 0xFF1E1B4B, 0xFF818CF8);
        TestImages.Png(directory, "quartz.png", 1400, 1000, 0xFF6D28D9, 0xFFFFFFFF);
        TestImages.Png(directory, "sunroom.png", 1200, 1200, 0xFF0F766E, 0xFFFDE047);

        var (window, view) = LumenUi.OpenFolderApp(directory);
        var entries = view.LibraryForTests!.Entries;
        TestUi.Find<Avalonia.Controls.ListBox>(window).SelectedItem = entries[3];
        TestUi.WaitUntil(window, () => ReferenceEquals(view.SelectedEntryForTests, entries[3]) &&
                                      view.FullImageForTests?.PixelSize == new Avalonia.PixelSize(1800, 1100));
        TestUi.PumpFor(window, 180);
        TestUi.Settle(window);

        var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        frame.Save(output, PngBitmapEncoderOptions.Default);
        Assert.True(File.Exists(output));
        window.Close();
    }
}
