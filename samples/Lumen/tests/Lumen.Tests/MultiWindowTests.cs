using Avalonia;
using Avalonia.Headless.XUnit;
using Lumen.Components;
using Xunit;

namespace Lumen.Tests;

public sealed class MultiWindowTests
{
    [AvaloniaFact]
    public void New_window_loads_its_own_bitmap_and_cleans_it_up_when_closed()
    {
        var directory = TestData.NewDirectory();
        TestImages.Png(directory, "first.png", 320, 240);
        TestImages.Png(directory, "second.png", 200, 100);
        var (window, view) = LumenUi.OpenFolderApp(directory);
        TestUi.WaitUntil(window, () => view.FullImageForTests != null);
        var image = view.SelectedEntryForTests!;

        TestUi.Click(window, TestUi.Button(window, "新窗口"));
        var child = Assert.IsType<ImageDetailWindow>(Assert.Single(view.ChildWindowsForTests));
        var childView = Assert.IsType<ImageDetailView>(child.Content);
        Assert.Contains(image.FileName, child.Title);
        TestUi.WaitUntil(child, () => childView.BitmapForTests?.PixelSize == new PixelSize(320, 240) &&
                                      !childView.IsLoadingForTests);
        Assert.NotNull(childView.ImageViewer);
        Assert.NotSame(view.FullImageForTests, childView.BitmapForTests);

        TestUi.Click(child, TestUi.Button(child, "100%"));
        Assert.InRange(childView.ImageViewer!.ZoomPercent, 99.5, 100.5);

        child.Close();
        TestUi.Settle(window);
        Assert.Empty(view.ChildWindowsForTests);
        Assert.Null(childView.BitmapForTests);
        Assert.True(childView.IsClosedForTests);
        window.Close();
    }

    [AvaloniaFact]
    public void Closing_the_main_window_closes_its_child_windows()
    {
        var directory = TestData.NewDirectory();
        TestImages.Png(directory, "a.png", 300, 200);
        var (window, view) = LumenUi.OpenFolderApp(directory);
        TestUi.WaitUntil(window, () => view.FullImageForTests != null);
        TestUi.Click(window, TestUi.Button(window, "新窗口"));
        var child = Assert.IsType<ImageDetailWindow>(Assert.Single(view.ChildWindowsForTests));
        var childView = Assert.IsType<ImageDetailView>(child.Content);
        TestUi.WaitUntil(child, () => childView.BitmapForTests != null);

        window.Close();

        Assert.Empty(view.ChildWindowsForTests);
        Assert.False(child.IsVisible);
        Assert.Null(childView.BitmapForTests);
        Assert.True(childView.IsClosedForTests);
    }
}
