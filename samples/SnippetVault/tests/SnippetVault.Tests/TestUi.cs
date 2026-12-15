using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using SnippetVault.Components;
using Xunit;

namespace SnippetVault.Tests;

internal static class TestUi
{
    public static (Window Window, MainView View) OpenFreshApp()
    {
        TestData.UseFreshFile();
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

    public static void Click(Window window, Control control)
    {
        Settle(window);
        var center = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window);
        Assert.True(center.HasValue, "Control must be laid out before it can be clicked.");
        window.MouseDown(center.Value, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(center.Value, MouseButton.Left, RawInputModifiers.None);
        Settle(window);
    }

    public static void Key(Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        window.KeyReleaseQwerty(key, modifiers);
        Settle(window);
    }

    public static Button Button(Control root, string label)
        => Find<Button>(root, button => button.Content is string text && text == label);

    public static void SetText(Window window, string placeholder, string text)
    {
        var box = Find<TextBox>(window, textBox => textBox.PlaceholderText == placeholder);
        box.Text = text;
        Settle(window);
    }

    public static void CreateSnippet(Window window, string title, string language, string tags, string content)
    {
        Click(window, Button(window, "+ 新建"));
        SetText(window, "给片段起个名字", title);
        SetText(window, "例如 C#、JavaScript、SQL", language);
        SetText(window, "用逗号分隔，例如 C#、异步", tags);
        SetText(window, "在这里写代码片段...", content);
        Click(window, Button(window, "保存"));
    }

    public static Button SnippetButton(Control root, string title)
        => Find<Button>(root, button => button.Classes.Contains("snippet")
            && Descendants(button).OfType<TextBlock>().Any(text => text.Text == title));

    public static ConfirmDialog Dialog(Window window) => Find<ConfirmDialog>(window);
}
