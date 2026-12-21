using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using LogLens.Models;
using Xunit;

namespace LogLens.Tests;

public sealed class VirtualizationTests
{
    [AvaloniaFact]
    public void A_large_log_file_only_realizes_the_visible_rows_and_follows_the_end()
    {
        var path = Path.Combine(TestData.NewDirectory(), "large.log");
        File.WriteAllText(path, string.Concat(Enumerable.Range(0, 10_000).Select(i => $"INFO line {i}\n")));
        var (window, view) = LensUi.OpenFreshApp();
        LensUi.OpenFile(window, view, path);

        var realized = window.GetVisualDescendants()
            .OfType<TextBlock>()
            .Where(text => text.Classes.Contains("logline"))
            .ToArray();

        Assert.True(realized.Length > 0, "the first rows should be realized");
        Assert.True(realized.Length < 200, $"expected a virtualized window of rows, got {realized.Length}");
        Assert.Contains(realized, text => text.Text == "INFO line 9999");
        Assert.Equal(10_000, view.VisibleCountForTests);
        window.Close();
    }
}
