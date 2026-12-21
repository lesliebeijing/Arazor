using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Arazor.Controls;
using Arazor.Runtime;
using Arazor.Testing;
using Arazor.Tests.Fixtures;
using Arazor.Tests.Fixtures.Dialogs;
using Xunit;

namespace Arazor.Tests;

/// <summary>What the tests send to a component that follows it (<c>Fixtures/LeakyChild.arazor</c>).</summary>
internal static class Pulse
{
    public static readonly Signal<int> Value = new(0);
}

/// <summary>
/// What is let go of is gone: a component taken out of its tree, and a dialog of the application's once it closed, are
/// collected — nothing keeps them — and nothing reaches them any more.
/// </summary>
public sealed class LeakTests
{
    [AvaloniaFact]
    public void A_component_taken_out_of_the_tree_is_collected_and_nothing_reaches_it()
    {
        Pulse.Value.Value = 0;
        LeakyChild.Pulses = 0;
        var child = ShownThenTakenOut();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(child.IsAlive, "a component taken out by @if is still alive");

        var before = LeakyChild.Pulses;
        Pulse.Value.Value++;
        Assert.Equal(before, LeakyChild.Pulses);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference ShownThenTakenOut()
    {
        var page = new Leaky();
        var window = new Window { Width = 200, Height = 200, Content = page };
        window.Show();
        TestUi.Settle(window);
        var child = TestUi.Find<LeakyChild>(page);
        var before = LeakyChild.Pulses;
        Pulse.Value.Value++;
        Assert.Equal(before + 1, LeakyChild.Pulses); // it followed while it was in
        TestUi.Click(window, TestUi.ByName<Button>(page, "hide"));
        TestUi.Settle(window);
        Assert.Empty(TestUi.FindAll<LeakyChild>(page));
        window.Close();
        return new WeakReference(child);
    }

    [AvaloniaFact]
    public async Task A_dialog_of_the_application_is_collected_once_it_closed()
    {
        var held = AskedThenAnswered();
        var prompt = held.Reference;
        // A press starts a timer of the editor's (the one that tells a tap from a hold), which holds what was pressed
        // until it runs: half a second of the clock, and the dispatcher to run it.
        await Task.Delay(700, TestContext.Current.CancellationToken);
        TestUi.Settle(held.Window);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(prompt.IsAlive, "a dialog component that closed is still alive");
    }

    /// <summary>The window is returned too: it is the editor's for as long as the process runs, and the dispatcher is pumped on it.</summary>
    private sealed class Held(WeakReference prompt, Window window)
    {
        public WeakReference Reference = prompt;
        public Window Window = window;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Held AskedThenAnswered()
    {
        var ask = new Button { Content = "ask", HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top };
        var window = new Window { Width = 300, Height = 200, Content = ask };
        window.Show();
        TestUi.Settle(window);
        var prompt = new NamePrompt();
        var session = Dialog.Show(ask, prompt);
        TestUi.Settle(window);
        TestUi.Click(window, TestUi.ByName<Button>(prompt, "Never"));
        TestUi.Settle(window);
        Assert.False(session.IsOpen);
        return new Held(new WeakReference(prompt), window);
    }
}
