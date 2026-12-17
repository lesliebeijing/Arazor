using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Xunit;

namespace Inkstone.Tests;

internal static class TestUi
{
    public static (Window Window, MainView View) OpenApp()
    {
        var window = new MainWindow();
        window.Show();
        Settle(window);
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
        WaitUntil(result.Window, () => result.View.HasLoadedFileForTests);
        return result;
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

    public static TextBox Editor(Window window)
        => Find<TextBox>(window, box => box.Classes.Contains("editor"));

    public static string PlainText(TextBlock block)
    {
        var text = new System.Text.StringBuilder();
        AppendInlines(block.Inlines, text);
        return text.ToString();
    }

    private static void AppendInlines(InlineCollection? inlines, System.Text.StringBuilder text)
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

    public static void Key(Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        window.KeyReleaseQwerty(key, modifiers);
        Settle(window);
    }
}
