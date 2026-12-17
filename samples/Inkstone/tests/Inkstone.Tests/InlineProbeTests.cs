using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless.XUnit;
using Xunit;

namespace Inkstone.Tests;

public sealed class InlineProbeTests
{
    [AvaloniaFact]
    public void The_inline_probe_constructs_native_runs_and_nested_spans()
    {
        var view = new Inkstone.Components.InlineProbe();
        var window = new Window { Width = 520, Height = 200, Content = view };
        window.Show();
        TestUi.Settle(window);
        var text = TestUi.Find<TextBlock>(window, block => block.Inlines is { Count: > 0 });
        var inlines = text.Inlines!;

        Assert.Null(text.Text);
        Assert.Equal(4, inlines.Count);
        Assert.Equal("普通", Assert.IsType<Run>(inlines[0]).Text);
        var bold = Assert.IsType<Bold>(inlines[1]);
        Assert.Equal("粗体", Assert.Single(bold.Inlines.OfType<Run>()).Text);
        Assert.IsType<LineBreak>(inlines[2]);
        var italic = Assert.IsType<Italic>(inlines[3]);
        var span = Assert.IsType<Span>(Assert.Single(italic.Inlines));
        Assert.Equal("斜体里的 span", Assert.Single(span.Inlines.OfType<Run>()).Text);
        window.Close();
    }
}
