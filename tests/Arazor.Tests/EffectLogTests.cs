using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Arazor.Runtime;
using Arazor.Tests.Fixtures;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// Why an effect ran, as a line says it (<see cref="Rx.Explain"/>, <see cref="Rx.EffectLog"/>): by the names the generator
/// gave the effect and what it reads, with what each changed source was and is, what reported a change through what it
/// read, and what it reads anew. What is one for everybody is set here, as in the lifecycle tests.
/// </summary>
[Collection(RunsAlone.Name)]
public sealed class EffectLogTests
{
    /// <summary>Has every run of every effect go to the handler for as long as it lives. <see cref="Rx.OnEffectRun"/> is put back.</summary>
    private sealed class Watching : IDisposable
    {
        private readonly Action<EffectRun>? _previous = Rx.OnEffectRun;

        public Watching(Action<EffectRun> handler) => Rx.OnEffectRun = handler;

        public void Dispose() => Rx.OnEffectRun = _previous;
    }

    /// <summary>Has every run of every effect written where it is told for as long as it lives. <see cref="Rx.EffectLog"/> is put back.</summary>
    private sealed class Logging : IDisposable
    {
        private readonly TextWriter? _previous = Rx.EffectLog;

        public Logging(TextWriter log) => Rx.EffectLog = log;

        public void Dispose() => Rx.EffectLog = _previous;
    }

    /// <summary>An object that reports its own changes, as a row's item does.</summary>
    private sealed class Model(string title) : INotifyPropertyChanged
    {
        private string _title = title;

        public string Title
        {
            get => _title;
            set
            {
                _title = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Title)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private static string[] Lines(StringWriter writer) => writer.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.TrimEnd('\r')).ToArray();

    // With the effect's number, which is anybody's, as "n".
    private static string Of(EffectRun run) => Regex.Replace(Rx.Explain(run), @"#\d+ run", "#n run");

    [Fact]
    public void A_run_is_said_to_be_its_first_by_what_changed_with_what_it_was_and_is_or_asked_for_by_hand()
    {
        var count = new Signal<int>(3, "Counter.count");
        var show = new Signal<bool>(true, "Counter.show");
        var runs = new List<EffectRun>();
        using var watching = new Watching(runs.Add);
        using var scope = new ReactiveScope();
        scope.Effect(() =>
        {
            _ = count.Value;
            if (count.Value < 2) _ = show.Value;
        }, "Counter.Watch");

        // The effect by its name and number; a source of its own class by its member alone.
        Assert.Equal("Counter.Watch#n run 1: first run; reads count", Of(runs[0]));
        Assert.True(runs[0].Effect.Number > 0);
        count.Value = 1;
        Assert.Equal("Counter.Watch#n run 2: because count 3 → 1; reads count, show (newly: show)", Of(runs[1]));
        Assert.Equal(new SourceChange(count, Known: true, Before: 3, Now: 1, Changes: 1), runs[1].Changes[0]);
        show.Value = false;
        Assert.Equal("Counter.Watch#n run 3: because show True → False; reads count, show", Of(runs[2]));
        count.Value = 3;
        Assert.Equal("Counter.Watch#n run 4: because count 1 → 3; reads count (no longer: show)", Of(runs[3]));
        Assert.Equal([show], runs[3].Dropped);
        runs[3].Effect.Run();
        Assert.Equal("Counter.Watch#n run 5: nothing it read changed: asked to run by hand; reads count", Of(runs[4]));
        Assert.Empty(runs[4].Changes);
    }

    [Fact]
    public void What_changed_twice_since_the_last_run_is_said_by_how_many_times_and_what_it_is_now()
    {
        var count = new Signal<int>(0, "Counter.count");
        var runs = new List<EffectRun>();
        using var watching = new Watching(runs.Add);
        using var scope = new ReactiveScope();
        scope.Effect(() => _ = count.Value, "Counter.Watch");

        // In one batch: the effect runs once, for both writes; what it was between them is not said to be what it read.
        Rx.Batch(() =>
        {
            count.Value = 1;
            count.Value = 2;
        });
        Assert.Equal(2, runs.Count);
        Assert.Equal("Counter.Watch#n run 2: because count now 2 (changed 2 times); reads count", Of(runs[1]));
        Assert.Equal(new SourceChange(count, Known: false, Before: 1, Now: 2, Changes: 2), runs[1].Changes[0]);
    }

    [Fact]
    public void A_list_made_anew_with_the_same_items_is_said_to_be_another_list()
    {
        // The classic surprise: the items are all the same, and every effect that reads the list runs again — because
        // the list is another one. Said with what tells the two apart.
        var items = new Signal<List<int>>([1, 2], "Counter.items");
        var runs = new List<EffectRun>();
        using var watching = new Watching(runs.Add);
        using var scope = new ReactiveScope();
        scope.Effect(() => _ = items.Value.Count, "Counter.Watch");

        items.Value = [1, 2];
        Assert.Equal($"Counter.Watch#n run 2: because items List`1(2)#{RuntimeHelpersId(runs[1].Changes[0].Before)} → List`1(2)#{RuntimeHelpersId(runs[1].Changes[0].Now)}; reads items", Of(runs[1]));
        Assert.NotSame(runs[1].Changes[0].Before, runs[1].Changes[0].Now);
        Assert.Equal("List`1(2)", Rx.Describe(new List<int> { 1, 2 }).Split('#')[0]);
    }

    private static string RuntimeHelpersId(object? value)
        => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(value!).ToString("x", System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public void An_object_that_reports_a_change_through_what_an_effect_reads_is_said_to_be_what_made_it_run()
    {
        var row = new Signal<Model>(new Model("a"), "Counter.row");
        var runs = new List<EffectRun>();
        using var watching = new Watching(runs.Add);
        using var scope = new ReactiveScope();
        scope.Effect(() => _ = row.Value.Title, "Counter.Watch");

        // The object is the same, and it is not a source: the effect runs because of what it reported, said with the
        // source that handed it.
        row.Value.Title = "b";
        var change = Assert.Single(runs[1].Followed);
        Assert.Equal((row, row.Value), (change.Through, change.Object));
        Assert.Empty(runs[1].Changed);
        Assert.Equal($"Counter.Watch#n run 2: because what row holds reported a change: Model#{RuntimeHelpersId(row.Value)}; reads row", Of(runs[1]));

        // Another object altogether is a change of the source itself.
        row.Value = new Model("c");
        Assert.Empty(runs[2].Followed);
        Assert.Equal([row], runs[2].Changed);
    }

    [Fact]
    public void A_source_of_another_class_is_said_by_its_class_too_and_what_nobody_named_by_what_it_is()
    {
        var query = new Signal<string>("a", "LogSession.query");
        var runs = new List<EffectRun>();
        using var watching = new Watching(runs.Add);
        using var scope = new ReactiveScope();
        scope.Effect(() => _ = query.Value, "MainView.Text@12");

        query.Value = "ab";
        Assert.Equal("MainView.Text@12#n run 2: because LogSession.query \"a\" → \"ab\"; reads LogSession.query", Of(runs[1]));

        var anonymous = new Signal<int>(5);
        scope.Effect(() => _ = anonymous.Value);
        Assert.Equal($"effect#n run 1: first run; reads {anonymous}", Of(runs[2]));
        Assert.StartsWith("Signal<Int32>#", anonymous.ToString(), StringComparison.Ordinal);
        Assert.Equal("Counter.count", new Signal<int>(0, "Counter.count").ToString());
    }

    [Fact]
    public void The_log_writes_a_line_for_every_run_while_it_is_set_and_nothing_is_kept_for_it_otherwise()
    {
        var lines = new StringWriter();
        var count = new Signal<int>(0, "Counter.count");
        using var scope = new ReactiveScope();
        scope.Effect(() => _ = count.Value, "Counter.Watch");
        Assert.Equal("", lines.ToString()); // nothing is written while nothing is set

        using (var logging = new Logging(lines))
        {
            count.Value = 1;
            scope.Effect(() => _ = count.Value * 2, "Counter.Double");
            count.Value = 2;
        }
        count.Value = 3;
        Assert.Equal(
            ["Counter.Watch#n run 2: because count 0 → 1; reads count", "Counter.Double#n run 1: first run; reads count", "Counter.Watch#n run 3: because count 1 → 2; reads count",
             "Counter.Double#n run 2: because count 1 → 2; reads count"],
            Lines(lines).Select(line => Regex.Replace(line, @"#\d+ run", "#n run")));
    }

    [Fact]
    public void What_the_log_throws_is_reported_as_what_an_effect_throws_is()
    {
        var reported = new List<Exception>();
        var previous = Rx.OnError;
        Rx.OnError = reported.Add;
        try
        {
            Rx.EffectLog = new ClosedWriter();
            using var scope = new ReactiveScope();
            scope.Effect(() => { }, "Counter.Watch");
            Assert.Equal(["closed"], reported.Select(error => error.Message));
        }
        finally
        {
            Rx.OnError = previous;
            Rx.EffectLog = null;
        }
    }

    private sealed class ClosedWriter() : TextWriter
    {
        public override Encoding Encoding => Encoding.UTF8;

        public override void WriteLine(string? value) => throw new IOException("closed");
    }

    [AvaloniaFact]
    public void The_runs_of_a_component_are_said_by_the_names_the_generator_gave_its_states_its_derived_values_and_its_bindings()
    {
        var lines = new StringWriter();
        using var logging = new Logging(lines);
        var view = new FollowedObject();
        var window = new Window { Width = 400, Height = 300, Content = view };
        try
        {
            window.Show();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
            // What was said while the view was made: its bindings' first runs, each by the attribute and the line it is on.
            Assert.Contains(Lines(lines), line => Regex.IsMatch(line, @"^FollowedObject\.Text@3#\d+ run 1: first run; reads _item$"));
            Assert.Contains(Lines(lines), line => Regex.IsMatch(line, @"^FollowedObject\.Text@5#\d+ run 1: first run; reads IsDirty$"));

            // The object inside the state changed: what reads it ran for that, said with the source that handed the object.
            var before = Lines(lines).Length;
            view.SetScore(3);
            var said = Lines(lines).Skip(before).ToArray();
            Assert.Contains(said, line => Regex.IsMatch(line, @"^FollowedObject\.Text@3#\d+ run 2: because what _item holds reported a change: Model#[0-9a-f]+; reads _item$"));
            Assert.Contains(said, line => Regex.IsMatch(line, @"^FollowedObject\.Text@4#\d+ run 2: because what Selected holds reported a change: Model#[0-9a-f]+; reads Selected$"));
            Assert.Contains(said, line => Regex.IsMatch(line, @"^FollowedObject\.Text@5#\d+ run 2: because IsDirty False → True; reads IsDirty$"));
        }
        finally
        {
            window.Close();
        }
    }
}
