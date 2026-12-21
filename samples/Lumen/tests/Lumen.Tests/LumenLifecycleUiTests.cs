using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Xunit;

namespace Lumen.Tests;

public sealed class LumenLifecycleUiTests
{
    [AvaloniaFact]
    public void Closing_the_main_window_clears_thumbnail_leases_and_the_full_image()
    {
        var directory = TestData.NewDirectory();
        for (var i = 0; i < 5; i++) TestImages.Png(directory, $"image-{i}.png", 80, 60);
        var (window, view) = LumenUi.OpenFolderApp(directory);
        TestUi.WaitUntil(window, () => view.FullImageForTests != null);
        var library = view.LibraryForTests!;
        TestUi.WaitUntil(window, () => library.Thumbnails.ActiveLeases > 0);

        window.Close();

        Assert.Equal(0, library.Thumbnails.CachedCount);
        Assert.Equal(0, library.Thumbnails.ActiveLeases);
        Assert.Null(view.FullImageForTests);
    }

    [AvaloniaFact]
    public void Switching_folders_disposes_the_old_thumbnail_service_after_its_views_unmount()
    {
        var oldDirectory = TestData.NewDirectory();
        var newDirectory = TestData.NewDirectory();
        for (var i = 0; i < 4; i++) TestImages.Png(oldDirectory, $"old-{i}.png", 80, 60);
        TestImages.Png(newDirectory, "new.png", 100, 100);
        var (window, view) = LumenUi.OpenFolderApp(oldDirectory);
        TestUi.WaitUntil(window, () => view.FullImageForTests != null);
        var oldLibrary = view.LibraryForTests!;
        TestUi.WaitUntil(window, () => oldLibrary.Thumbnails.ActiveLeases > 0);

        TestUi.Click(window, TestUi.Button(window, "打开文件夹…"));
        var dialog = TestUi.Find<Lumen.Components.TextPromptDialog>(window);
        TestUi.SetText(window, "例如：/Users/you/Pictures", newDirectory);
        TestUi.Click(window, TestUi.Button(dialog, "打开"));
        TestUi.WaitUntil(window, () => view.LibraryForTests?.FolderPath == newDirectory);

        TestUi.WaitUntil(window, () => oldLibrary.Thumbnails.CachedCount == 0 &&
                                      oldLibrary.Thumbnails.ActiveLeases == 0);
        TestUi.WaitUntil(window, () => view.FullImageForTests?.PixelSize == new PixelSize(100, 100));
        window.Close();
    }

    [AvaloniaFact]
    public void A_corrupt_image_shows_an_error_and_selecting_a_good_image_recovers()
    {
        var directory = TestData.NewDirectory();
        TestImages.Png(directory, "a.png", 320, 240);
        File.WriteAllText(Path.Combine(directory, "b.png"), "not a png");
        var (window, view) = LumenUi.OpenFolderApp(directory);
        var entries = view.LibraryForTests!.Entries;
        TestUi.WaitUntil(window, () => view.FullImageForTests?.PixelSize == new PixelSize(320, 240));

        TestUi.Find<ListBox>(window).SelectedItem = entries[1];

        TestUi.WaitUntil(window, () => view.ImageErrorForTests.Length > 0 && !view.IsLoadingImageForTests);
        Assert.Contains("b.png", view.ImageErrorForTests);
        Assert.Null(view.FullImageForTests);
        Assert.Same(entries[1], view.SelectedEntryForTests);

        TestUi.Find<ListBox>(window).SelectedItem = entries[0];
        TestUi.WaitUntil(window, () => view.FullImageForTests?.PixelSize == new PixelSize(320, 240));
        Assert.Equal("", view.ImageErrorForTests);
        window.Close();
    }

    [AvaloniaFact]
    public void Rapid_selection_changes_end_on_the_newest_image()
    {
        var directory = TestData.NewDirectory();
        TestImages.Png(directory, "a.png", 320, 240);
        TestImages.Png(directory, "b.png", 200, 100);
        TestImages.Png(directory, "c.png", 240, 320);
        var (window, view) = LumenUi.OpenFolderApp(directory);
        var entries = view.LibraryForTests!.Entries;
        TestUi.WaitUntil(window, () => view.FullImageForTests != null);
        var list = TestUi.Find<ListBox>(window);

        list.SelectedItem = entries[1];
        list.SelectedItem = entries[2];
        TestUi.Settle(window);

        TestUi.WaitUntil(window, () => ReferenceEquals(view.SelectedEntryForTests, entries[2]) &&
                                      view.FullImageForTests?.PixelSize == new PixelSize(240, 320));
        Assert.Equal("", view.ImageErrorForTests);
        window.Close();
    }
}
