using Avalonia.Headless.XUnit;
using Lumen.Services;
using Xunit;

namespace Lumen.Tests;

public sealed class ImageScannerTests
{
    [AvaloniaFact]
    public void Scan_filters_extensions_and_sorts_by_file_name()
    {
        var directory = TestData.NewDirectory();
        TestImages.Png(directory, "b.png", 16, 16);
        File.WriteAllText(Path.Combine(directory, "A.JPG"), "not decoded by the scanner");
        File.WriteAllText(Path.Combine(directory, "c.webp"), "not decoded by the scanner");
        File.WriteAllText(Path.Combine(directory, "ignore.txt"), "no");
        File.WriteAllText(Path.Combine(directory, "also-ignore.bmp!"), "no");

        var entries = ImageScanner.Scan(directory, TestContext.Current.CancellationToken);

        Assert.Equal(new[] { "A.JPG", "b.png", "c.webp" }, entries.Select(entry => entry.FileName));
        Assert.Equal("JPG", entries[0].Extension);
        Assert.True(entries[1].SizeBytes > 0);
    }

    [AvaloniaFact]
    public void An_empty_folder_and_a_missing_folder_are_different()
    {
        Assert.Empty(ImageScanner.Scan(TestData.NewDirectory(), TestContext.Current.CancellationToken));
        Assert.Throws<DirectoryNotFoundException>(() =>
            ImageScanner.Scan(Path.Combine(TestData.NewDirectory(), "missing"), TestContext.Current.CancellationToken));
    }

    [AvaloniaFact]
    public void Scan_honours_cancellation()
    {
        var directory = TestData.NewDirectory();
        TestImages.Png(directory, "one.png", 16, 16);
        using var source = new CancellationTokenSource();
        source.Cancel();
        Assert.Throws<OperationCanceledException>(() => ImageScanner.Scan(directory, source.Token));
    }
}
