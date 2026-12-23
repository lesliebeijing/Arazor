using System;
using System.Collections.Generic;
using System.Threading;

namespace Arazor.Runtime.Diagnostics;

/// <summary>One run of one effect, as it was watched: what <see cref="Rx.Explain(EffectRun)"/> says about it, and when.</summary>
public sealed record EffectTraceEntry(EffectRun Run, string Explanation, long At);

/// <summary>
/// The recent runs of every effect, for a diagnostic panel or a test: <see cref="Start"/> hooks
/// <see cref="Rx.OnEffectRun"/> and keeps the last <see cref="Capacity"/> runs, oldest first.
/// It is off until started, so ordinary runs pay nothing for it. A handler set on <see cref="Rx.OnEffectRun"/>
/// before <see cref="Start"/> is still called; <see cref="Stop"/> gives the hook back as it was.
/// </summary>
public static class EffectTrace
{
    private static readonly object Gate = new();
    private static readonly LinkedList<EffectTraceEntry> Runs = new();
    private static Action<EffectRun>? _before;
    private static bool _started;
    private static long _sequence;
    private static int _capacity = 200;

    /// <summary>How many runs are kept: the oldest go when a new one comes and there are more than this. At least 1.</summary>
    public static int Capacity
    {
        get => _capacity;
        set
        {
            lock (Gate)
            {
                _capacity = Math.Max(1, value);
                while (Runs.Count > _capacity) Runs.RemoveFirst();
            }
        }
    }

    /// <summary>True while runs are being kept.</summary>
    public static bool IsStarted
    {
        get { lock (Gate) return _started; }
    }

    /// <summary>Called once for every run kept, after the list has it: what a panel or a test can follow.</summary>
    public static event Action<EffectTraceEntry>? Recorded;

    /// <summary>Starts keeping the last <paramref name="capacity"/> runs. Calling it again only changes the capacity.</summary>
    public static void Start(int capacity = 200)
    {
        lock (Gate)
        {
            _capacity = Math.Max(1, capacity);
            if (_started) { while (Runs.Count > _capacity) Runs.RemoveFirst(); return; }
            _before = Rx.OnEffectRun;
            _started = true;
            Rx.OnEffectRun = OnRun;
        }
    }

    /// <summary>Stops keeping runs and puts back the hook that was there before <see cref="Start"/>.</summary>
    public static void Stop()
    {
        lock (Gate)
        {
            if (!_started) return;
            _started = false;
            Rx.OnEffectRun = _before;
            _before = null;
        }
    }

    /// <summary>The runs kept, oldest first: a copy that does not change while a reader looks.</summary>
    public static EffectTraceEntry[] Snapshot()
    {
        lock (Gate) return new List<EffectTraceEntry>(Runs).ToArray();
    }

    /// <summary>Lets go of every run kept (and keeps watching, if started).</summary>
    public static void Clear()
    {
        lock (Gate) Runs.Clear();
    }

    private static void OnRun(EffectRun run)
    {
        var before = _before;
        before?.Invoke(run);
        EffectTraceEntry entry;
        lock (Gate)
        {
            entry = new EffectTraceEntry(run, Rx.Explain(run), Interlocked.Increment(ref _sequence));
            Runs.AddLast(entry);
            while (Runs.Count > _capacity) Runs.RemoveFirst();
        }
        Recorded?.Invoke(entry);
    }
}
