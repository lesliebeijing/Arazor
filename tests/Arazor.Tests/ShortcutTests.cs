using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Arazor.Tests.Fixtures.Context;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// <c>[Shortcut]</c>: what runs when a key is pressed in the window the component is shown in (<c>Fixtures/Context/Saved.arazor</c>).
/// The events are the platform's key events, raised on the window; which control has the focus decides whose they are.
/// </summary>
public sealed class ShortcutTests
{
    private static IEnumerable<ILogical> Descendants(ILogical root)
    {
        foreach (var child in root.LogicalChildren)
        {
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    private static T Find<T>(Control root, Func<T, bool>? predicate = null) where T : Control
        => Descendants(root).OfType<T>().First(control => predicate == null || predicate(control));

    private static Window Show(Control content)
    {
        var window = new Window { Width = 300, Height = 300, Content = content };
        window.Show();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
        return window;
    }

    private static void Press(Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        window.KeyReleaseQwerty(key, modifiers);
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
    }

    [AvaloniaFact]
    public void A_shortcut_runs_when_its_key_is_pressed_in_the_window()
    {
        var saved = new Saved();
        var window = Show(saved);

        Press(window, PhysicalKey.S, RawInputModifiers.Control);
        Assert.Equal(1, saved.Saves);

        // One whose method awaits; the gesture written another way.
        Press(window, PhysicalKey.K, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.Equal(11, saved.Saves);

        // A key with no modifier is what the user may be typing while the focus is in a text box …
        Find<TextBox>(saved).Focus();
        Press(window, PhysicalKey.F7);
        Assert.Equal(11, saved.Saves);

        // … and a shortcut when the focus is on a control that is not for typing.
        Find<Button>(saved, button => button.Name == "Other").Focus();
        Press(window, PhysicalKey.F7);
        Assert.Equal(111, saved.Saves);
    }

    [AvaloniaFact]
    public void Of_two_that_ask_for_the_same_keys_the_one_the_focus_lies_in_runs()
    {
        var outer = new OuterSaved();
        var window = Show(outer);
        var inner = outer.Inner!;

        // The focus on no control: the nearest one is asked first, and it takes the key.
        Press(window, PhysicalKey.S, RawInputModifiers.Control);
        Assert.Equal(1, inner.Hits);
        Assert.Equal(0, outer.Hits);

        Find<TextBox>(outer, box => box.Name == "OuterBox").Focus();
        Press(window, PhysicalKey.S, RawInputModifiers.Control);
        Assert.Equal(1, inner.Hits);
        Assert.Equal(1, outer.Hits);

        Find<TextBox>(inner).Focus();
        Press(window, PhysicalKey.S, RawInputModifiers.Control);
        Assert.Equal(2, inner.Hits);
        Assert.Equal(1, outer.Hits);
    }

    [AvaloniaFact]
    public void A_shortcut_is_asked_of_a_component_only_while_it_is_shown()
    {
        var saved = new Saved();
        var panel = new Panel();
        panel.Children.Add(saved);
        var window = Show(panel);

        Press(window, PhysicalKey.S, RawInputModifiers.Control);
        Assert.Equal(1, saved.Saves);

        panel.Children.Remove(saved);
        Dispatcher.UIThread.RunJobs();
        Press(window, PhysicalKey.S, RawInputModifiers.Control);
        Assert.Equal(1, saved.Saves);
    }
}
