using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Avalonia.Threading;
using FlowDeck.Services;
using Xunit;

namespace FlowDeck.Tests;

internal static class TestUi
{
    public static (Window Window, MainView View) OpenFreshApp()
    {
        TestData.UseFreshFile();
        return OpenApp();
    }

    public static (Window Window, MainView View) OpenApp()
    {
        var window = new MainWindow();
        window.Show();
        Settle(window);
        var view = Assert.IsType<MainView>(window.Content);
        WaitUntil(window, () => !view.IsLoadingForTests);
        Settle(window);
        return (window, view);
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

    public static void WaitUntil(Window window, Func<bool> condition, int timeoutMs = 5000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (!condition())
        {
            if (Environment.TickCount64 > deadline)
                throw new Xunit.Sdk.XunitException("Timed out waiting for the application state.");
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }
    }

    public static void WaitForSaved(Window window, MainView view)
        => WaitUntil(window, () => !view.HasPendingSaveForTests);

    public static void Click(Window window, Control control)
    {
        Settle(window);
        var center = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window);
        Assert.True(center.HasValue, "Control must be laid out before it can be clicked.");
        window.MouseDown(center.Value, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(center.Value, MouseButton.Left, RawInputModifiers.None);
        Settle(window);
    }

    public static Point Center(Window window, Control control)
    {
        Settle(window);
        var center = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window);
        Assert.True(center.HasValue, "Control must be laid out before it can be pointed at.");
        return center!.Value;
    }

    public static void PointerDown(Window window, Point point)
    {
        window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
        Settle(window);
    }

    public static void PointerMove(Window window, Point point)
    {
        window.MouseMove(point, RawInputModifiers.LeftMouseButton);
        Settle(window);
    }

    public static void PointerUp(Window window, Point point)
    {
        window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        Settle(window);
    }

    public static void DragCardTo(Window window, Control card, Point target)
    {
        var start = Center(window, card);
        PointerDown(window, start);
        PointerMove(window, new Point((start.X + target.X) / 2, (start.Y + target.Y) / 2));
        PointerMove(window, target);
        PointerUp(window, target);
    }

    public static Button Button(Control root, string label)
        => Find<Button>(root, button => button.Content is string text && text == label);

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

    public static Border Card(Control root, string title)
        => Find<Border>(root, border => border.Classes.Contains("card")
            && Descendants(border).OfType<TextBlock>().Any(text => text.Text == title));

    public static Border Column(Control root, string title)
        => Find<Border>(root, border => border.Classes.Contains("board-column")
            && Descendants(border).OfType<TextBlock>().Any(text => text.Text == title));

    public static Button BoardTab(Control root, string title)
        => Find<Button>(root, button => button.Classes.Contains("board-tab")
            && button.Content is string text && text == title);
}
