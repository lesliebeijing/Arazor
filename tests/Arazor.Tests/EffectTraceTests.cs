using System;
using System.Linq;
using Arazor.Runtime;
using Arazor.Runtime.Diagnostics;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// The recent effect runs kept for a diagnostic panel: started and stopped by the application, with the runs and
/// what each was about, and no cost when it is not started.
/// </summary>
public sealed class EffectTraceTests
{
    [Fact]
    public void Started_it_keeps_the_runs_and_stopped_it_gives_the_hook_back()
    {
        var previous = Rx.OnEffectRun;
        try
        {
            Rx.OnEffectRun = null;
            EffectTrace.Capacity = 200;
            EffectTrace.Start(200);
            Assert.True(EffectTrace.IsStarted);
            using var scope = new ReactiveScope();
            var count = new Signal<int>(0, "count");
            var effect = scope.Effect(() => { _ = count.Value; }, "EffectTraceTest");
            count.Value = 1;
            count.Value = 2;
            count.Value = 3;

            // Other test classes may run effects at the same time: look at this effect's own runs.
            EffectTraceEntry[] Mine() => EffectTrace.Snapshot().Where(entry => ReferenceEquals(entry.Run.Effect, effect)).ToArray();
            var runs = Mine();
            Assert.Equal(4, runs.Length); // the first run and one for each change
            Assert.All(runs.Skip(1), run => Assert.Contains("because count", run.Explanation, StringComparison.Ordinal));
            Assert.True(runs[0].At < runs[1].At);
            Assert.True(runs[3].Run.Run > runs[0].Run.Run);

            EffectTrace.Stop();
            Assert.False(EffectTrace.IsStarted);
            Assert.Null(Rx.OnEffectRun);
            count.Value = 4;
            Assert.Equal(4, Mine().Length);
        }
        finally
        {
            EffectTrace.Stop();
            Rx.OnEffectRun = previous;
            EffectTrace.Capacity = 200;
            EffectTrace.Clear();
        }
    }

    [Fact]
    public void A_handler_set_before_it_started_is_still_called_and_a_recorded_one_follows_every_run()
    {
        var previous = Rx.OnEffectRun;
        try
        {
            var before = 0;
            const string name = "EffectTraceFollow";
            Action<EffectRun> handler = run => { if (run.Effect.Name == name) before++; };
            Rx.OnEffectRun = handler;
            EffectTrace.Start();
            var followed = 0;
            EffectTrace.Recorded += OnRecorded;
            using var scope = new ReactiveScope();
            var count = new Signal<int>(0, "count");
            scope.Effect(() => { _ = count.Value; }, name);
            count.Value = 1;
            Assert.Equal(2, before);
            Assert.Equal(2, followed);
            EffectTrace.Stop();
            Assert.Same(handler, Rx.OnEffectRun);
            EffectTrace.Recorded -= OnRecorded;
            void OnRecorded(EffectTraceEntry entry) { if (entry.Run.Effect.Name == name) followed++; }
        }
        finally
        {
            EffectTrace.Stop();
            Rx.OnEffectRun = previous;
        }
    }
}
