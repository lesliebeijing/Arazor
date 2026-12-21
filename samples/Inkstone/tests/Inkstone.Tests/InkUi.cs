using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Xunit;

namespace Inkstone.Tests;

/// <summary>
/// The windows of this application in a test, its editor and what a text block says. Finding a control, clicking it,
/// typing into it, waiting for it: <c>TestUi</c>, shared with the tests of every Arazor application (Arazor.Testing).
/// </summary>
internal static class InkUi
{
    public static (Window Window, MainView View) OpenApp()
    {
        var window = new MainWindow();
        window.Show();
        TestUi.Settle(window);
        return (window, Assert.IsType<MainView>(window.Content));
    }

    public static (Window Window, MainView View) OpenEmptyApp()
    {
        TestData.ClearFile();
        return OpenApp();
    }

    public static (Window Window, MainView View) OpenFileApp(string path)
    {
        TestData.SetFile(path);
        var result = OpenApp();
        TestData.ClearFile();
        TestUi.WaitUntil(result.Window, () => result.View.HasLoadedFileForTests);
        return result;
    }

    public static TextBox Editor(Visual window)
        => TestUi.Find<TextBox>(window, box => box.Classes.Contains("editor"));

    /// <summary>What a text block with inlines says, as one string: a line break is a newline.</summary>
    public static string PlainText(TextBlock block)
    {
        var text = new StringBuilder();
        AppendInlines(block.Inlines, text);
        return text.ToString();
    }

    private static void AppendInlines(InlineCollection? inlines, StringBuilder text)
    {
        if (inlines == null) return;
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case Run run:
                    text.Append(run.Text);
                    break;
                case Span span:
                    AppendInlines(span.Inlines, text);
                    break;
                case LineBreak:
                    text.Append('\n');
                    break;
            }
        }
    }
}
