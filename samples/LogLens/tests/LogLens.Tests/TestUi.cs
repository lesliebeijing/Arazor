using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using LogLens.Components;
using Xunit;

namespace LogLens.Tests;

internal static class TestUi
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
        Settle(window);
        return (window, Assert.IsType<MainView>(window.Content));
    }

    public static IEnumerable<ILogical> Descendants(ILogical root)
    {
        foreach (var child in root.LogicalChildren)
        {
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    public static T Find<T>(Control root, Func<T, bool>? predicate = null) where T : Control
        => Descendants(root).OfType<T>().First(control => predicate == null || predicate(control));

    public static T[] FindAll<T>(Control root) where T : Control
        => Descendants(root).OfType<T>().ToArray();

    public static void Settle(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
        Dispatcher.UIThread.RunJobs();
    }

    public static void WaitUntil(Window window, Func<bool> condition, int timeoutMs = 5000, int pollMs = 5)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (!condition())
        {
            if (Environment.TickCount64 > deadline)
                throw new Xunit.Sdk.XunitException("Timed out waiting for the application state.");
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(pollMs);
        }
        Settle(window);
    }

    public static void PumpFor(Window window, int milliseconds)
    {
        var deadline = Environment.TickCount64 + milliseconds;
        while (Environment.TickCount64 < deadline)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }
        Settle(window);
    }

    public static void Click(Window window, Control control)
    {
        Settle(window);
        var center = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window);
        Assert.True(center.HasValue, "Control must be laid out before it can be clicked.");
        window.MouseDown(center.Value, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(center.Value, MouseButton.Left, RawInputModifiers.None);
        Settle(window);
    }

    public static Button Button(Control root, string label)
        => Find<Button>(root, button => button.Content is string text && text == label);

    public static CheckBox CheckBox(Control root, string label)
        => Find<CheckBox>(root, checkBox => checkBox.Content is string text && text == label);

    public static Button Tab(Control root, string title)
        => Find<Button>(root, button => button.Classes.Contains("log-tab-title")
            && button.Content is string text && text == title);

    public static Button TabClose(Control root, string title)
    {
        var titleButton = Tab(root, title);
        var tabBorder = Find<Border>(root, border =>
            border.Classes.Contains("log-tab") && Descendants(border).Contains(titleButton));
        return Find<Button>(tabBorder, button => button.Content is string text && text == "×");
    }

    public static string SearchText(Window window)
        => Find<TextBox>(window, textBox => textBox.PlaceholderText == "搜索当前标签…").Text ?? "";

    public static void SetText(Window window, string placeholder, string text)
    {
        var box = Find<TextBox>(window, textBox => textBox.PlaceholderText == placeholder);
        box.Text = text;
        Settle(window);
    }

    public static void Key(Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        window.KeyReleaseQwerty(key, modifiers);
        Settle(window);
    }

    public static void OpenFile(Window window, MainView view, string path, int pollMs = 5, int timeoutMs = 5000)
    {
        Click(window, Button(window, "打开文件"));
        var prompt = Find<TextPromptDialog>(window);
        SetText(window, "例如：/var/log/app.log", path);
        Click(window, Button(prompt, "打开"));
        WaitUntil(window, () => view.IsLoadCompleteForTests, timeoutMs, pollMs);
    }
}
