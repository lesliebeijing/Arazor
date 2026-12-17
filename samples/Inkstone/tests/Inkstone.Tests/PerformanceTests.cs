using System.Diagnostics;
using System.Text;
using Avalonia.Headless.XUnit;
using Inkstone.Services;
using Xunit;

namespace Inkstone.Tests;

public sealed class PerformanceTests
{
    private readonly ITestOutputHelper _output;

    public PerformanceTests(ITestOutputHelper output) => _output = output;

    [AvaloniaFact]
    public void Sixty_kilobytes_of_markdown_parses_and_updates_the_preview()
    {
        var source = BuildLargeDocument();
        Assert.InRange(source.Length, 60_000, 80_000);

        var parseWatch = Stopwatch.StartNew();
        var parsed = MarkdownParser.Parse(source);
        parseWatch.Stop();
        _output.WriteLine($"parse {source.Length} chars / {parsed.Count} blocks: {parseWatch.ElapsedMilliseconds} ms");
        Assert.True(parseWatch.ElapsedMilliseconds < 2000);

        var (window, view) = TestUi.OpenEmptyApp();
        var previewWatch = Stopwatch.StartNew();
        TestUi.Editor(window).Text = source;
        TestUi.Settle(window);
        TestUi.WaitUntil(window, () => view.PreviewBlocksForTests.Count == parsed.Count, 30000);
        previewWatch.Stop();
        var blocks = view.PreviewBlocksForTests.Count;
        _output.WriteLine($"editor + preview update: {previewWatch.ElapsedMilliseconds} ms; blocks {blocks}");
        Assert.True(previewWatch.ElapsedMilliseconds < 15000);
        Assert.True(blocks > 200);

        for (var i = 0; i < 60; i++)
        {
            TestUi.Editor(window).Text = $"# Draft {i}\n\nText **bold {i}** and *italic*.";
            TestUi.Settle(window);
        }
        Assert.Equal(2, view.PreviewBlocksForTests.Count);
        window.Close();
    }

    private static string BuildLargeDocument()
    {
        var builder = new StringBuilder();
        var i = 0;
        while (builder.Length < 60_000)
        {
            builder.Append("## Section ").Append(i).Append("\n\n");
            builder.Append("A paragraph with **bold ").Append(i).Append("**, *italic*, `inline code`, and a ")
                .Append("[link](https://example.com). ").Append("It is deliberately ordinary prose for a long note.")
                .Append("\n\n");
            i++;
        }
        return builder.ToString();
    }
}
