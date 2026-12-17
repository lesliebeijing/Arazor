using Avalonia.Headless.XUnit;
using Inkstone.Components;
using Xunit;

namespace Inkstone.Tests;

public sealed class ImageBlocksUiTests
{
    [AvaloniaFact]
    public void Relative_image_loads_and_removing_the_block_closes_its_bitmap()
    {
        var directory = TestData.NewDirectory();
        File.Copy(TestData.LogoPath(), Path.Combine(directory, "logo.png"));
        var note = Path.Combine(directory, "note.md");
        File.WriteAllText(note, "Before\n\n![Arazor 标志](logo.png)\n\nAfter");
        var (window, view) = TestUi.OpenFileApp(note);

        TestUi.WaitUntil(window, () => view.PreviewBlocksForTests.OfType<Inkstone.Models.MdImageBlock>().Count() == 1);
        TestUi.WaitUntil(window, () => TestUi.FindAll<MarkdownImageBlock>(window).Any(block => block.BitmapForTests != null), 5000);
        var image = TestUi.FindAll<MarkdownImageBlock>(window).Single(block => block.BitmapForTests != null);
        Assert.False(image.IsLoadingForTests);
        Assert.Equal("", image.ErrorForTests);
        Assert.NotNull(image.BitmapForTests);
        Assert.True(image.BitmapForTests!.PixelSize.Width > 0);

        TestUi.Editor(window).Text = "Text only now";
        TestUi.Settle(window);
        TestUi.WaitUntil(window, () => !view.PreviewBlocksForTests.OfType<Inkstone.Models.MdImageBlock>().Any());
        TestUi.WaitUntil(window, () => image.IsClosedForTests);
        Assert.Null(image.BitmapForTests);
        window.Close();
    }

    [AvaloniaFact]
    public void Missing_remote_and_unsaved_relative_images_show_error_cards()
    {
        var directory = TestData.NewDirectory();
        var missing = Path.Combine(directory, "missing.md");
        File.WriteAllText(missing, "![Missing](nope.png)\n\n![Remote](https://example.com/a.png)");
        var (window, view) = TestUi.OpenFileApp(missing);
        TestUi.WaitUntil(window, () => TestUi.FindAll<MarkdownImageBlock>(window).Any(block => block.ErrorForTests.Contains("找不到图片")));
        TestUi.WaitUntil(window, () => TestUi.FindAll<MarkdownImageBlock>(window).Any(block => block.ErrorForTests.Contains("不支持远程图片")));
        Assert.All(TestUi.FindAll<MarkdownImageBlock>(window), block => Assert.Null(block.BitmapForTests));
        window.Close();

        var (emptyWindow, emptyView) = TestUi.OpenEmptyApp();
        TestUi.Editor(emptyWindow).Text = "![Pending](pending.png)";
        TestUi.Settle(emptyWindow);
        TestUi.WaitUntil(emptyWindow, () => emptyView.PreviewBlocksForTests.OfType<Inkstone.Models.MdImageBlock>().Count() == 1);
        TestUi.WaitUntil(emptyWindow, () => TestUi.FindAll<MarkdownImageBlock>(emptyWindow)
            .Any(block => block.ErrorForTests.Contains("需要先保存")));
        emptyWindow.Close();
    }

    [AvaloniaFact]
    public void Closing_the_window_stops_loaded_image_blocks()
    {
        var directory = TestData.NewDirectory();
        File.Copy(TestData.LogoPath(), Path.Combine(directory, "logo.png"));
        var note = Path.Combine(directory, "close.md");
        File.WriteAllText(note, "![Logo](logo.png)");
        var (window, view) = TestUi.OpenFileApp(note);
        TestUi.WaitUntil(window, () => TestUi.FindAll<MarkdownImageBlock>(window).Any(block => block.BitmapForTests != null), 5000);
        var image = TestUi.FindAll<MarkdownImageBlock>(window).Single();

        window.Close();

        Assert.True(image.IsClosedForTests);
        Assert.Null(image.BitmapForTests);
        Assert.NotNull(view);
    }

    [AvaloniaFact]
    public void Changing_the_image_path_reloads_the_bitmap()
    {
        var directory = TestData.NewDirectory();
        File.Copy(TestData.LogoPath(), Path.Combine(directory, "one.png"));
        File.Copy(Path.Combine(TestData.RepositoryRootForTests(), "samples", "Lumen", "Screenshot.png"),
            Path.Combine(directory, "two.png"));
        var note = Path.Combine(directory, "switch.md");
        File.WriteAllText(note, "![One](one.png)");
        var (window, view) = TestUi.OpenFileApp(note);
        TestUi.WaitUntil(window, () => TestUi.FindAll<MarkdownImageBlock>(window).Any(block => block.BitmapForTests != null), 5000);
        var first = TestUi.FindAll<MarkdownImageBlock>(window).Single().BitmapForTests;
        Assert.NotNull(first);

        TestUi.Editor(window).Text = "![Two](two.png)";
        TestUi.Settle(window);
        TestUi.WaitUntil(window, () => view.PreviewBlocksForTests.OfType<Inkstone.Models.MdImageBlock>()
            .Any(block => block.Source == "two.png"));
        TestUi.WaitUntil(window, () => TestUi.FindAll<MarkdownImageBlock>(window)
            .Any(block => block.BitmapForTests != null && !ReferenceEquals(block.BitmapForTests, first)), 5000);
        Assert.NotNull(TestUi.FindAll<MarkdownImageBlock>(window).Single().BitmapForTests);
        window.Close();
    }
}
