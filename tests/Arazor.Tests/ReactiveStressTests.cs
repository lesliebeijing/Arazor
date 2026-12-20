using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Arazor.Runtime;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// The reactive core under more than a few steps: sequences of changes made up as they go, checked against the same
/// thing worked out the plain way; and threads writing at the same time. The seeds are fixed, so a failure repeats.
/// Runs alone: the threads it writes from flush the one queue there is, other tests' effects included.
/// </summary>
[Collection(RunsAlone.Name)]
public sealed class ReactiveStressTests
{
    private sealed class Item : ReactiveObject
    {
        private int _score;

        public int Score { get => _score; set => Set(ref _score, value); }
    }

    /// <summary>A thread several writers post to at once: the core asks the dispatcher of a bound scope from the thread that wrote.</summary>
    private sealed class PumpedDispatcher : IReactiveDispatcher
    {
        private readonly ConcurrentQueue<Action> _posted = new();

        public int Thread { get; set; }

        public bool CheckAccess() => Thread != 0 && Environment.CurrentManagedThreadId == Thread;

        public void Post(Action action) => _posted.Enqueue(action);

        /// <summary>Runs what was posted, as the dispatcher's thread.</summary>
        public void RunPosted()
        {
            Thread = Environment.CurrentManagedThreadId;
            while (_posted.TryDequeue(out var action)) action();
            Thread = 0;
        }
    }

    private static int Apply(char op, int x, int y) => op switch
    {
        '+' => x + y,
        '-' => x - y,
        'm' => Math.Min(x, y),
        _ => Math.Max(x, y),
    };

    [Fact]
    public void Random_changes_keep_every_derived_value_equal_to_what_it_is_derived_from()
    {
        foreach (var seed in new[] { 1, 2, 3, 5, 8, 13, 21, 34 })
        {
            var random = new Random(seed);
            const int Sources = 6, Derived = 12;
            var signals = new Signal<int>[Sources];
            var values = new int[Sources];
            for (var i = 0; i < Sources; i++) signals[i] = new Signal<int>(values[i] = random.Next(100));

            // Derived value number n is made of two of what comes before it: a source, or a derived value with a lower number.
            var left = new int[Derived];
            var right = new int[Derived];
            var ops = new char[Derived];
            var shown = new int[Derived];
            var expected = new int[Derived];
            var computeds = new Computed<int>[Derived];
            int At(int n) => n < Sources ? signals[n].Value : computeds[n - Sources].Value;
            int PlainAt(int n) => n < Sources ? values[n] : PlainOf(n - Sources);
            int PlainOf(int d) => expected[d] = Apply(ops[d], PlainAt(left[d]), PlainAt(right[d]));

            using var scope = new ReactiveScope();
            for (var i = 0; i < Derived; i++)
            {
                ops[i] = "+-mM"[random.Next(4)];
                var (l, r) = (left[i] = random.Next(Sources + i), right[i] = random.Next(Sources + i));
                var op = ops[i];
                computeds[i] = new Computed<int>(() => Apply(op, At(l), At(r)));
                var index = i;
                scope.Effect(() => shown[index] = computeds[index].Value);
            }

            for (var step = 0; step < 300; step++)
            {
                var which = random.Next(Sources);
                signals[which].Value = values[which] = random.Next(100);
                for (var d = 0; d < Derived; d++) PlainOf(d);
                Assert.True(expected.SequenceEqual(shown), $"seed {seed}, step {step}: shown [{string.Join(", ", shown)}], should be [{string.Join(", ", expected)}]");
            }
        }
    }

    [Fact]
    public void Scopes_made_and_released_at_random_leave_no_subscription_behind()
    {
        var random = new Random(34);
        var signals = Enumerable.Range(0, 5).Select(_ => new Signal<int>(0)).ToArray();
        for (var round = 0; round < 300; round++)
        {
            using var root = new ReactiveScope();
            var scopes = new List<ReactiveScope> { root };
            foreach (var made in Enumerable.Range(0, random.Next(1, 10)))
            {
                var live = scopes.Where(scope => !scope.IsDisposed).ToArray();
                var scope = random.Next(4) == 0 ? root : live[random.Next(live.Length)];
                var child = scope.CreateChild();
                scopes.Add(child);
                var read = signals.OrderBy(_ => random.Next()).Take(random.Next(1, 4)).ToArray();
                child.Effect(() => { foreach (var signal in read) _ = signal.Value; });
                child.Own(new Computed<int>(() => read.Sum(signal => signal.Value)));
                if (random.Next(3) == 0) child.Dispose(); // some go before the rest
            }
            signals[random.Next(signals.Length)].Value = round; // a change while they are there

            root.Dispose();
            Assert.All(signals, signal => Assert.Equal(0, signal.SubscriberCount));
        }
    }

    /// <summary>Four threads write 2,000 times each while the dispatcher is pumped for what they queue there.</summary>
    private static async Task WritingWhile(Action write, PumpedDispatcher dispatcher)
    {
        var writers = Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
        {
            for (var i = 0; i < 2_000; i++) write();
        }, TestContext.Current.CancellationToken)).ToArray();
        while (writers.Any(task => !task.IsCompleted))
        {
            dispatcher.RunPosted();
            await Task.Yield();
        }
        await Task.WhenAll(writers);
        dispatcher.RunPosted();
    }

    [Fact]
    public async Task Many_threads_writing_while_a_dispatcher_shows_the_value_end_on_the_last_one()
    {
        var dispatcher = new PumpedDispatcher();
        var counter = new Signal<int>(0);
        var runs = 0;
        var shown = -1;
        var scope = new ReactiveScope();
        scope.BindTo(dispatcher);
        scope.Effect(() => { runs++; shown = counter.Value; });

        await WritingWhile(() => counter.Value = counter.Peek() + 1, dispatcher);
        Assert.True(runs >= 1, "the effect ran at all");
        Assert.Equal(counter.Peek(), shown); // it shows the last value
        Assert.Equal(1, counter.SubscriberCount);
        var settled = (runs, shown);

        scope.Dispose(); // the writes go on
        await WritingWhile(() => counter.Value = counter.Peek() + 1, dispatcher);
        Assert.Equal(settled, (runs, shown)); // and change nothing any more
        Assert.Equal(0, counter.SubscriberCount);
    }

    [Fact]
    public async Task A_change_inside_an_object_reported_from_another_thread_reaches_the_effect_bound_to_a_dispatcher()
    {
        var dispatcher = new PumpedDispatcher();
        var item = new Signal<Item>(new Item());
        var seen = -1;
        using var scope = new ReactiveScope();
        scope.BindTo(dispatcher);
        scope.Effect(() => seen = item.Value.Score);

        for (var expected = 1; expected <= 200; expected++)
        {
            await Task.Run(() => item.Value.Score = expected, TestContext.Current.CancellationToken);
            Assert.Equal(expected - 1, seen); // not on the thread that wrote
            dispatcher.RunPosted();
            Assert.Equal(expected, seen);
        }
    }
}
