using Avalonia;
using Avalonia.Controls;
using Xunit;

namespace LogLens.Tests;

/// <summary>
/// The windows of this application in a test, its tabs and its search box. Finding a control, clicking it, typing
/// into it, waiting for it: <c>TestUi</c>, shared with the tests of every Arazor application (Arazor.Testing).
/// </summary>
internal static class LensUi
{
    public static (Window Window, MainView View) OpenFreshApp()
    {
        TestData.UseFreshSettings();
        return OpenApp();
    }

    public static (Window Window, MainView View) OpenApp()
    {
        var window = new MainWindow();
        window.Show();
        TestUi.Settle(window);
        return (window, Assert.IsType<MainView>(window.Content));
    }

    public static Button Tab(Visual root, string title)
        => TestUi.Find<Button>(root, button => button.Classes.Contains("log-tab-title")
            && button.Content is string text && text == title);

    /// <summary>The × of a tab, which closes it.</summary>
    public static Button TabClose(Visual root, string title)
    {
        var titleButton = Tab(root, title);
        var tabBorder = TestUi.Find<Border>(root, border =>
            border.Classes.Contains("log-tab") && TestUi.Descendants(border).Contains(titleButton));
        return TestUi.Find<Button>(tabBorder, button => button.Content is string text && text == "×");
    }

    public static string SearchText(Window window)
        => TestUi.Find<TextBox>(window, textBox => textBox.PlaceholderText == "搜索当前标签…").Text ?? "";

    /// <summary>Opens a file the way the user does: the button, the path in the dialog, and the wait for the tail.</summary>
    public static void OpenFile(Window window, MainView view, string path, int pollMs = 5, int timeoutMs = 5000)
    {
        TestUi.Click(window, TestUi.Button(window, "打开文件"));
        TestUi.SetText(window, "例如：/var/log/app.log", path);
        TestUi.Click(window, TestUi.Button(TestUi.DialogBox(window), "打开"));
        TestUi.WaitUntil(window, () => view.IsLoadCompleteForTests, timeoutMs, pollMs);
    }
}
