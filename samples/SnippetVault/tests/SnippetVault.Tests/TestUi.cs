using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Avalonia.Threading;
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

    /// <summary>
    /// What is under a root as it is drawn. A dialog lies over the window in its adorner layer: it is in the visual
    /// tree and not in the logical one, so this is the tree to look in.
    /// </summary>
    public static IEnumerable<Visual> Descendants(Visual root)
    {
        foreach (var child in root.GetVisualChildren())
        {
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    public static T Find<T>(Visual root, Func<T, bool>? predicate = null) where T : Control
        => Descendants(root).OfType<T>().First(control => predicate == null || predicate(control));

    public static T[] FindAll<T>(Visual root) where T : Control
        => Descendants(root).OfType<T>().ToArray();

    /// <summary>The box of the dialog that lies over the window: the one on top when several do.</summary>
    public static Border DialogBox(Window window)
        => FindAll<Border>(window).Last(border => border.Classes.Contains("dialog-box"));

    public static bool HasDialog(Window window)
        => FindAll<Border>(window).Any(border => border.Classes.Contains("dialog-box"));

    /// <summary>What the dialog says in one of its parts, named by its class: "dialog-title", "dialog-message", "dialog-label", "dialog-error".</summary>
    public static string? DialogText(Window window, string part)
        => FindAll<TextBlock>(DialogBox(window)).FirstOrDefault(text => text.Classes.Contains(part))?.Text;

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

    /// <summary>A row of the list, by the title of the snippet in it. Only the rows in view have a control.</summary>
    public static Border SnippetRow(Control root, string title)
        => Find<Border>(root, border => border.Classes.Contains("snippet")
            && Descendants(border).OfType<TextBlock>().Any(text => text.Text == title));
}
