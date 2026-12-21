using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Xunit;

namespace Lumen.Tests;

public sealed class SlideshowTests
{
    [AvaloniaFact]
    public void Slideshow_advances_after_the_interval_and_Escape_stops_it()
    {
        var directory = TestData.NewDirectory();
        TestImages.Png(directory, "a.png", 200, 100);
        TestImages.Png(directory, "b.png", 200, 100);
        var (window, view) = LumenUi.OpenFolderApp(directory);
        TestUi.WaitUntil(window, () => view.FullImageForTests != null);
        var first = view.SelectedEntryForTests!;

        TestUi.Click(window, TestUi.Button(window, "幻灯片"));
        Assert.True(view.IsSlideshowRunningForTests);
        TestUi.WaitUntil(window, () => !ReferenceEquals(view.SelectedEntryForTests, first), 5000);
        Assert.NotNull(TestUi.Button(window, "停止"));

        TestUi.Click(window, TestUi.Button(window, "停止"));
        Assert.False(view.IsSlideshowRunningForTests);
        Assert.NotNull(TestUi.Button(window, "幻灯片"));

        TestUi.Click(window, TestUi.Button(window, "幻灯片"));
        Assert.True(view.IsSlideshowRunningForTests);
        TestUi.Key(window, PhysicalKey.Escape);
        Assert.False(view.IsSlideshowRunningForTests);
        Assert.NotNull(TestUi.Button(window, "幻灯片"));
        window.Close();
    }
}
