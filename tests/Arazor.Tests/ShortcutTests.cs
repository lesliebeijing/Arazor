using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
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

    [AvaloniaFact]
    public void A_method_may_carry_the_key_of_each_platform()
    {
        var saved = new Saved();
        var window = Show(saved);

        Press(window, PhysicalKey.C, RawInputModifiers.Control);
        Press(window, PhysicalKey.C, RawInputModifiers.Meta);
        Assert.Equal(2, saved.Copies);

        Press(window, PhysicalKey.Z, RawInputModifiers.Control);
        Press(window, PhysicalKey.Z, RawInputModifiers.Meta);
        Assert.Equal(2, saved.Undos);
    }

    /// <summary>
    /// With the focus in a text box, a key it edits its text with is its own: undo and copy here, as the platform binds
    /// them (Cmd on macOS, Ctrl elsewhere). The key is not taken, so the text box still gets it. Any other key runs.
    /// </summary>
    [AvaloniaFact]
    public void The_keys_a_text_box_edits_its_text_with_are_left_to_the_text_box()
    {
        var saved = new Saved();
        var window = Show(saved);
        Find<TextBox>(saved).Focus();
        // Asked after the shortcuts were, so it sees the key as they left it (a key already taken is still told of).
        bool? taken = null;
        window.AddHandler(InputElement.KeyDownEvent, (_, e) => taken = e.Handled, RoutingStrategies.Bubble, handledEventsToo: true);

        // What the platform binds (Cmd on macOS, Ctrl elsewhere); where it names nothing, no key is the text box's.
        var hotkeys = Application.Current?.PlatformSettings?.HotkeyConfiguration;
        bool Binds(List<KeyGesture>? keys, Key key, KeyModifiers modifiers)
            => keys?.Any(gesture => gesture.Key == key && gesture.KeyModifiers == modifiers) == true;

        Press(window, PhysicalKey.S, RawInputModifiers.Control);
        Assert.Equal(1, saved.Saves); // not a key the text box does anything with
        Assert.True(taken);            // so the shortcut took it

        // The platform's copy key (Ctrl here, Cmd on macOS) is the text box's: the shortcut does not run. Whether the
        // text box then marks the key its own is its business, so it is the counter that says the shortcut did not.
        var boundCopy = (Binds(hotkeys?.Copy, Key.C, KeyModifiers.Control) ? 0 : 1) + (Binds(hotkeys?.Copy, Key.C, KeyModifiers.Meta) ? 0 : 1);
        Press(window, PhysicalKey.C, RawInputModifiers.Control);
        Assert.Equal(Binds(hotkeys?.Copy, Key.C, KeyModifiers.Control) ? 0 : 1, saved.Copies);
        Press(window, PhysicalKey.C, RawInputModifiers.Meta);
        Assert.Equal(boundCopy, saved.Copies);

        var boundUndo = (Binds(hotkeys?.Undo, Key.Z, KeyModifiers.Control) ? 0 : 1) + (Binds(hotkeys?.Undo, Key.Z, KeyModifiers.Meta) ? 0 : 1);
        Press(window, PhysicalKey.Z, RawInputModifiers.Control);
        Press(window, PhysicalKey.Z, RawInputModifiers.Meta);
        Assert.Equal(boundUndo, saved.Undos);

        // On a control that is not for typing, every key is the shortcut's.
        Find<Button>(saved, button => button.Name == "Other").Focus();
        Press(window, PhysicalKey.C, RawInputModifiers.Control);
        Assert.Equal(boundCopy + 1, saved.Copies);
    }
}
