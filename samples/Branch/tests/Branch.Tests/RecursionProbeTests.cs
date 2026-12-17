using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Branch.Components;
using Xunit;

namespace Branch.Tests;

public sealed class RecursionProbeTests
{
    [AvaloniaFact]
    public void A_component_can_reference_itself_recursively()
    {
        var window = new Window { Width = 500, Height = 500 };
        window.Content = new RecursionProbe { Depth = 4 };
        window.Show();
        TestUi.Settle(window);

        var labels = TestUi.FindAll<TextBlock>(window)
            .Where(block => block.Text?.StartsWith("depth ", StringComparison.Ordinal) == true)
            .Select(block => block.Text)
            .ToArray();
        Assert.Equal(new[] { "depth 4", "depth 3", "depth 2", "depth 1", "depth 0" }, labels);
        Assert.Equal(5, TestUi.FindAll<RecursionProbe>(window).Length);
        window.Close();
    }
}
