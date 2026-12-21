using System.Diagnostics;
using System.Text;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Xunit;

namespace LogLens.Tests;

public sealed class PerformanceTests
{
    private readonly ITestOutputHelper _output;

    public PerformanceTests(ITestOutputHelper output) => _output = output;

    [AvaloniaFact]
    public void Ten_thousand_line_initial_load_creates_only_visible_rows()
    {
        var path = Path.Combine(TestData.NewDirectory(), "initial-10k.log");
        File.WriteAllText(path, BuildLines(10_000));
        var (window, view) = LensUi.OpenFreshApp();
        var watch = Stopwatch.StartNew();
        LensUi.OpenFile(window, view, path, pollMs: 1, timeoutMs: 30_000);
        watch.Stop();
        var realized = RealizedLineCount(window);
        var tab = view.ActiveTabForTests!;
        _output.WriteLine($"initial 10000 lines: {watch.ElapsedMilliseconds} ms, buffered {tab.BufferedCount}, " +
                          $"visible {tab.VisibleLines.Count}, realized {realized}");

        Assert.Equal(10_000, tab.BufferedCount);
        Assert.Equal(10_000, tab.VisibleLines.Count);
        Assert.Equal(0, tab.DroppedCount);
        Assert.InRange(realized, 1, 200);
        window.Close();
    }

    [AvaloniaFact]
    public void Appending_ten_thousand_lines_keeps_the_visible_list_and_virtualization()
    {
        var path = Path.Combine(TestData.NewDirectory(), "append-10k.log");
        File.WriteAllText(path, "INFO start\n");
        var (window, view) = LensUi.OpenFreshApp();
        LensUi.OpenFile(window, view, path, pollMs: 1);
        var tab = view.ActiveTabForTests!;
        var addition = BuildLines(10_000, start: 1);

        var watch = Stopwatch.StartNew();
        File.AppendAllText(path, addition);
        TestUi.WaitUntil(window, () => tab.VisibleLines.Count == 10_001, 30_000, 1);
        watch.Stop();
        var realized = RealizedLineCount(window);
        _output.WriteLine($"append 10000 lines: {watch.ElapsedMilliseconds} ms, visible {tab.VisibleLines.Count}, " +
                          $"realized {realized}");

        Assert.Equal(10_001, tab.VisibleLines.Count);
        Assert.Equal(0, tab.DroppedCount);
        Assert.InRange(realized, 1, 200);
        window.Close();
    }

    [AvaloniaFact]
    public void A_hundred_thousand_line_file_keeps_the_buffer_bounded_and_counts_drops()
    {
        var path = Path.Combine(TestData.NewDirectory(), "scan-100k.log");
        File.WriteAllText(path, BuildLines(100_000));
        var (window, view) = LensUi.OpenFreshApp();
        var watch = Stopwatch.StartNew();
        LensUi.OpenFile(window, view, path, pollMs: 1, timeoutMs: 60_000);
        watch.Stop();
        var tab = view.ActiveTabForTests!;
        var realized = RealizedLineCount(window);
        _output.WriteLine($"scan 100000 lines: {watch.ElapsedMilliseconds} ms, buffered {tab.BufferedCount}, " +
                          $"visible {tab.VisibleLines.Count}, dropped {tab.DroppedCount}, realized {realized}");

        Assert.Equal(20_000, tab.BufferedCount);
        Assert.Equal(20_000, tab.VisibleLines.Count);
        Assert.Equal(80_000, tab.DroppedCount);
        Assert.Equal("INFO line 80000", tab.VisibleLines[0].Text);
        Assert.Equal("INFO line 99999", tab.VisibleLines[^1].Text);
        Assert.InRange(realized, 1, 200);
        window.Close();
    }

    private static int RealizedLineCount(Window window)
        => window.GetVisualDescendants()
            .OfType<TextBlock>()
            .Count(text => text.Classes.Contains("logline"));

    private static string BuildLines(int count, int start = 0)
    {
        var builder = new StringBuilder(count * 16);
        for (var i = 0; i < count; i++) builder.Append("INFO line ").Append(start + i).Append('\n');
        return builder.ToString();
    }
}
