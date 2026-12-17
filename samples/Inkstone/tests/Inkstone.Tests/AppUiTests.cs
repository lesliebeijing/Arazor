using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless.XUnit;
using Inkstone.Models;
using Xunit;

namespace Inkstone.Tests;

public sealed class AppUiTests
{
    [AvaloniaFact]
    public void Loads_a_file_from_the_environment_and_rerenders_on_edit()
    {
        var path = TestData.NewMarkdownFile("# Hello\n\nThis is **bold** and *italic*.");
        var (window, view) = TestUi.OpenFileApp(path);

        Assert.Equal("# Hello\n\nThis is **bold** and *italic*.", view.MarkdownForTests);
        Assert.Equal(Path.GetFullPath(path), view.FilePathForTests);
        Assert.False(view.IsDirtyForTests);
        Assert.Collection(view.PreviewBlocksForTests,
            block => Assert.Equal(1, Assert.IsType<MdHeading>(block).Level),
            block => Assert.IsType<MdParagraph>(block));
        Assert.Contains(TestUi.FindAll<SelectableTextBlock>(window),
            text => TestUi.PlainText(text) == "This is bold and italic.");

        TestUi.Editor(window).Text = "# Changed\n\nNew **strong** text.";
        TestUi.Settle(window);
        TestUi.WaitUntil(window, () => view.PreviewBlocksForTests is [MdHeading { Level: 1 }, MdParagraph]);

        Assert.Equal("# Changed\n\nNew **strong** text.", view.MarkdownForTests);
        Assert.True(view.IsDirtyForTests);
        Assert.Equal("Changed", Assert.IsType<MdText>(Assert.Single(Assert.IsType<MdHeading>(view.PreviewBlocksForTests[0]).Inlines)).Text);
        Assert.Contains(TestUi.FindAll<SelectableTextBlock>(window),
            text => TestUi.PlainText(text) == "New strong text.");
        window.Close();
    }

    [AvaloniaFact]
    public void Empty_state_uses_native_inline_text_markup()
    {
        var (window, view) = TestUi.OpenEmptyApp();
        Assert.Equal("", view.MarkdownForTests);
        Assert.Empty(view.PreviewBlocksForTests);

        var hint = TestUi.Find<TextBlock>(window, block => block.Inlines is { Count: > 0 } &&
                                                            TestUi.PlainText(block).Contains("粗体", StringComparison.Ordinal));
        Assert.Contains("斜体", TestUi.PlainText(hint));
        Assert.Contains(hint.Inlines!.OfType<Bold>(), _ => true);
        Assert.Contains(hint.Inlines!.OfType<Italic>(), _ => true);
        Assert.Contains(hint.Inlines!.OfType<LineBreak>(), _ => true);
        window.Close();
    }

    [AvaloniaFact]
    public void Format_buttons_wrap_the_editor_selection()
    {
        var (window, view) = TestUi.OpenEmptyApp();
        var pairs = new (string Button, string Expected)[]
        {
            ("标题", "# hello"),
            ("粗体", "**hello**"),
            ("斜体", "*hello*"),
            ("代码", "`hello`"),
            ("引用", "> hello"),
            ("列表", "- hello"),
            ("链接", "[hello](https://)"),
            ("图片", "![hello](path/to/image.png)"),
        };

        foreach (var (label, expected) in pairs)
        {
            var editor = TestUi.Editor(window);
            editor.Text = "hello";
            TestUi.Settle(window);
            editor.SelectionStart = 0;
            editor.SelectionEnd = 5;
            editor.Focus();
            TestUi.Settle(window);

            TestUi.Click(window, TestUi.Button(window, label));
            TestUi.Settle(window);
            Assert.Equal(expected, view.MarkdownForTests);
            Assert.Equal("hello", TestUi.Editor(window).SelectedText);
        }
        window.Close();
    }
}
