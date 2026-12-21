using Avalonia.Controls;
using Avalonia.VisualTree;
using Xunit;

namespace SnippetVault.Tests;

/// <summary>
/// The windows of this application in a test, and its snippets: making one, finding its row. Finding a control,
/// clicking it, typing into it, waiting for it: <c>TestUi</c>, shared with the tests of every Arazor application
/// (Arazor.Testing).
/// </summary>
internal static class VaultUi
{
    public static (Window Window, MainView View) OpenFreshApp()
    {
        TestData.UseFreshFile();
        var window = new MainWindow();
        window.Show();
        TestUi.Settle(window);
        return (window, Assert.IsType<MainView>(window.Content));
    }

    /// <summary>Makes a snippet the way the user does: the new button, the four boxes, the save button.</summary>
    public static void CreateSnippet(Window window, string title, string language, string tags, string content)
    {
        TestUi.Click(window, TestUi.Button(window, "+ 新建"));
        TestUi.SetText(window, "给片段起个名字", title);
        TestUi.SetText(window, "例如 C#、JavaScript、SQL", language);
        TestUi.SetText(window, "用逗号分隔，例如 C#、异步", tags);
        TestUi.SetText(window, "在这里写代码片段...", content);
        TestUi.Click(window, TestUi.Button(window, "保存"));
    }

    /// <summary>A row of the list, by the title of the snippet in it. Only the rows in view have a control.</summary>
    public static Border SnippetRow(Control root, string title)
        => TestUi.Find<Border>(root, border => border.Classes.Contains("snippet")
            && TestUi.Descendants(border).OfType<TextBlock>().Any(text => text.Text == title));
}
