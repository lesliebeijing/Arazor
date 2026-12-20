using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Arazor.Runtime;
using Arazor.Tests.Fixtures.Stores;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// A store — a <c>.arazor</c> with a <c>@code</c> block and no markup (<c>Fixtures/Stores/CounterStore.arazor</c>) —
/// has state, computed values and effects, and no view. Its effects run where its state is written, before the write
/// returns: a test makes one with no window. A view that reads a store is tracked by the view's own scope, and follows
/// it on the UI thread.
/// </summary>
public sealed class StoreTests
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

    private static string Count(CounterView view) => Find<TextBlock>(view, text => text.Name == "Count").Text!;

    private static Window Show(Control content)
    {
        var window = new Window { Width = 300, Height = 300, Content = content };
        window.Show();
        Settle(window);
        return window;
    }

    private static void Settle(Window window) => AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);

    private static void RunQueued(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        Settle(window);
    }

    private static void Click(Window window, Control control)
    {
        Settle(window);
        var center = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window);
        Assert.True(center.HasValue, "the control must be laid out and visible before it can be clicked");
        window.MouseDown(center.Value, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(center.Value, MouseButton.Left, RawInputModifiers.None);
        RunQueued(window);
    }

    // --- with no window at all ---

    [Fact]
    public void A_store_runs_its_effects_where_it_is_written_before_the_write_returns()
    {
        var store = new CounterStore();

        Assert.Equal(1, store.Runs); // the first run is when the store is made
        Assert.Equal(0, store.Seen);

        store.Add();
        store.Add(4);

        Assert.Equal(5, store.Count);
        Assert.Equal(3, store.Runs); // once per write, and each before its write returned
        Assert.Equal(5, store.Seen);
        Assert.Equal(10, store.Doubled);
    }

    [Fact]
    public void The_effects_of_a_store_run_on_the_thread_that_writes()
    {
        var store = new CounterStore();
        var here = Environment.CurrentManagedThreadId;
        Assert.Equal(here, store.Thread);

        var worker = 0;
        using var written = new ManualResetEventSlim();
        Task.Run(() =>
        {
            worker = Environment.CurrentManagedThreadId;
            store.Add();
            written.Set();
        }, TestContext.Current.CancellationToken);
        Assert.True(written.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken), "the other thread never wrote");

        Assert.NotEqual(here, worker);
        Assert.Equal(worker, store.Thread);
    }

    [Fact]
    public void A_store_stops_observing_once_it_is_disposed_of_and_disposing_twice_is_nothing()
    {
        var store = new CounterStore();
        store.Dispose();

        Assert.True(store.Disposed);
        Assert.True(store.Scope.IsDisposed);
        Assert.True(store.Scope.CancellationToken.IsCancellationRequested);

        var runs = store.Runs;
        store.Add();
        store.Dispose();
        Assert.Equal(1, store.Count); // the state still works: it is the effects that are gone
        Assert.Equal(runs, store.Runs);
    }

    [Fact]
    public void A_store_written_by_hand_in_C_sharp_starts_its_effects_the_same_way()
    {
        var store = new HandStore();
        Assert.Equal(1, store.Runs);

        store.Count.Value = 2;
        Assert.Equal(2, store.Runs);

        store.Dispose();
        Assert.True(store.Disposed);
        store.Count.Value = 3;
        Assert.Equal(2, store.Runs);
    }

    [Fact]
    public void OnInit_runs_before_the_effects_start()
    {
        var store = new PreparedStore();
        Assert.Equal("ready", store.FirstSeen);
    }

    private sealed class HandStore : ArazorStore
    {
        public readonly Signal<int> Count = new(0);
        public int Runs;
        public bool Disposed;

        protected override void __effects() => Scope.Effect(() =>
        {
            Runs++;
            _ = Count.Value;
        });

        protected override void OnDispose() => Disposed = true;
    }

    private sealed class PreparedStore : ArazorStore
    {
        public readonly Signal<string> Name = new("");
        public string? FirstSeen;

        protected override void OnInit() => Name.Value = "ready";

        protected override void __effects() => Scope.Effect(() => FirstSeen = Name.Value);
    }

    // --- with a view ---

    [AvaloniaFact]
    public void A_view_follows_a_store_that_is_written_from_another_thread_on_the_UI_thread()
    {
        var store = new CounterStore();
        var view = new CounterView { Counter = store };
        var window = Show(view);
        Assert.Equal("0", Count(view));

        var written = false;
        Task.Run(() =>
        {
            store.Add(7);
            Volatile.Write(ref written, true);
        }, TestContext.Current.CancellationToken);
        WaitFor(window, () => Volatile.Read(ref written));

        Assert.Equal("7", Count(view));
        Assert.Equal("14", Find<TextBlock>(view, text => text.Name == "Doubled").Text);
    }

    /// <summary>
    /// Runs what the dispatcher has queued until the condition holds, then once more: a wait that keeps the UI thread
    /// free for what the other thread has posted to it.
    /// </summary>
    private static void WaitFor(Window window, Func<bool> condition)
    {
        var until = DateTime.UtcNow.AddSeconds(10);
        while (!condition() && DateTime.UtcNow < until)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(1);
        }
        Assert.True(condition(), "the other thread never wrote");
        RunQueued(window);
    }

    [AvaloniaFact]
    public void Two_views_that_read_one_store_both_follow_it()
    {
        var store = new CounterStore();
        var first = new CounterView { Counter = store };
        var second = new CounterView { Counter = store };
        var panel = new StackPanel();
        panel.Children.Add(first);
        panel.Children.Add(second);
        var window = Show(panel);

        Click(window, Find<Button>(first, button => button.Name == "Add"));

        Assert.Equal("1", Count(first));
        Assert.Equal("1", Count(second));
        Assert.Equal(2, store.Doubled);
    }

    [AvaloniaFact]
    public void A_window_that_closes_lets_go_of_the_store_its_page_made()
    {
        var page = new OwnsCounter();
        var store = page.Counter;
        var window = Show(page);
        Assert.Equal("0", Count(Find<CounterView>(page)));

        // Closing takes nothing out of any tree, so this is the one way the page is let go of.
        window.Close();
        Assert.True(store.Disposed);

        var runs = store.Runs;
        store.Add();
        Assert.Equal(runs, store.Runs);
    }
}
