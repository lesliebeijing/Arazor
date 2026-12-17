using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Arazor.Tests.Fixtures;
using Xunit;

namespace Arazor.Tests;

public sealed class InlineTextTests
{
    [AvaloniaFact]
    public void TextBlock_inline_markup_builds_native_inlines_and_keeps_legacy_text()
    {
        var view = new InlineText();
        var window = new Window { Width = 500, Height = 200, Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
        var panel = Assert.IsType<StackPanel>(view.Content);
        var rich = Assert.IsType<TextBlock>(panel.Children[0]);
        var legacy = Assert.IsType<TextBlock>(panel.Children[1]);
        var inlines = rich.Inlines!;

        Assert.Equal("legacy world", legacy.Text);
        Assert.Equal(6, inlines.Count);
        Assert.Equal("Hello", Assert.IsType<Run>(inlines[0]).Text);
        var bold = Assert.IsType<Bold>(inlines[1]);
        Assert.Equal("world", Assert.Single(bold.Inlines.OfType<Run>()).Text);
        var italic = Assert.IsType<Italic>(inlines[2]);
        var span = Assert.IsType<Span>(Assert.Single(italic.Inlines));
        Assert.Equal("nested", Assert.Single(span.Inlines.OfType<Run>()).Text);
        Assert.Equal("under", Assert.Single(Assert.IsType<Underline>(inlines[3]).Inlines.OfType<Run>()).Text);
        Assert.IsType<LineBreak>(inlines[4]);
        var tail = Assert.IsType<Run>(inlines[5]);
        Assert.Equal("tail", tail.Text);
        Assert.Equal(Avalonia.Media.Color.Parse("#7C3A26"), Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(tail.Foreground).Color);

        view.Word = "there";
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
        Assert.Equal("there", Assert.Single(bold.Inlines.OfType<Run>()).Text);
        Assert.Equal("legacy there", legacy.Text);
        window.Close();
    }
}
