using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Lumen.Components;
using Lumen.Services;
using Xunit;

namespace Lumen.Tests;

public sealed class PerformanceTests
{
    private readonly ITestOutputHelper _output;

    public PerformanceTests(ITestOutputHelper output) => _output = output;

    [AvaloniaFact]
    public void Three_hundred_images_are_scanned_virtualized_and_open_quickly()
    {
        var directory = TestData.NewDirectory();
        var template = TestImages.Png(TestData.NewDirectory(), "template.png", 320, 240);
        for (var i = 0; i < 300; i++) File.Copy(template, Path.Combine(directory, $"photo-{i:000}.png"));

        var scanWatch = Stopwatch.StartNew();
        var scanned = ImageScanner.Scan(directory, TestContext.Current.CancellationToken);
        scanWatch.Stop();
        Assert.Equal(300, scanned.Count);

        TestData.SetFolder(directory);
        var watch = Stopwatch.StartNew();
        var (window, view) = LumenUi.OpenApp();
        TestData.ClearFolder();
        TestUi.WaitUntil(window, () => view.LibraryForTests?.Entries.Count == 300, 15000, 2);
        watch.Stop();
        var library = view.LibraryForTests!;
        TestUi.WaitUntil(window, () => TestUi.FindAll<ThumbnailTile>(window).Length > 0);
        var tiles = TestUi.FindAll<ThumbnailTile>(window).Length;
        var controls = TestUi.Descendants(window).OfType<Control>().Count();
        _output.WriteLine($"scan 300 files: {scanWatch.ElapsedMilliseconds} ms; " +
                          $"open + scan + list: {watch.ElapsedMilliseconds} ms; " +
                          $"tiles {tiles}; controls {controls}");
        Assert.InRange(tiles, 1, 299);

        TestUi.WaitUntil(window, () => view.FullImageForTests != null && !view.IsLoadingImageForTests);
        var target = library.Entries[150];
        watch.Restart();
        TestUi.Find<ListBox>(window).SelectedItem = target;
        TestUi.WaitUntil(window, () => ReferenceEquals(view.SelectedEntryForTests, target) &&
                                      view.FullImageForTests?.PixelSize == new PixelSize(320, 240));
        watch.Stop();
        _output.WriteLine($"select + decode full image: {watch.ElapsedMilliseconds} ms; " +
                          $"thumbnails cache {library.Thumbnails.CachedCount}, active {library.Thumbnails.ActiveLeases}, " +
                          $"decoded {library.Thumbnails.DecodedCount}");
        Assert.Equal(new PixelSize(320, 240), view.FullImageForTests!.PixelSize);
        window.Close();
    }
}
