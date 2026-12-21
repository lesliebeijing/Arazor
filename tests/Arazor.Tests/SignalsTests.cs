using System;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Arazor.Runtime;
using Xunit;

namespace Arazor.Tests;

/// <summary>The reactive core on its own: push-pull signals, glitch-free scheduling, disposal.</summary>
public sealed class SignalsTests
{
    private sealed class Item : ReactiveObject
    {
        private int _score;

        public int Score
        {
            get => _score;
            set => Set(ref _score, value);
        }
    }

    /// <summary>Raises for every assignment, equal value or not: not every implementation of the interface checks.</summary>
    private sealed class Loud : INotifyPropertyChanged
    {
        private int _score;

        public event PropertyChangedEventHandler? PropertyChanged;

        public int Score
        {
            get => _score;
            set
            {
                _score = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Score)));
            }
        }
    }

    private sealed class Order : ReactiveObject
    {
        private Item _buyer = new();

        public Item Buyer { get => _buyer; set => Set(ref _buyer, value); }
    }

    /// <summary>
    /// A dispatcher a test is the thread of. What is posted to it is kept until the test runs it, on a thread it
    /// then says is its own: the core only asks a dispatcher, and needs no UI framework to.
    /// </summary>
    private sealed class ManualDispatcher : IReactiveDispatcher
    {
        private readonly Queue<Action> _posted = new();

        /// <summary>The thread it says it is (0: none, so nothing is its thread).</summary>
        public int Thread { get; set; }

        /// <summary>How many times it was asked to run what was posted to it.</summary>
        public int Asks { get; private set; }

        public bool CheckAccess() => Thread != 0 && Environment.CurrentManagedThreadId == Thread;

        public void Post(Action action)
        {
            Asks++;
            _posted.Enqueue(action);
        }

        /// <summary>Runs what was posted, as the dispatcher's thread.</summary>
        public void RunPosted()
        {
            Thread = Environment.CurrentManagedThreadId;
            while (_posted.TryDequeue(out var action)) action();
            Thread = 0;
        }
    }

    [Fact]
    public void Effect_reruns_only_when_a_dependency_really_changed()
    {
        var a = new Signal<int>(1);
        var b = new Signal<int>(10);
        var runs = 0;
        var last = 0;
        var effect = Effect.Create(() => { runs++; last = a.Value + b.Value; });

        Assert.Equal((1, 11), (runs, last));
        a.Set(1); // equal values are not changes
        Assert.Equal(1, runs);
        a.Set(2);
        Assert.Equal((2, 12), (runs, last));
        b.Set(20);
        Assert.Equal((3, 22), (runs, last));

        effect.Dispose();
        a.Set(3);
        Assert.Equal(3, runs); // a disposed effect never runs again
    }

    [Fact]
    public void Computed_is_lazy_cached_and_invalidated_transitively()
    {
        var source = new Signal<int>(1);
        var evaluations = 0;
        var doubled = new Computed<int>(() => { evaluations++; return source.Value * 2; });
        var quadrupled = new Computed<int>(() => doubled.Value * 2);

        Assert.Equal(0, evaluations); // nothing is computed before it is read
        Assert.Equal(4, quadrupled.Peek());
        Assert.Equal(1, evaluations);
        Assert.Equal(4, quadrupled.Peek());
        Assert.Equal(1, evaluations); // cached

        source.Value = 3;
        Assert.Equal(1, evaluations); // invalidation is lazy too
        Assert.Equal(12, quadrupled.Value);
        Assert.Equal(2, evaluations);
    }

    [Fact]
    public void Diamond_dependencies_never_publish_glitches()
    {
        var source = new Signal<int>(1);
        var twice = new Computed<int>(() => source.Value * 2);
        var thrice = new Computed<int>(() => source.Value * 3);
        var runs = 0;
        var consistent = true;

        using var scope = new ReactiveScope();
        scope.Effect(() =>
        {
            runs++;
            if (twice.Value + thrice.Value != source.Value * 5) consistent = false;
        });

        for (var i = 2; i < 50; i++) source.Value = i;

        Assert.Equal(49, runs);
        Assert.True(consistent);
    }

    [Fact]
    public void Batch_runs_effects_once_after_all_changes()
    {
        var width = new Signal<int>(3);
        var height = new Signal<int>(4);
        (int Runs, int Area) observed = (0, 0);

        using var scope = new ReactiveScope();
        scope.Effect(() => observed = (observed.Runs + 1, width.Value * height.Value));
        Assert.Equal((1, 12), observed);

        Rx.Batch(() => { width.Value = 10; height.Value = 20; });
        Assert.Equal((2, 200), observed);

        Rx.Batch(() =>
        {
            width.Value = 1;
            Rx.Batch(() => height.Value = 1); // nested batches still flush once
        });
        Assert.Equal((3, 1), observed);
    }

    [Fact]
    public async Task Another_threads_flush_does_not_run_what_a_batch_on_this_thread_has_queued_so_far()
    {
        // The queue is one for every thread. A flush on another thread used to take an effect this thread had queued
        // inside a batch half done, and run it with half of the batch's changes: the once-a-batch was not once, nor whole.
        var width = new Signal<int>(3);
        var height = new Signal<int>(4);
        var runs = 0;
        var area = 0;
        using var scope = new ReactiveScope();
        scope.Effect(() => { runs++; area = width.Value * height.Value; });
        var other = new Signal<int>(0);
        using var otherScope = new ReactiveScope();
        otherScope.Effect(() => _ = other.Value);

        var queued = new ManualResetEventSlim();
        var flushed = new ManualResetEventSlim();
        var flusher = Task.Run(() =>
        {
            queued.Wait(TestContext.Current.CancellationToken);
            Rx.Batch(() => other.Value++); // its flush runs what it may: its own effect, not the one half a batch away
            flushed.Set();
        }, TestContext.Current.CancellationToken);
        Rx.Batch(() =>
        {
            width.Value = 10;
            queued.Set();
            flushed.Wait(TestContext.Current.CancellationToken);
            Assert.Equal(1, runs); // not run yet, by anyone
            height.Value = 20;
        });
        await flusher;

        Assert.Equal((2, 200), (runs, area));
    }

    [Fact]
    public void Untracked_reads_do_not_create_dependencies()
    {
        var tracked = new Signal<int>(1);
        var untracked = new Signal<int>(1);
        var runs = 0;

        using var scope = new ReactiveScope();
        scope.Effect(() => { runs++; _ = tracked.Value; _ = Rx.Untracked(() => untracked.Value); });

        untracked.Value = 2;
        Assert.Equal(1, runs);
        tracked.Value = 2;
        Assert.Equal(2, runs);
    }

    [Fact]
    public void Disposing_a_scope_stops_its_effects_and_those_of_child_scopes()
    {
        var state = new Signal<int>(0);
        var runs = 0;

        var parent = new ReactiveScope();
        parent.CreateChild().Effect(() => { runs++; _ = state.Value; });
        state.Value = 1;
        Assert.Equal(2, runs);

        parent.Dispose();
        state.Value = 2;
        Assert.Equal(2, runs);
    }

    [Fact]
    public void Self_invalidating_effects_are_cut_off()
    {
        var state = new Signal<int>(0);
        using var scope = new ReactiveScope();

        Assert.Throws<InvalidOperationException>(() => scope.Effect(() => state.Value = state.Value + 1));
        // …and do not keep the (half-built) effect subscribed
        state.Value = 100;
        Assert.Equal(100, state.Peek());
    }

    [Fact]
    public async Task An_effect_queued_again_while_its_flush_is_still_going_is_left_to_that_flush()
    {
        // Between two runs of an effect that queues itself again it is in the queue and runs nowhere. Another
        // thread flushing then would take it over: what it has to say would be said there, and it would be
        // disposed here while it runs there.
        var state = new Signal<int>(0);
        var runs = 0;
        var ranOn = new List<int>();
        var again = false;
        var hold = false;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        using var scope = new ReactiveScope();
        // Reads, and queues itself again while told to, until it has run four times (the first was on making it).
        scope.Effect(() =>
        {
            _ = state.Value;
            runs++;
            if (!again) return;
            ranOn.Add(Environment.CurrentManagedThreadId);
            if (runs < 4) state.Value = runs + 1;
        });
        // Reads the same, and holds its thread in its run while told to: that thread's flush is still going then.
        scope.Effect(() =>
        {
            _ = state.Value;
            if (hold)
            {
                entered.TrySetResult();
                release.Wait();
            }
        });

        again = true;
        hold = true;
        var flushing = Task.Run(() => state.Value = 1, TestContext.Current.CancellationToken);
        // The first effect has run and queued itself again; the thread that ran it is in the second one.
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        // Another thread flushes now, as any write ends in. The effect is that other flush's, and is left to it.
        Rx.Batch(() => { });
        Assert.Equal(2, runs);

        hold = false;
        release.Set();
        await flushing;
        Assert.Equal(4, runs);
        // All of them on the thread whose flush took it.
        Assert.Equal(3, ranOn.Count);
        Assert.All(ranOn, thread => Assert.Equal(ranOn[0], thread));
    }

    [Fact]
    public void Computeds_owned_by_a_scope_stop_observing_shared_sources_when_it_is_disposed()
    {
        var shared = new Signal<int>(1); // e.g. a long-lived application-wide store
        var scope = new ReactiveScope();
        var derived = scope.Own(new Computed<int>(() => shared.Value * 10));

        Assert.Equal(10, derived.Value);
        Assert.Equal(1, shared.SubscriberCount); // observes while its owner is alive
        shared.Value = 2;
        Assert.Equal(20, derived.Value);

        scope.Dispose();
        Assert.Equal(0, shared.SubscriberCount); // released with its owner
        shared.Value = 3;
        Assert.Equal(30, derived.Value); // still answers correctly on demand
    }

    [Fact]
    public void Circular_derived_values_are_rejected()
    {
        Computed<int>? first = null;
        var second = new Computed<int>(() => first!.Value + 1);
        first = new Computed<int>(() => second.Value + 1);

        Assert.Throws<InvalidOperationException>(() => first.Value);
    }

    [Fact]
    public void ReactiveList_notifies_and_tracks_reads()
    {
        var list = new ReactiveList<int> { 1, 2, 3 };
        var changes = 0;
        list.CollectionChanged += (_, _) => changes++;

        var sum = new Computed<int>(() => list.Sum()); // enumerating registers a dependency
        Assert.Equal(6, sum.Peek());

        list.Add(4);
        Assert.Equal(10, sum.Peek());
        list[0] = 10;
        Assert.Equal(19, sum.Peek());
        list.RemoveAt(3);
        Assert.Equal(15, sum.Peek());
        var moved = false;
        list.CollectionChanged += (_, args) => moved |= args.Action == NotifyCollectionChangedAction.Move;
        list.Move(2, 0);
        Assert.Equal((3, 10, 2), (list[0], list[1], list[2]));
        Assert.True(moved);
        list.Clear();
        Assert.Equal(0, sum.Peek());

        Assert.Equal(5, changes);
        Assert.Equal(8, list.Version); // counted since construction: the 3 initial adds + 5 changes
    }

    [Fact]
    public void ReactiveList_reacts_to_item_property_changes_and_stops_observing_removed_items()
    {
        var list = new ReactiveList<Item> { new Item() };
        var total = new Computed<int>(() => list.Sum(item => item.Score));

        list[0].Score = 5;
        Assert.Equal(5, total.Peek());

        var removed = list[0];
        list.Clear();
        var version = list.Version;
        removed.Score = 9;
        Assert.Equal(version, list.Version);
    }

    [Fact]
    public void A_throwing_effect_neither_skips_nor_sticks_the_effects_after_it()
    {
        var source = new Signal<int>(0);
        var observed = -1;
        using var scope = new ReactiveScope();
        scope.Effect(() =>
        {
            _ = source.Value;
            if (source.Value == 1) throw new InvalidOperationException("the first effect failed");
        });
        scope.Effect(() => observed = source.Value);

        // The error is still reported, but it does not keep the effect queued behind it from running.
        Assert.Throws<InvalidOperationException>(() => source.Value = 1);
        Assert.Equal(1, observed);

        // Nor does it leave that effect stuck.
        source.Value = 2;
        Assert.Equal(2, observed);
    }

    [Fact]
    public async Task Effects_without_a_component_still_run_where_the_write_happens()
    {
        // A plain scope owns no controls, so nothing waits for a UI thread, which may not even exist:
        // the reactive core also runs in a plain console ("Arazor.Demo --check") and in these tests.
        var source = new Signal<int>(0);
        var observed = -1;
        var observedOn = -1;
        using var scope = new ReactiveScope();
        scope.Effect(() => (observed, observedOn) = (source.Value, Environment.CurrentManagedThreadId));

        await Task.Run(() =>
        {
            var writer = Environment.CurrentManagedThreadId;
            source.Value = 1;
            Assert.Equal((1, writer), (observed, observedOn)); // ran on the writing thread, before the write returned
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task An_effect_of_a_scope_bound_to_a_dispatcher_waits_for_its_thread()
    {
        // What a component relies on: its effects change its controls, so a write from another thread must not
        // run them there. The core knows the dispatcher only, which is why this needs no UI framework.
        var dispatcher = new ManualDispatcher();
        var source = new Signal<int>(0);
        var runs = 0;
        using var scope = new ReactiveScope();
        scope.BindTo(dispatcher);
        scope.Effect(() => { runs++; _ = source.Value; });
        Assert.Equal(1, runs); // made here, and its first run is here

        await Task.Run(() => source.Value = 1, TestContext.Current.CancellationToken);
        Assert.Equal(1, runs); // not on the thread that wrote
        Assert.Equal(1, dispatcher.Asks); // and the dispatcher was asked to run it

        await Task.Run(() => source.Value = 2, TestContext.Current.CancellationToken);
        Assert.Equal(1, dispatcher.Asks); // once, until it picks that up

        dispatcher.RunPosted();
        Assert.Equal(2, runs); // the effect ran once, for the last write

        await Task.Run(() => source.Value = 3, TestContext.Current.CancellationToken);
        Assert.Equal(2, runs);
        Assert.Equal(2, dispatcher.Asks); // asked again for what came after
        dispatcher.RunPosted();
        Assert.Equal(3, runs);
    }

    [Fact]
    public async Task A_child_scope_runs_its_effects_where_the_scope_above_is_bound_to()
    {
        var dispatcher = new ManualDispatcher();
        var source = new Signal<int>(0);
        var runs = 0;
        using var parent = new ReactiveScope();
        parent.BindTo(dispatcher);
        var child = parent.CreateChild();
        var grandchild = child.CreateChild();
        child.Effect(() => { runs++; _ = source.Value; });
        grandchild.Effect(() => { runs++; _ = source.Value; });

        await Task.Run(() => source.Value = 1, TestContext.Current.CancellationToken);
        Assert.Equal(2, runs); // each ran once, on making it: neither on the thread that wrote
        Assert.Equal(1, dispatcher.Asks); // and one ask covers both

        dispatcher.RunPosted();
        Assert.Equal(4, runs);
    }

    [Fact]
    public async Task Only_what_is_bound_to_a_dispatcher_waits_for_one()
    {
        // In one round, the effect of a plain scope runs where the write happens, while the one of a bound scope
        // waits for its thread.
        var dispatcher = new ManualDispatcher();
        var source = new Signal<int>(0);
        var plain = 0;
        var bound = 0;
        using var free = new ReactiveScope();
        free.Effect(() => { plain++; _ = source.Value; });
        using var tied = new ReactiveScope();
        tied.BindTo(dispatcher);
        tied.Effect(() => { bound++; _ = source.Value; });

        await Task.Run(() => source.Value = 1, TestContext.Current.CancellationToken);
        Assert.Equal((2, 1), (plain, bound));
        Assert.Equal(1, dispatcher.Asks);

        dispatcher.RunPosted();
        Assert.Equal((2, 2), (plain, bound));
    }

    [Fact]
    public void A_derived_value_follows_the_object_another_derived_value_hands_out()
    {
        // The shape of a bug an application ran into: the selected item is a derived value that stays the same object
        // while the selection does, so its being cached hid the item's own change from what was derived from it.
        var index = new Signal<int>(0);
        var list = new ReactiveList<Item> { new Item { Score = 2 }, new Item { Score = 5 } };
        var selected = new Computed<Item?>(() => list[index.Value]);
        const int Saved = 2;
        var dirty = new Computed<bool>(() => selected.Value?.Score != Saved);

        Assert.False(dirty.Peek());
        list[0].Score = 3;
        Assert.True(dirty.Peek()); // the same object as before: what changed is inside it

        index.Value = 1;
        Assert.True(dirty.Peek());
        list[1].Score = 2;
        Assert.False(dirty.Peek()); // it follows whichever object is handed out now
    }

    [Fact]
    public void An_effect_follows_the_object_a_state_holds_until_it_holds_another()
    {
        var item = new Signal<Item>(new Item { Score = 1 });
        var seen = 0;
        var runs = 0;
        using var scope = new ReactiveScope();
        scope.Effect(() => { runs++; seen = item.Value.Score; });

        Assert.Equal((1, 1), (seen, runs));
        item.Value.Score = 4; // the same object, changed inside
        Assert.Equal((4, 2), (seen, runs));
        item.Value = new Item { Score = 7 }; // another object
        Assert.Equal((7, 3), (seen, runs));
        item.Value.Score = 9;
        Assert.Equal((9, 4), (seen, runs));

        scope.Dispose();
        item.Value.Score = 10;
        Assert.Equal(4, runs); // nobody follows it any more
    }

    [Fact]
    public void A_derived_value_opens_the_object_another_one_holds()
    {
        // Following goes as far as the object a state or a derived value hands out. One reached through a property of
        // that is not handed out, until a derived value hands it out.
        var order = new Signal<Order>(new Order { Buyer = new Item { Score = 1 } });
        var buyer = new Computed<Item>(() => order.Value.Buyer);
        var (reached, reachedRuns) = (0, 0);
        var (opened, openedRuns) = (0, 0);
        using var scope = new ReactiveScope();
        scope.Effect(() => { reachedRuns++; reached = order.Value.Buyer.Score; });
        scope.Effect(() => { openedRuns++; opened = buyer.Value.Score; });

        order.Value.Buyer.Score = 2;
        Assert.Equal((1, 1), (reachedRuns, reached)); // reached through the order: the order did not report anything
        Assert.Equal((2, 2), (openedRuns, opened)); // handed out: followed

        order.Value.Buyer = new Item { Score = 5 }; // the order reports this one itself
        Assert.Equal((2, 5), (reachedRuns, reached));
        Assert.Equal((3, 5), (openedRuns, opened));
    }

    [Fact]
    public void An_object_is_followed_only_when_it_is_read_in_a_tracked_way()
    {
        var item = new Signal<Item>(new Item { Score = 1 });
        var runs = 0;
        using var scope = new ReactiveScope();
        scope.Effect(() => { runs++; _ = Rx.Untracked(() => item.Value.Score); });

        item.Value.Score = 2;
        Assert.Equal(1, runs); // read untracked: nothing was registered
    }

    [Fact]
    public void An_effect_is_not_made_to_run_again_by_a_change_it_made_while_it_ran()
    {
        // The object has no equality check to stop a round, as a signal has. What does: a change is a reason to run
        // for everybody but the one that made it.
        var loud = new Signal<Loud>(new Loud { Score = 1 });
        var runs = 0;
        using var scope = new ReactiveScope();
        scope.Effect(() => { runs++; loud.Value.Score = loud.Value.Score + 1; });

        Assert.Equal((1, 2), (runs, loud.Peek().Score));
        loud.Value.Score = 100; // somebody else's change is a reason
        Assert.Equal((2, 101), (runs, loud.Peek().Score));
    }

    [Fact]
    public void An_object_is_followed_whatever_the_state_declares_it_as()
    {
        // A state may be declared as object (the selected item of an items control is one): it is followed by what it is.
        var box = new Signal<object>(new Item { Score = 1 });
        var seen = 0;
        using var scope = new ReactiveScope();
        scope.Effect(() => seen = box.Value is Item item ? item.Score : -1);

        ((Item)box.Value).Score = 2;
        Assert.Equal(2, seen);

        box.Value = new object(); // one that does not report changes is left alone
        Assert.Equal(-1, seen);
    }

    [Fact]
    public async Task A_property_change_from_another_thread_runs_a_plain_effect_where_it_happens()
    {
        var item = new Signal<Item>(new Item { Score = 1 });
        (int Seen, int On) observed = (1, 0);
        using var scope = new ReactiveScope();
        scope.Effect(() => observed = (item.Value.Score, Environment.CurrentManagedThreadId));

        var writer = await Task.Run(() =>
        {
            item.Value.Score = 2;
            return Environment.CurrentManagedThreadId;
        }, TestContext.Current.CancellationToken);
        Assert.Equal((2, writer), observed); // ran on the writing thread, before the write returned
    }

    [Fact]
    public async Task A_property_change_from_another_thread_runs_a_bound_effect_on_its_dispatchers_thread()
    {
        // What a component relies on: its effects change its controls, so they do not run on the thread that wrote.
        var dispatcher = new ManualDispatcher();
        var item = new Signal<Item>(new Item { Score = 1 });
        var seen = 1;
        using var scope = new ReactiveScope();
        scope.BindTo(dispatcher);
        scope.Effect(() => seen = item.Value.Score);

        await Task.Run(() => item.Value.Score = 2, TestContext.Current.CancellationToken);
        Assert.Equal(1, seen);
        Assert.Equal(1, dispatcher.Asks);

        dispatcher.RunPosted();
        Assert.Equal(2, seen);
    }
}
