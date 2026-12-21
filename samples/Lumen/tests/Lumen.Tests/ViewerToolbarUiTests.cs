using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Lumen.Models;
using Xunit;

namespace Lumen.Tests;

public sealed class ViewerToolbarUiTests
{
    [AvaloniaFact]
    public void Zoom_buttons_drive_the_custom_control_and_fit_and_actual_size_are_distinct()
    {
        var (window, view) = LumenUi.OpenFolderApp(ThreeImages());
        TestUi.WaitUntil(window, () => view.FullImageForTests != null && !view.IsLoadingImageForTests);
        var viewer = view.ImageViewer!;

        TestUi.Click(window, TestUi.Button(window, "+"));
        Assert.True(viewer.Zoom > 1.0);
        TestUi.Click(window, TestUi.Button(window, "−"));
        Assert.Equal(1.0, viewer.Zoom);
        TestUi.Click(window, TestUi.Button(window, "100%"));
        Assert.InRange(viewer.ZoomPercent, 99.5, 100.5);
        TestUi.Click(window, TestUi.Button(window, "适应"));
        Assert.Equal(1.0, viewer.Zoom);
        Assert.Equal(0, viewer.Offset.X);
        window.Close();
    }

    [AvaloniaFact]
    public void Previous_next_and_arrow_keys_change_selection_with_wraparound()
    {
        var directory = ThreeImages();
        var (window, view) = LumenUi.OpenFolderApp(directory);
        var entries = view.LibraryForTests!.Entries;
        TestUi.WaitUntil(window, () => view.FullImageForTests != null);

        TestUi.Click(window, TestUi.Button(window, "下一张 ›"));
        TestUi.WaitUntil(window, () => ReferenceEquals(view.SelectedEntryForTests, entries[1]));
        TestUi.Click(window, TestUi.Button(window, "‹ 上一张"));
        TestUi.WaitUntil(window, () => ReferenceEquals(view.SelectedEntryForTests, entries[0]));
        TestUi.Click(window, TestUi.Button(window, "‹ 上一张"));
        TestUi.WaitUntil(window, () => ReferenceEquals(view.SelectedEntryForTests, entries[^1]));

        view.ImageViewer!.Focus();
        TestUi.Settle(window);
        TestUi.Key(window, PhysicalKey.ArrowRight);
        TestUi.WaitUntil(window, () => ReferenceEquals(view.SelectedEntryForTests, entries[0]));
        TestUi.Key(window, PhysicalKey.ArrowLeft);
        TestUi.WaitUntil(window, () => ReferenceEquals(view.SelectedEntryForTests, entries[^1]));
        window.Close();
    }

    [AvaloniaFact]
    public void Plus_minus_zero_and_one_keys_drive_the_viewer_zoom()
    {
        var (window, view) = LumenUi.OpenFolderApp(ThreeImages());
        TestUi.WaitUntil(window, () => view.FullImageForTests != null);
        view.ImageViewer!.Focus();
        TestUi.Settle(window);

        TestUi.Key(window, PhysicalKey.Equal);
        Assert.True(view.ImageViewer!.Zoom > 1.0);
        TestUi.Key(window, PhysicalKey.Minus);
        Assert.Equal(1.0, view.ImageViewer!.Zoom);
        TestUi.Key(window, PhysicalKey.Digit1);
        Assert.InRange(view.ImageViewer!.ZoomPercent, 99.5, 100.5);
        TestUi.Key(window, PhysicalKey.Digit0);
        Assert.Equal(1.0, view.ImageViewer!.Zoom);
        window.Close();
    }

    private static string ThreeImages()
    {
        var directory = TestData.NewDirectory();
        TestImages.Png(directory, "a.png", 320, 240);
        TestImages.Png(directory, "b.png", 200, 100);
        TestImages.Png(directory, "c.png", 240, 320);
        return directory;
    }
}
