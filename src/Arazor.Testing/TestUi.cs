using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Arazor.Testing;

/// <summary>
/// Driving a window on the headless platform: finding the controls that are on it, clicking them, typing into them,
/// and waiting for the application. Every method that sends input runs what the dispatcher has queued first and after,
/// so that the test sees the interface as it is once the application has dealt with the input.
/// </summary>
public static class TestUi
{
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

    /// <summary>The first control of a type under a root, the first that a condition holds for where one is given.</summary>
    public static T Find<T>(Visual root, Func<T, bool>? predicate = null) where T : Control
        => Descendants(root).OfType<T>().First(control => predicate == null || predicate(control));

    /// <summary><see cref="Find{T}"/> where there may be none.</summary>
    public static T? Maybe<T>(Visual root, Func<T, bool>? predicate = null) where T : Control
        => Descendants(root).OfType<T>().FirstOrDefault(control => predicate == null || predicate(control));

    /// <summary>Every control of a type under a root, as they are drawn: the ones behind first.</summary>
    public static T[] FindAll<T>(Visual root) where T : Control
        => Descendants(root).OfType<T>().ToArray();

    /// <summary>The control that has a name (<c>Name="save"</c> in an .arazor file).</summary>
    public static T ByName<T>(Visual root, string name) where T : Control
        => Find<T>(root, control => control.Name == name);

    /// <summary>A control whose accessible name is <paramref name="name"/> (<c>AutomationProperties.Name="Save"</c>).</summary>
    public static T ByAccessibleName<T>(Visual root, string name) where T : Control
        => Find<T>(root, control => AutomationProperties.GetName(control) == name);

    /// <summary>Every control whose accessible name is <paramref name="name"/>.</summary>
    public static T[] FindAllByAccessibleName<T>(Visual root, string name) where T : Control
        => FindAll<T>(root).Where(control => AutomationProperties.GetName(control) == name).ToArray();

    /// <summary>The button whose content is this text (<c>Content="Save"</c>, <c>Content="+1"</c>).</summary>
    public static Button Button(Visual root, string label)
        => Find<Button>(root, button => button.Content is string text && text == label);

    /// <summary>The check box whose content is this text (<c>Content="Follow"</c>).</summary>
    public static CheckBox CheckBox(Visual root, string label)
        => Find<CheckBox>(root, checkBox => checkBox.Content is string text && text == label);

    /// <summary>The box of the dialog that lies over the window (<c>Dialog.Confirm</c>, <c>Dialog.Prompt</c>…): the one on top when several do.</summary>
    public static Border DialogBox(Window window)
        => FindAll<Border>(window).Last(border => border.Classes.Contains("dialog-box"));

    /// <summary>Whether a dialog lies over the window.</summary>
    public static bool HasDialog(Window window)
        => FindAll<Border>(window).Any(border => border.Classes.Contains("dialog-box"));

    /// <summary>
    /// What the dialog says in one of its parts, named by its class: <c>dialog-title</c>, <c>dialog-message</c>,
    /// <c>dialog-label</c>, <c>dialog-error</c>.
    /// </summary>
    public static string? DialogText(Window window, string part)
        => FindAll<TextBlock>(DialogBox(window)).FirstOrDefault(text => text.Classes.Contains(part))?.Text;

    /// <summary>
    /// Runs what the dispatcher has queued, then a few render ticks, then what the queue got in between: the state of
    /// the interface after everything that was started has come back (a layout, an effect posted for later).
    /// </summary>
    public static void Settle(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>
    /// Pumps the dispatcher and the render timer until a condition holds, and settles; throws a
    /// <see cref="TimeoutException"/> when it does not hold within <paramref name="timeoutMs"/>.
    /// </summary>
    public static void WaitUntil(Window window, Func<bool> condition, int timeoutMs = 5000, int pollMs = 5)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (!condition())
        {
            if (Environment.TickCount64 > deadline)
                throw new TimeoutException($"Timed out after {timeoutMs} ms waiting for the application state.");
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
            Thread.Sleep(pollMs);
        }
        Settle(window);
    }

    /// <summary>Pumps the dispatcher and the render timer for a while, and settles: for what happens with time (an animation, a delay).</summary>
    public static void PumpFor(Window window, int milliseconds)
    {
        var deadline = Environment.TickCount64 + milliseconds;
        while (Environment.TickCount64 < deadline)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
            Thread.Sleep(5);
        }
        Settle(window);
    }

    /// <summary>The center of a control in the coordinates of the window, once it is laid out.</summary>
    public static Point Center(Window window, Control control)
    {
        Settle(window);
        var center = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window);
        if (center is not { } point)
            throw new InvalidOperationException($"A {control.GetType().Name} must be laid out and shown before it can be pointed at.");
        return point;
    }

    /// <summary>Presses and releases a mouse button on the center of a control.</summary>
    public static void Click(Window window, Control control, MouseButton button = MouseButton.Left)
    {
        var center = Center(window, control);
        window.MouseDown(center, button, RawInputModifiers.None);
        window.MouseUp(center, button, RawInputModifiers.None);
        Settle(window);
    }

    /// <summary>The right button on the center of a control: what opens its context menu.</summary>
    public static void RightClick(Window window, Control control) => Click(window, control, MouseButton.Right);

    /// <summary>Presses the left button at a point of the window, without releasing it: where a drag starts.</summary>
    public static void MouseDown(Window window, Point point)
    {
        window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
        Settle(window);
    }

    /// <summary>Moves the pointer to a point of the window with the left button held: what a drag is made of.</summary>
    public static void MouseMove(Window window, Point point)
    {
        window.MouseMove(point, RawInputModifiers.LeftMouseButton);
        Settle(window);
    }

    /// <summary>Releases the left button at a point of the window: where a drag ends.</summary>
    public static void MouseUp(Window window, Point point)
    {
        window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        Settle(window);
    }

    /// <summary>Presses and releases a key, with modifiers (<c>RawInputModifiers.Control</c>, <c>Shift</c>…), where the focus is.</summary>
    public static void Key(Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        window.KeyReleaseQwerty(key, modifiers);
        Settle(window);
    }

    /// <summary>Gives a text box the focus and types text into it as the keyboard would, character by character.</summary>
    public static void Type(Window window, TextBox box, string text)
    {
        box.Focus();
        window.KeyTextInput(text);
        Settle(window);
    }

    /// <summary>Sets the text of the text box that has a placeholder (<c>PlaceholderText="Search"</c>).</summary>
    public static void SetText(Visual root, string placeholder, string text)
    {
        var box = Find<TextBox>(root, textBox => textBox.PlaceholderText == placeholder);
        box.Text = text;
        if (root is Window window) Settle(window);
    }
}
