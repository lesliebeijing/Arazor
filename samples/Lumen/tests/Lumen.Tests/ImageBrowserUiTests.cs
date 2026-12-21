using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Lumen.Components;
using Xunit;

namespace Lumen.Tests;

public sealed class ImageBrowserUiTests
{
    [AvaloniaFact]
    public void Opening_a_folder_scans_sorts_selects_the_first_image_and_loads_thumbnails()
    {
        var directory = TestData.NewDirectory();
        TestImages.Png(directory, "c.png", 200, 100);
        TestImages.Png(directory, "a.png", 320, 240);
        TestImages.Png(directory, "b.png", 200, 100);

        var (window, view) = LumenUi.OpenFolderApp(directory);

        var library = view.LibraryForTests!;
        Assert.Equal(new[] { "a.png", "b.png", "c.png" }, library.Entries.Select(entry => entry.FileName));
        Assert.Same(library.Entries[0], view.SelectedEntryForTests);
        TestUi.WaitUntil(window, () => view.FullImageForTests?.PixelSize == new PixelSize(320, 240) &&
                                      !view.IsLoadingImageForTests);
        Assert.Equal(3, TestUi.FindAll<ThumbnailTile>(window).Length);
        TestUi.WaitUntil(window, () =>
            TestUi.FindAll<Image>(window).Count(image => image.Source is Bitmap) == 3);
        window.Close();
    }

    [AvaloniaFact]
    public void A_long_folder_is_virtualized_and_selecting_the_last_item_loads_it()
    {
        var directory = TestData.NewDirectory();
        for (var i = 0; i < 30; i++)
            TestImages.Png(directory, $"image-{i:00}.png", 40, 30);

        var (window, view) = LumenUi.OpenFolderApp(directory);
        var entries = view.LibraryForTests!.Entries;
        Assert.Equal(30, entries.Count);
        TestUi.WaitUntil(window, () => TestUi.FindAll<ThumbnailTile>(window).Length is > 0 and < 30);
        var tiles = TestUi.FindAll<ThumbnailTile>(window).Length;
        Assert.InRange(tiles, 1, 29);

        var list = TestUi.Find<ListBox>(window);
        list.SelectedItem = entries[^1];
        TestUi.WaitUntil(window, () => ReferenceEquals(view.SelectedEntryForTests, entries[^1]) &&
                                      view.FullImageForTests?.PixelSize == new PixelSize(40, 30));

        Assert.True(view.LibraryForTests!.Thumbnails.ActiveLeases < entries.Count);
        Assert.True(TestUi.FindAll<ThumbnailTile>(window).Length < entries.Count);
        window.Close();
    }

    [AvaloniaFact]
    public void Selecting_another_entry_replaces_the_full_image()
    {
        var directory = TestData.NewDirectory();
        TestImages.Png(directory, "a.png", 320, 240);
        TestImages.Png(directory, "b.png", 200, 100);
        var (window, view) = LumenUi.OpenFolderApp(directory);
        TestUi.WaitUntil(window, () => view.FullImageForTests?.PixelSize == new PixelSize(320, 240));
        var entries = view.LibraryForTests!.Entries;

        TestUi.Find<ListBox>(window).SelectedItem = entries[1];

        TestUi.WaitUntil(window, () => view.FullImageForTests?.PixelSize == new PixelSize(200, 100));
        Assert.Same(entries[1], view.SelectedEntryForTests);
        Assert.Equal("", view.ImageErrorForTests);
        window.Close();
    }

    [AvaloniaFact]
    public void An_empty_folder_and_a_missing_folder_have_explicit_states()
    {
        var empty = TestData.NewDirectory();
        var (window, view) = LumenUi.OpenFolderApp(empty);
        Assert.NotNull(view.LibraryForTests);
        Assert.Empty(view.LibraryForTests!.Entries);
        Assert.Null(view.SelectedEntryForTests);
        Assert.Null(view.FullImageForTests);
        Assert.Contains(TestUi.FindAll<TextBlock>(window), block => block.Text == "这个文件夹里没有支持的图片");
        window.Close();

        var missing = Path.Combine(TestData.NewDirectory(), "nope");
        TestData.SetFolder(missing);
        var missingWindow = new MainWindow();
        missingWindow.Show();
        TestUi.Settle(missingWindow);
        TestData.ClearFolder();
        var missingView = Assert.IsType<MainView>(missingWindow.Content);
        Assert.Null(missingView.LibraryForTests);
        Assert.Contains("找不到文件夹", missingView.NoticeForTests);
        missingWindow.Close();
    }
}
