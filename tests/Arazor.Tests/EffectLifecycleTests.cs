using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Arazor.Runtime;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// The tests that may not run at the same time as any other. Some set what is one for everybody
/// (<see cref="Rx.OnError"/>, <see cref="Rx.OnEffectRun"/>); some write from several threads, and the scheduler is
/// one for the whole process, so a flush of theirs runs another test's effects where that test does not expect it.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class RunsAlone
{
    public const string Name = "Arazor.RunsAlone";
}

/// <summary>
/// What an effect may leave going: what it returns, and its asynchronous part. And the token a scope hands out.
/// </summary>
[Collection(RunsAlone.Name)]
public sealed class EffectLifecycleTests
{
    private sealed class Handle(Action onDispose) : IDisposable
    {
        public void Dispose() => onDispose();
    }

    /// <summary>Has effect errors go to the handler for as long as it lives. <see cref="Rx.OnError"/> is everybody's: it is put back.</summary>
    private sealed class Reporting : IDisposable
    {
        private readonly Action<Exception>? _previous = Rx.OnError;

        public Reporting(Action<Exception> handler) => Rx.OnError = handler;

        public void Dispose() => Rx.OnError = _previous;
    }

    /// <summary>Has every run of every effect go to the handler for as long as it lives. <see cref="Rx.OnEffectRun"/> is put back.</summary>
    private sealed class Watching : IDisposable
    {
        private readonly Action<EffectRun>? _previous = Rx.OnEffectRun;

        public Watching(Action<EffectRun> handler) => Rx.OnEffectRun = handler;

        public void Dispose() => Rx.OnEffectRun = _previous;
    }

    /// <summary>Waits until the condition holds; the continuations of asynchronous effects come in on their own.</summary>
    private static async Task UntilAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!condition()) await Task.Delay(1, timeout.Token);
    }

    [Fact]
    public void What_an_effect_returns_is_let_go_before_it_runs_again_and_when_the_effect_is()
    {
        var step = new Signal<int>(0);
        var letGo = new List<int>();
        var scope = new ReactiveScope();
        var effect = scope.EffectWithTeardown(() =>
        {
            var current = step.Value;
            return new Handle(() => letGo.Add(current));
        });

        Assert.Empty(letGo); // nothing to let go of while it is going
        step.Value = 1;
        Assert.Equal([0], letGo); // what the first run returned, before the second ran
        effect.Dispose();
        Assert.Equal([0, 1], letGo);
        step.Value = 2;
        Assert.Equal([0, 1], letGo); // a disposed effect has nothing left
    }

    [Fact]
    public void What_a_body_throwing_half_way_returned_is_not_let_go_of()
    {
        var step = new Signal<int>(0);
        var letGo = 0;
        Exception? reported = null;
        using var reporting = new Reporting(error => reported = error);
        var scope = new ReactiveScope();
        try
        {
            scope.EffectWithTeardown(() =>
            {
                if (step.Value == 1) throw new InvalidOperationException("half way");
                return new Handle(() => letGo++);
            });
            step.Value = 1; // the first run's handle is let go, the second throws before it has anything
            Assert.Equal((1, "half way"), (letGo, reported?.Message));
            step.Value = 2; // nothing was kept from the run that threw
            Assert.Equal(1, letGo);
        }
        finally
        {
            scope.Dispose();
        }
        Assert.Equal(2, letGo); // the last run's handle goes with the effect
    }

    [Fact]
    public async Task An_async_effect_depends_on_what_it_reads_before_its_first_await()
    {
        var before = new Signal<int>(0);
        var after = new Signal<int>(0);
        var runs = 0;
        var seenAfter = -1;
        using var scope = new ReactiveScope();
        scope.AsyncEffect(async token =>
        {
            runs++;
            _ = before.Value;
            await Task.Yield();
            seenAfter = after.Value; // read after the first await: not a dependency
        });
        await UntilAsync(() => seenAfter == 0);

        after.Value = 1;
        Assert.Equal(1, runs);
        before.Value = 1;
        await UntilAsync(() => runs == 2 && seenAfter == 1);
    }

    [Fact]
    public async Task An_async_effects_token_is_cancelled_when_it_runs_again_and_when_the_effect_is()
    {
        var key = new Signal<int>(0);
        var tokens = new List<CancellationToken>();
        var scope = new ReactiveScope();
        try
        {
            var effect = scope.AsyncEffect(async token =>
            {
                tokens.Add(token);
                _ = key.Value;
                await Task.Delay(Timeout.Infinite, token);
            });
            await UntilAsync(() => tokens.Count == 1);
            Assert.False(tokens[0].IsCancellationRequested);

            key.Value = 1; // makes it run again: the run before is told to stop first
            await UntilAsync(() => tokens.Count == 2);
            Assert.True(tokens[0].IsCancellationRequested);
            Assert.False(tokens[1].IsCancellationRequested);

            effect.Dispose();
            Assert.True(tokens[1].IsCancellationRequested);
            key.Value = 2;
            Assert.Equal(2, tokens.Count);
        }
        finally
        {
            scope.Dispose();
        }
    }

    [Fact]
    public async Task An_async_effect_is_not_made_to_run_again_by_what_its_own_body_writes()
    {
        // The trap of an effect that awaits: it reads a state, and its body writes that state later. Writing it
        // from its own body is its own doing, before the first await and after it alike.
        var shown = new Signal<int>(0);
        var runs = 0;
        var observed = -1;
        using var scope = new ReactiveScope();
        scope.Effect(() => observed = shown.Value); // somebody else: sees every write
        scope.AsyncEffect(async token =>
        {
            runs++;
            var current = shown.Value;
            shown.Value = current + 1;
            await Task.Yield();
            shown.Value = shown.Value + 1;
        });
        await UntilAsync(() => observed == 2);
        Assert.Equal((1, 2), (runs, shown.Value)); // two writes of its own, one run

        shown.Value = 10; // somebody else's write is a reason
        await UntilAsync(() => observed == 12);
        await Task.Delay(20, TestContext.Current.CancellationToken);
        Assert.Equal(2, runs);
    }

    [Fact]
    public async Task What_another_effect_writes_inside_an_async_bodys_continuation_is_not_that_bodys_own()
    {
        // The write to "first" happens while the asynchronous effect's body is on the stack (its continuation made
        // the other effect run), but it is the other effect's doing: the asynchronous effect depends on it.
        var first = new Signal<int>(0);
        var second = new Signal<int>(0);
        var runs = 0;
        using var scope = new ReactiveScope();
        scope.Effect(() => { if (second.Value == 1) first.Value = 1; });
        scope.AsyncEffect(async token =>
        {
            runs++;
            _ = first.Value;
            await Task.Yield();
            second.Value = 1;
        });
        await UntilAsync(() => runs == 2);
        await Task.Delay(20, TestContext.Current.CancellationToken);
        Assert.Equal((2, 1, 1), (runs, first.Value, second.Value)); // once more for what the other effect wrote, and settled there
    }

    [Fact]
    public async Task An_error_after_the_await_is_reported_a_cancellation_is_not_and_the_effect_goes_on()
    {
        var errors = new List<Exception>();
        using var reporting = new Reporting(errors.Add);
        var key = new Signal<int>(0);
        var runs = 0;
        var scope = new ReactiveScope();
        try
        {
            scope.AsyncEffect(async token =>
            {
                runs++;
                var current = key.Value;
                await Task.Yield();
                if (current == 1) throw new InvalidOperationException("after the await");
                if (current == 2) await Task.Delay(Timeout.Infinite, token);
            });

            key.Value = 1;
            await UntilAsync(() => errors.Count == 1);
            Assert.Equal("after the await", errors[0].Message);

            key.Value = 2; // it still runs after an error (the run on making it was the first)
            await UntilAsync(() => runs == 3);
            scope.Dispose(); // the run waiting is cancelled: that is not an error
            Assert.Single(errors);
        }
        finally
        {
            scope.Dispose();
        }
    }

    [Fact]
    public void Every_run_can_be_watched_with_what_had_changed_to_make_it_run()
    {
        var a = new Signal<int>(1);
        var b = new Signal<int>(10);
        var runs = new List<EffectRun>();
        using var watching = new Watching(runs.Add);
        using var scope = new ReactiveScope();
        var effect = scope.Effect(() => _ = a.Value + b.Value);
        a.Value = 2;
        Rx.Batch(() => { a.Value = 3; b.Value = 20; });
        effect.Run(); // by hand: nothing it read had changed

        Assert.Equal([1, 2, 3, 4], runs.Select(run => run.Run));
        Assert.All(runs, run => Assert.Same(effect, run.Effect));
        Assert.Empty(runs[0].Changed); // the run on making it
        Assert.Equal([a], runs[1].Changed);
        Assert.Equal([a, b], runs[2].Changed); // once, for both: the batch ran it once
        Assert.Empty(runs[3].Changed);
        Assert.All(runs, run => Assert.Equal([a, b], run.Read));
        Assert.Equal(4, effect.RunCount);
    }

    [Fact]
    public async Task An_async_effect_reports_the_run_it_started_and_what_it_reads_before_its_first_await()
    {
        var key = new Signal<int>(0);
        var later = new Signal<int>(0);
        var runs = new List<EffectRun>();
        using var watching = new Watching(runs.Add);
        using var scope = new ReactiveScope();
        scope.AsyncEffect(async token =>
        {
            _ = key.Value;
            await Task.Yield();
            _ = later.Value;
        });
        key.Value = 1;
        await UntilAsync(() => runs.Count == 2);

        Assert.Equal([1, 2], runs.Select(run => run.Run));
        Assert.Equal([key], runs[1].Changed);
        Assert.All(runs, run => Assert.Equal([key], run.Read)); // what it read after the await is not a dependency
    }

    [Fact]
    public void The_token_a_scope_hands_out_is_cancelled_when_the_scope_is_released()
    {
        var scope = new ReactiveScope();
        var child = scope.CreateChild();
        var token = scope.CancellationToken;
        var childToken = child.CancellationToken;
        Assert.True(token.CanBeCanceled);
        Assert.False(token.IsCancellationRequested);

        child.Dispose();
        Assert.True(childToken.IsCancellationRequested); // a row leaving its list
        Assert.False(token.IsCancellationRequested);

        scope.Dispose();
        Assert.True(token.IsCancellationRequested);
        Assert.True(scope.CancellationToken.IsCancellationRequested); // asked for too late: already cancelled
    }
}
