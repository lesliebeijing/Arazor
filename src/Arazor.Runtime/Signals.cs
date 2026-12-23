using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Arazor.Runtime;

/// <summary>
/// Whether a value of type <typeparamref name="T"/> may be an object that reports its own changes, and so is
/// followed where a signal or computed hands it out (<see cref="Rx.Follow"/>). A struct is a copy: nobody reaches it
/// to change it. A value declared as <c>object</c> may be anything: it is looked at when it is read.
/// </summary>
internal static class Followed<T>
{
    public static readonly bool Maybe = !typeof(T).IsValueType
        && (typeof(T) == typeof(object) || typeof(INotifyPropertyChanged).IsAssignableFrom(typeof(T)));
}

/// <summary>
/// A reactive value that effects and <c>[Derived]</c> computations can depend on.
/// Zero reflection and NativeAOT friendly. It may be written from any thread: the effects of a
/// component always run on the UI thread (see <see cref="Rx"/>); read it on the UI thread.
/// </summary>
public sealed class Signal<T> : ReactiveSource
{
    private T _value;

    public Signal(T initial) : this(initial, null)
    {
    }

    /// <summary>The same, named — <see cref="ReactiveSource.Name"/>: said of a run of an effect that reads it.</summary>
    public Signal(T initial, string? name) : base("Signal<" + typeof(T).Name + ">")
    {
        _value = initial;
        Name = name;
    }

    /// <summary>
    /// Current value. Reading it inside an effect or computed registers a dependency: on the signal, and on the object
    /// it holds when that reports changes (<see cref="Rx.Follow"/>).
    /// </summary>
    public T Value
    {
        get { Rx.Track(this); if (Followed<T>.Maybe) Rx.Follow(_value, this); return _value; }
        set => Set(value);
    }

    /// <summary>Current value without registering a dependency.</summary>
    public T Peek() => _value;

    public void Set(T value)
    {
        if (EqualityComparer<T>.Default.Equals(_value, value)) return;
        Changing(_value);
        _value = value;
        BumpVersion();
        NotifySubscribers();
    }

    public override void Refresh()
    {
    }

    internal override object? Held => _value;
}

/// <summary>
/// Lazily evaluated, cached, dependency-tracked value (backs <c>[Derived]</c>).
/// Re-computes only when a dependency really changed; never publishes intermediate (glitch) values.
/// </summary>
public sealed class Computed<T> : ReactiveSource, IReactiveSubscriber, IDisposable
{
    private readonly Func<T> _fn;
    private T _value = default!;
    private bool _initialized;
    private bool _dirty = true;
    private bool _computing;
    private bool _disposed;
    private readonly object _gate = new();

    public Computed(Func<T> fn) : this(fn, null)
    {
    }

    /// <summary>The same, named — <see cref="ReactiveSource.Name"/>: said of a run of an effect that reads it.</summary>
    public Computed(Func<T> fn, string? name) : base("Computed<" + typeof(T).Name + ">")
    {
        _fn = fn;
        _dependencies = new DependencyList(this);
        Name = name;
    }

    private readonly DependencyList _dependencies;
    DependencyList IReactiveSubscriber.Dependencies => _dependencies;

    /// <summary>
    /// Current value. Reading it inside an effect or computed registers a dependency: on this value, and on the object
    /// it is when that reports changes (<see cref="Rx.Follow"/>).
    /// </summary>
    public T Value
    {
        get { Refresh(); Rx.Track(this); if (Followed<T>.Maybe) Rx.Follow(_value, this); return _value; }
    }

    /// <summary>Current value without registering a dependency.</summary>
    public T Peek()
    {
        Refresh();
        return _value;
    }

    /// <summary>
    /// Stops observing sources (called when the owning scope is disposed). Without it a computed that reads a
    /// long-lived shared signal would keep the scope's owner alive through that signal's subscriber list.
    /// </summary>
    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _dirty = true;
            _dependencies.UnsubscribeAll();
        }
    }

    /// <summary>
    /// A derived value may be read from another thread than the effects that show it, so one thread
    /// at a time refreshes it (and its dependency list). The lock is re-entrant: the computation
    /// may read the value itself, which is what detects a circular dependency.
    /// </summary>
    public override void Refresh()
    {
        lock (_gate)
        {
            RefreshCore();
        }
    }

    private void RefreshCore()
    {
        if (!_dirty) return;
        if (_computing) throw new InvalidOperationException("[Arazor] Circular dependency detected in a [Derived] value.");

        if (_disposed)
        {
            // No owner to notify any more: recompute on demand without subscribing to anything.
            var fresh = _fn();
            if (!EqualityComparer<T>.Default.Equals(_value, fresh))
            {
                if (_initialized) Changing(_value);
                BumpVersion();
            }
            _value = fresh;
            _dirty = false;
            return;
        }

        if (_initialized && !_dependencies.HasChanged())
        {
            _dirty = false;
            return;
        }

        _dependencies.UnsubscribeAll();
        Rx.RunWith(this, () =>
        {
            _computing = true;
            try
            {
                var next = _fn();
                if (!_initialized || !EqualityComparer<T>.Default.Equals(_value, next))
                {
                    if (_initialized) Changing(_value);
                    _value = next;
                    BumpVersion();
                }
                _initialized = true;
                _dirty = false;
            }
            finally
            {
                _computing = false;
            }
        });
    }

    internal override object? Held => _value;

    public void NotifyChanged()
    {
        lock (_gate)
        {
            if (_dirty) return;
            _dirty = true;
        }
        NotifySubscribers();
    }
}

/// <summary>
/// Side effect that re-runs whenever any signal it read during the last run changes. Its body is one of three:
/// an action; one that returns what has to be let go before it runs again (<see cref="WithTeardown(Func{IDisposable?})"/>); or an
/// asynchronous one (<see cref="Async(Func{CancellationToken, Task})"/>) that depends on what it reads before its first await, and whose token is
/// cancelled when it has to run again.
/// </summary>
public sealed class Effect : IReactiveSubscriber, IDisposable
{
    private readonly Action? _run;
    private readonly Func<IDisposable?>? _withTeardown;
    private readonly Func<CancellationToken, Task>? _async;

    /// <summary>What the last run returned that has to be let go (<see cref="WithTeardown(Func{IDisposable?})"/>).</summary>
    private IDisposable? _teardown;

    /// <summary>The token of the asynchronous run going on, if there is one: cancelled when the effect has to run again or is gone.</summary>
    private CancellationTokenSource? _tokenSource;

    private int _runs;
    private bool _disposed;
    internal bool Queued;

    /// <summary>The scope that owns the effect, if there is one.</summary>
    internal ReactiveScope? Scope { get; set; }

    /// <summary>The thread running the effect body right now (0: none). One running elsewhere is left to it.</summary>
    internal volatile int RunningOn;

    /// <summary>
    /// The thread whose flush took it last (0: none). While that thread's flush is going it is left to that
    /// thread, between two of its runs too, when it is queued and running nowhere. Guarded with the queue.
    /// </summary>
    internal int FlushOwner;

    /// <summary>
    /// The thread in whose batch it was queued (0: not in one). Until that batch is done, it is that thread's flush
    /// that runs it: the batch is to be whole when it does. Guarded with the queue.
    /// </summary>
    internal int BatchedBy;

    /// <summary>
    /// Where the effect runs when its scope is bound to a dispatcher: the effects below a component change its
    /// controls, so they run on that dispatcher's thread only. Null for the effect of a plain scope, which owns
    /// no controls and runs where it is queued.
    /// </summary>
    internal IReactiveDispatcher? BoundTo;

    public bool IsDisposed => _disposed;

    /// <summary>How many times the effect has run, the run on making it included.</summary>
    public int RunCount => _runs;

    /// <summary>
    /// What it is called when a run of it is explained (<see cref="Rx.Explain"/>, <see cref="Rx.EffectLog"/>): the name
    /// the generator gave it — the method of an <c>[Effect]</c>, the attribute and line of a binding — or one given where
    /// it is made. Null of an effect nobody named.
    /// </summary>
    public string? Name { get; }

    /// <summary>
    /// Its number among the effects whose runs were looked at: what tells one from another of the same name (a row's
    /// binding from the binding of another row). 0 until its first run is looked at.
    /// </summary>
    public int Number { get; private set; }

    // Kept only while someone looks: what the last run read, to say of a run what it reads anew and what it no longer does.
    private ReactiveSource[]? _lastRead;

    private Effect(Action? run, Func<IDisposable?>? withTeardown, Func<CancellationToken, Task>? async, string? name)
    {
        _run = run;
        _withTeardown = withTeardown;
        _async = async;
        Name = name;
        _dependencies = new DependencyList(this);
        try
        {
            Run();
        }
        catch
        {
            // Never leave a half-built effect subscribed to its sources.
            Dispose();
            throw;
        }
    }

    private readonly DependencyList _dependencies;
    DependencyList IReactiveSubscriber.Dependencies => _dependencies;

    public static Effect Create(Action run) => new(run, null, null, null);

    /// <summary>The same, named — <see cref="Name"/>.</summary>
    public static Effect Create(Action run, string name) => new(run, null, null, name);

    /// <summary>
    /// An effect whose body returns what has to be let go before it runs again, and when the effect is let go of:
    /// a timer it started, a subscription, a file it opened.
    /// </summary>
    public static Effect WithTeardown(Func<IDisposable?> run) => new(null, run, null, null);

    /// <summary>The same, named — <see cref="Name"/>.</summary>
    public static Effect WithTeardown(Func<IDisposable?> run, string name) => new(null, run, null, name);

    /// <summary>
    /// An effect whose body awaits. It depends on what the body reads before its first await. The token is
    /// cancelled when the effect has to run again and when it is let go of. What the body writes is not a reason
    /// for the effect to run again, wherever in the body it is written.
    /// </summary>
    public static Effect Async(Func<CancellationToken, Task> run) => new(null, null, run, null);

    /// <summary>The same, named — <see cref="Name"/>.</summary>
    public static Effect Async(Func<CancellationToken, Task> run, string name) => new(null, null, run, name);

    /// <summary>Re-runs the effect now and re-collects its dependencies.</summary>
    public void Run()
    {
        if (_disposed) return;
        RunningOn = Environment.CurrentManagedThreadId;
        var watching = Rx.OnEffectRun;
        var log = Rx.EffectLog;
        var looked = watching != null || log != null;
        // What it read last time and is not what it was then: known only while that list is still there.
        var changed = looked ? _dependencies.ChangedSince() : [];
        var followed = looked ? _dependencies.ChangedObjects() : [];
        var started = looked ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        // The last run is over before this one's body starts: what it was still doing is told to stop, then what it
        // returned is let go.
        EndLastRun();
        _dependencies.UnsubscribeAll();
        // What was let go of may have let go of this effect.
        if (_disposed)
        {
            RunningOn = 0;
            return;
        }
        var completed = false;
        try
        {
            if (_async == null) Rx.RunWith(this, RunBody);
            else Rx.RunWithContinuation(this, RunBody);
            completed = true;
        }
        finally
        {
            RunningOn = 0;
            // Not while an exception is on its way up: running more effects then could hide it.
            if (completed)
            {
                if (looked)
                {
                    var run = LookedAt(changed, followed, _dependencies.Sources()) with
                    {
                        ElapsedMilliseconds = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                    };
                    if (watching != null) watching(run);
                    if (log != null) Rx.Log(log, Rx.Explain(run));
                }
                Rx.FlushIfLeftBehind(this);
            }
        }
    }

    /// <summary>
    /// The run as it is looked at: which sources changed and what each was and is, the objects that reported a change
    /// through them, and what is read anew and what no longer is.
    /// </summary>
    private EffectRun LookedAt((ReactiveSource Source, int Observed)[] changed, (ReactiveSource? Through, object Object)[] followed, ReactiveSource[] read)
    {
        if (Number == 0) Number = Interlocked.Increment(ref Rx.EffectNumbers);
        var changes = new SourceChange[changed.Length];
        for (var i = 0; i < changed.Length; i++)
        {
            var source = changed[i].Source;
            var (known, before, times) = source.At(changed[i].Observed);
            changes[i] = new SourceChange(source, known, before, source.Held, times);
        }
        // What is read anew and what no longer is, of a run there is a last one that was looked at.
        var last = _lastRead;
        var run = new EffectRun(this, _runs, changed.Select(item => item.Source).ToArray(), read)
        {
            Changes = changes,
            Followed = followed.Select(item => new FollowedChange(item.Through, item.Object)).ToArray(),
            Newly = last == null ? [] : read.Where(source => !last.Contains(source)).ToArray(),
            Dropped = last == null ? [] : last.Where(source => !read.Contains(source)).ToArray(),
        };
        _lastRead = read;
        return run;
    }

    private void RunBody()
    {
        try
        {
            _runs++;
            if (_run != null) _run();
            else if (_withTeardown != null) _teardown = _withTeardown();
            else StartAsync();
        }
        catch (Exception ex)
        {
            Rx.Report(ex);
        }
    }

    private void StartAsync()
    {
        var source = new CancellationTokenSource();
        _tokenSource = source;
        // The body's synchronous part runs here, inside what tracks it. What it does after its first await is its
        // own: nothing here waits for it (nothing may wait on this thread), it is answered for when it is done.
        var task = _async!(source.Token);
        _ = Done(task ?? Task.CompletedTask, source);
    }

    /// <summary>Answers for an asynchronous run when its task is done: an error is reported, a cancellation is not.</summary>
    private async Task Done(Task task, CancellationTokenSource source)
    {
        try
        {
            await task;
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Rx.Report(ex);
        }
        finally
        {
            // The run is done and its token has nobody left to tell. A next run, or the effect going, took it when
            // they came before this: then it is theirs and is not touched here.
            if (Interlocked.CompareExchange(ref _tokenSource, null, source) == source) source.Dispose();
        }
    }

    /// <summary>
    /// Ends what the last run left going: the token of its asynchronous part, then what it returned. Neither is a
    /// reason for the effect to run again, on this thread: an effect is not told to run again by its own doing.
    /// </summary>
    private void EndLastRun()
    {
        var source = Interlocked.Exchange(ref _tokenSource, null);
        if (source != null)
        {
            try { source.Cancel(); }
            finally { source.Dispose(); }
        }
        var teardown = _teardown;
        _teardown = null;
        if (teardown == null) return;
        try { teardown.Dispose(); }
        catch (Exception ex) { Rx.Report(ex); }
    }

    internal void RunIfChanged()
    {
        if (_disposed) return;
        if (_dependencies.HasChanged()) Run();
    }

    public void NotifyChanged() => Rx.Enqueue(this);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Rx.Dequeue(this);
        EndLastRun();
        _dependencies.UnsubscribeAll();
    }
}

/// <summary>
/// A source that made an effect run: what it was when the effect last read it, where that is kept (<see cref="Known"/>:
/// it is kept while someone looks, and only when it changed once since), what it is now, and how many times it changed.
/// </summary>
public sealed record SourceChange(ReactiveSource Source, bool Known, object? Before, object? Now, int Changes);

/// <summary>An object an effect was handed by a source (<see cref="Rx.Follow"/>) that reported a change since the effect last ran.</summary>
public sealed record FollowedChange(ReactiveSource? Through, object Object);

/// <summary>
/// One run of an effect, for <see cref="Rx.OnEffectRun"/>: the effect and which run of it (the run on making it is
/// 1); which of what it read the time before had changed to make it run (none when nothing it read had: its first
/// run, or a run asked for by hand); and what it reads now. An object it follows is in neither list. Of the same,
/// said as <see cref="Rx.Explain"/> says it: <see cref="Changes"/> for <see cref="Changed"/>, <see cref="Followed"/>,
/// and what is read anew and what no longer is.
/// </summary>
public sealed record EffectRun(Effect Effect, int Run, IReadOnlyList<ReactiveSource> Changed, IReadOnlyList<ReactiveSource> Read)
{
    /// <summary>What each of <see cref="Changed"/> was and is, in the same order.</summary>
    public IReadOnlyList<SourceChange> Changes { get; init; } = [];

    /// <summary>The objects read through the sources that reported a change since the last run, with the source each was handed by.</summary>
    public IReadOnlyList<FollowedChange> Followed { get; init; } = [];

    /// <summary>How long the body of this run took, in milliseconds; 0 for a run no one was watching.</summary>
    public double ElapsedMilliseconds { get; init; }

    /// <summary>Read this run and not the one before.</summary>
    public IReadOnlyList<ReactiveSource> Newly { get; init; } = [];

    /// <summary>Read the run before and not this one.</summary>
    public IReadOnlyList<ReactiveSource> Dropped { get; init; } = [];

    public override string ToString() => $"run {Run}: {Changed.Count} changed, {Read.Count} read";
}

/// <summary>Anything a signal/computed can be observed through (signals and computeds).</summary>
public abstract class ReactiveSource
{
    private readonly object _gate = new();
    private List<IReactiveSubscriber>? _subscribers;
    private readonly string _kind;

    protected ReactiveSource() => _kind = GetType().Name;

    /// <param name="kind">What it is, said of it where it has no name: <c>Signal&lt;Int32&gt;</c>.</param>
    protected ReactiveSource(string kind) => _kind = kind;

    /// <summary>
    /// What it is called when a run of an effect is explained (<see cref="Rx.Explain"/>, <see cref="Rx.EffectLog"/>): the
    /// name the generator gave a state or a derived value, or one given here. Null of a source nobody named, which is said
    /// by what it is and a number.
    /// </summary>
    public string? Name { get; set; }

    /// <summary>Increments whenever the value changes.</summary>
    public int Version { get; private set; }

    // Kept only while someone looks (<see cref="Rx.Watching"/>): the value before the last change, and the version it was
    // had then.
    private int _beforeVersion = -1;
    private object? _before;

    /// <summary>
    /// Says of <paramref name="before"/>, the value up to now, before it changes: kept only while someone looks. <c>At</c>
    /// says of a version an effect last observed whether what was kept is what it was then.
    /// </summary>
    protected void Changing(object? before)
    {
        if (!Rx.Watching) return;
        _before = before;
        _beforeVersion = Version;
    }

    internal (bool Known, object? Before, int Changes) At(int observed)
    {
        var changes = Version - observed;
        // What was kept is the value before the last change: the one at the observed version only when that was the one.
        return (changes == 1 && _beforeVersion == observed, _before, changes);
    }

    /// <summary>What it holds now, as an object: of a signal and a computed; null of any other source.</summary>
    internal virtual object? Held => null;

    /// <summary>Its name; or what it is, with a number that tells it from another of its kind.</summary>
    public override string ToString() => Name ?? _kind + "#" + RuntimeHelpers.GetHashCode(this).ToString("x", CultureInfo.InvariantCulture);

    /// <summary>Effects and computeds currently observing this source. A number that only grows points at a leak.</summary>
    public int SubscriberCount
    {
        get
        {
            lock (_gate) return _subscribers?.Count ?? 0;
        }
    }

    public abstract void Refresh();

    /// <summary>Makes the currently running effect or computed depend on this source.</summary>
    public void Track() => Rx.Track(this);

    protected void BumpVersion() => Version++;

    // Writes may come from any thread while the UI thread re-runs effects: the subscriber list is shared.
    internal void Subscribe(IReactiveSubscriber subscriber)
    {
        lock (_gate) (_subscribers ??= new List<IReactiveSubscriber>(4)).Add(subscriber);
    }

    internal void Unsubscribe(IReactiveSubscriber subscriber)
    {
        lock (_gate) _subscribers?.Remove(subscriber);
    }

    protected void NotifySubscribers()
    {
        IReactiveSubscriber[] snapshot;
        lock (_gate)
        {
            if (_subscribers is not { Count: > 0 } subscribers) return;
            snapshot = subscribers.ToArray();
        }
        Rx.Batch(() =>
        {
            // What a change made by an asynchronous effect's own body is worth to that effect: nothing. To everybody
            // else it is a change as any.
            var own = Rx.WritingContinuation;
            foreach (var subscriber in snapshot)
            {
                if (ReferenceEquals(subscriber, own)) continue;
                subscriber.NotifyChanged();
            }
        });
    }
}

internal interface IReactiveSubscriber
{
    DependencyList Dependencies { get; }
    void NotifyChanged();
}

/// <summary>
/// The one thread the effects of a scope bound to it run on, and the way there. The reactive core knows no UI
/// framework and needs none: what gives a component its thread is the control layer, which binds the component's
/// scope to a dispatcher of its own (<c>UiDispatcher</c>, Avalonia's UI thread).
/// </summary>
internal interface IReactiveDispatcher
{
    /// <summary>True when the calling thread is the one the bound effects run on.</summary>
    bool CheckAccess();

    /// <summary>Runs the action on that thread, after what it is doing.</summary>
    void Post(Action action);
}

/// <summary>
/// The sources an effect / computed read during its last run, with the versions it observed; and the objects that
/// report changes it was handed by them (<see cref="Rx.Follow"/>).
/// </summary>
internal sealed class DependencyList
{
    private readonly IReactiveSubscriber _owner;
    private readonly List<(ReactiveSource Source, int Version)> _items = new();

    // Most effects are handed no object that reports changes, so this is made when one is. An entry is made once and
    // used again on every run: attaching is what happens on every run, and it allocates nothing.
    private List<ObjectDependency>? _objects;
    private int _objectCount;

    public DependencyList(IReactiveSubscriber owner) => _owner = owner;

    public void DependOn(ReactiveSource source)
    {
        foreach (var item in _items)
        {
            if (item.Source == source) return;
        }
        _items.Add((source, source.Version));
        source.Subscribe(_owner);
    }

    /// <summary>
    /// Makes the owner run again (compute again) when the object reports a change, any property of it: the object is
    /// a plain object, so there is no telling which of its properties were read. <paramref name="through"/> is the source
    /// that handed it, for what watches a run.
    /// </summary>
    public void DependOn(INotifyPropertyChanged notify, ReactiveSource? through)
    {
        var objects = _objects ??= new List<ObjectDependency>(2);
        for (var i = 0; i < _objectCount; i++)
        {
            if (ReferenceEquals(objects[i].Object, notify)) return;
        }
        if (objects.Count == _objectCount) objects.Add(new ObjectDependency(this));
        objects[_objectCount++].Watch(notify, through);
    }

    public void UnsubscribeAll()
    {
        foreach (var item in _items) item.Source.Unsubscribe(_owner);
        _items.Clear();
        if (_objects == null) return;
        for (var i = 0; i < _objectCount; i++) _objects[i].Unwatch();
        _objectCount = 0;
    }

    /// <summary>True when any observed source really changed (lazily refreshing computeds on the way) or any followed object reported a change.</summary>
    public bool HasChanged()
    {
        foreach (var item in _items)
        {
            item.Source.Refresh();
            if (item.Source.Version != item.Version) return true;
        }
        if (_objects == null) return false;
        for (var i = 0; i < _objectCount; i++)
        {
            if (_objects[i].Changed) return true;
        }
        return false;
    }

    /// <summary>
    /// The sources observed at the last run that are not what they were then, each with the version it was observed at:
    /// for what watches an effect run. Asked before the list is let go, as the last run's versions are.
    /// </summary>
    internal (ReactiveSource Source, int Observed)[] ChangedSince()
    {
        (ReactiveSource, int)[]? changed = null;
        var count = 0;
        for (var i = 0; i < _items.Count; i++)
        {
            var item = _items[i];
            item.Source.Refresh();
            if (item.Source.Version == item.Version) continue;
            changed ??= new (ReactiveSource, int)[_items.Count];
            changed[count++] = (item.Source, item.Version);
        }
        if (changed == null) return [];
        if (count != changed.Length) Array.Resize(ref changed, count);
        return changed;
    }

    /// <summary>The objects the owner was handed that reported a change since it last ran, each with the source that handed it: before they are let go.</summary>
    internal (ReactiveSource? Through, object Object)[] ChangedObjects()
    {
        if (_objects == null) return [];
        (ReactiveSource?, object)[]? changed = null;
        var count = 0;
        for (var i = 0; i < _objectCount; i++)
        {
            var dependency = _objects[i];
            if (!dependency.Changed || dependency.Object == null) continue;
            changed ??= new (ReactiveSource?, object)[_objectCount];
            changed[count++] = (dependency.Through, dependency.Object);
        }
        if (changed == null) return [];
        if (count != changed.Length) Array.Resize(ref changed, count);
        return changed;
    }

    /// <summary>The sources observed at the last run.</summary>
    internal ReactiveSource[] Sources()
    {
        if (_items.Count == 0) return Array.Empty<ReactiveSource>();
        var sources = new ReactiveSource[_items.Count];
        for (var i = 0; i < sources.Length; i++) sources[i] = _items[i].Source;
        return sources;
    }

    /// <summary>
    /// One followed object. It carries its own handler, so that a change reported from another thread while the list
    /// is being rebuilt here touches nothing of the list.
    /// </summary>
    private sealed class ObjectDependency
    {
        private readonly DependencyList _list;
        private readonly PropertyChangedEventHandler _handler;

        public INotifyPropertyChanged? Object { get; private set; }

        /// <summary>The source that handed the object, where one did.</summary>
        public ReactiveSource? Through { get; private set; }

        /// <summary>Set when the object reported a change since it was watched, and cleared when it is watched again.</summary>
        public volatile bool Changed;

        public ObjectDependency(DependencyList list)
        {
            _list = list;
            _handler = Reported;
        }

        public void Watch(INotifyPropertyChanged notify, ReactiveSource? through)
        {
            Object = notify;
            Through = through;
            Changed = false;
            notify.PropertyChanged += _handler;
        }

        public void Unwatch()
        {
            Object?.PropertyChanged -= _handler;
            Object = null;
        }

        private void Reported(object? sender, PropertyChangedEventArgs e)
        {
            // A change made by the owner itself is its own doing: running again for it would only make it over. (For
            // a plain effect that holds for an object, not for a signal: a write there carries a value to compare,
            // which an object's report does not.)
            if (Rx.IsSelf(_list._owner)) return;
            Changed = true;
            _list._owner.NotifyChanged();
        }
    }
}

/// <summary>
/// Reactive scheduling. A signal may be written from any thread. The effects of a scope bound to a dispatcher
/// (a component's: they change its controls) run on that dispatcher's thread only: written from elsewhere, they
/// wait for it. The effects of a plain scope own no controls and run where the write happens, before it returns.
/// </summary>
public static class Rx
{
    [ThreadStatic] private static IReactiveSubscriber? _current;

    /// <summary>
    /// The asynchronous effect whose body's continuation is running: unlike <c>_current</c> it goes with the flow,
    /// to whatever thread (and whatever was started from there) the body goes on to.
    /// </summary>
    private static readonly AsyncLocal<IReactiveSubscriber?> _writer = new();

    // Shared by every thread: the queue is guarded, the nesting state is per thread.
    private static readonly object Gate = new();
    private static readonly List<Effect> Queue = new();

    /// <summary>Under <see cref="Gate"/>: the threads whose flush is going and took an effect. They keep what they took.</summary>
    private static readonly HashSet<int> FlushingThreads = new();

    /// <summary>Under <see cref="Gate"/>: the threads inside a batch, by how deep. What they queue is theirs to run until they are out.</summary>
    private static readonly Dictionary<int, int> Batching = new();
    [ThreadStatic] private static int _batchDepth;
    [ThreadStatic] private static bool _flushing;

    /// <summary>Under <see cref="Gate"/>: the dispatchers asked to run what only their thread may, and not running it yet.</summary>
    private static readonly HashSet<IReactiveDispatcher> Asked = new(ReferenceEqualityComparer.Instance);

    /// <summary>Uncaught exceptions thrown by effects. Defaults to rethrowing.</summary>
    public static Action<Exception>? OnError { get; set; }

    /// <summary>
    /// Called after every run of every effect, on the thread it ran on: which effect and which run of it, which of
    /// what it had read changed to make it run, and what it reads now. Off by default: what it costs is paid when
    /// something looks.
    /// </summary>
    public static Action<EffectRun>? OnEffectRun { get; set; }

    /// <summary>
    /// Where every run of every effect is written, one line each, as <see cref="Explain"/> says it: set it to see why
    /// effects run — the console (<c>Console.Out</c>), a file, the debugger. Null by default: nothing is written, and
    /// nothing is kept to say it with. Written on the thread the effect ran on.
    /// </summary>
    public static TextWriter? EffectLog { get; set; }

    /// <summary>
    /// True while a run of an effect is looked at — <see cref="OnEffectRun"/> or <see cref="EffectLog"/> is set. Only
    /// then is what a run is explained with kept: what a source was before it changed.
    /// </summary>
    internal static bool Watching => OnEffectRun != null || EffectLog != null;

    /// <summary>How many effects have had a run looked at: the last number given to one (<see cref="Effect.Number"/>).</summary>
    internal static int EffectNumbers;

    /// <summary>
    /// One line saying of a run of an effect why it ran: the effect by its name and number, and which run; then what made
    /// it run — the sources that changed, each with what it was and is; the objects that reported a change through what
    /// it read; its first run; or that nothing it read changed and it was asked to run by hand; then what it reads, and
    /// what it reads anew or no longer. A source of the effect's own class is named by its member alone, the effect's
    /// name having said the class.
    /// </summary>
    public static string Explain(EffectRun run)
    {
        var name = run.Effect.Name ?? "effect";
        // The class the effect's name starts with, its dot with it: what the names of that class's sources start with too.
        var dot = name.IndexOf('.');
        var own = dot > 0 ? name.Substring(0, dot + 1) : null;
        string Said(ReactiveSource source)
            => own != null && source.Name is { } named && named.StartsWith(own, StringComparison.Ordinal) ? named.Substring(own.Length) : source.ToString();

        var text = new StringBuilder();
        text.Append(name).Append('#').Append(run.Effect.Number).Append(" run ").Append(run.Run).Append(": ");
        if (run.Run == 1) text.Append("first run");
        else if (run.Changes.Count > 0)
            text.Append("because ").Append(string.Join(", ", run.Changes.Select(change => Said(change.Source) + " " + WasAndIs(change))));
        else if (run.Followed.Count > 0)
            text.Append("because what ").Append(string.Join(", ", run.Followed.Select(followed => followed.Through is { } through ? Said(through) : "it read")))
                .Append(run.Followed.Count == 1 ? " holds reported a change: " : " hold reported changes: ")
                .Append(string.Join(", ", run.Followed.Select(followed => Describe(followed.Object))));
        else text.Append("nothing it read changed: asked to run by hand");
        text.Append(run.Read.Count == 0 ? "; reads nothing" : "; reads " + string.Join(", ", run.Read.Select(Said)));
        if (run.Newly.Count > 0) text.Append(" (newly: ").Append(string.Join(", ", run.Newly.Select(Said))).Append(')');
        if (run.Dropped.Count > 0) text.Append(" (no longer: ").Append(string.Join(", ", run.Dropped.Select(Said))).Append(')');
        return text.ToString();

        // What it was and is where that was kept, and it changed once; else what it is, and how many times it changed.
        static string WasAndIs(SourceChange change)
            => change.Known
                ? Describe(change.Before) + " → " + Describe(change.Now)
                : "now " + Describe(change.Now) + (change.Changes > 1 ? " (changed " + change.Changes + " times)" : "");
    }

    /// <summary>
    /// A value as a line says it: null; a string in quotes, cut at 40 characters; a number, a date, an enum, as it is
    /// written; any other object by its type, by how many it holds where it is a collection, and by a number that
    /// tells it from another like it — a list made anew with the same items is seen to be another list, which is why
    /// an effect ran. No reflection.
    /// </summary>
    public static string Describe(object? value)
    {
        switch (value)
        {
            case null: return "null";
            case string textValue: return textValue.Length <= 40 ? "\"" + textValue + "\"" : "\"" + textValue.Substring(0, 40) + "\"…";
            case Enum:
            case bool:
            case char:
            case byte:
            case sbyte:
            case short:
            case ushort:
            case int:
            case uint:
            case long:
            case ulong:
            case float:
            case double:
            case decimal:
            case DateTime:
            case DateTimeOffset:
            case TimeSpan:
            case Guid:
                return Convert.ToString(value, CultureInfo.InvariantCulture) ?? value.GetType().Name;
        }
        var held = value is ICollection collection ? "(" + collection.Count + ")" : "";
        return value.GetType().Name + held + "#" + RuntimeHelpers.GetHashCode(value).ToString("x", CultureInfo.InvariantCulture);
    }

    /// <summary>Writes the line of a run. What the writer throws is reported, as what an effect throws is.</summary>
    internal static void Log(TextWriter log, string line)
    {
        try
        {
            log.WriteLine(line);
        }
        catch (Exception ex)
        {
            Report(ex);
        }
    }

    internal static void Track(ReactiveSource source) => _current?.Dependencies.DependOn(source);

    /// <summary>What happens to an exception thrown by an effect: <see cref="OnError"/> has it, or it goes up.</summary>
    internal static void Report(Exception ex)
    {
        if (OnError is { } handler) handler(ex);
        else ExceptionDispatchInfo.Capture(ex).Throw();
    }

    /// <summary>
    /// True while the subscriber's own body is running on this thread, or this thread is in the continuation of
    /// its asynchronous body: a change made then is its own.
    /// </summary>
    internal static bool IsSelf(IReactiveSubscriber subscriber)
        => ReferenceEquals(_current, subscriber) || ReferenceEquals(WritingContinuation, subscriber);

    /// <summary>
    /// The asynchronous effect in the continuation of whose body this thread is, when it is not in the body of
    /// another effect or computed: what is changed there is that effect's own doing.
    /// </summary>
    internal static IReactiveSubscriber? WritingContinuation
    {
        get
        {
            var writer = _writer.Value;
            return writer != null && (_current == null || ReferenceEquals(_current, writer)) ? writer : null;
        }
    }

    /// <summary>
    /// Makes the currently running effect or computed depend on an object that reports changes, when the value is
    /// one: it then runs again (computes again) whenever the object reports a change. This is what makes an object
    /// held by a state or handed out by a derived value count however long it stays the same object: a derived value
    /// that is the same object as before is not a change, but a change inside it is.
    /// </summary>
    internal static void Follow(object? value, ReactiveSource through)
    {
        if (_current != null && value is INotifyPropertyChanged notify) _current.Dependencies.DependOn(notify, through);
    }

    internal static void Enqueue(Effect effect)
    {
        bool flush;
        lock (Gate)
        {
            if (effect.Queued) return;
            effect.Queued = true;
            // Queued in a batch: the batch's thread runs it, once the batch is whole. Another thread's flush leaves it.
            effect.BatchedBy = _batchDepth > 0 ? Environment.CurrentManagedThreadId : 0;
            Queue.Add(effect);
            flush = _batchDepth == 0 && !_flushing;
        }
        if (flush) Flush();
    }

    internal static void Dequeue(Effect effect)
    {
        lock (Gate)
        {
            if (!effect.Queued) return;
            effect.Queued = false;
            Queue.Remove(effect);
        }
    }

    /// <summary>Groups mutations so affected effects run once, after the batch completes.</summary>
    public static void Batch(Action action)
    {
        var thread = Environment.CurrentManagedThreadId;
        lock (Gate) Batching[thread] = _batchDepth + 1;
        _batchDepth++;
        try
        {
            action();
        }
        finally
        {
            _batchDepth--;
            // Out of every batch: what was queued is anyone's now that this thread's flush (below, or the one going) takes it.
            lock (Gate)
            {
                if (_batchDepth == 0) Batching.Remove(thread);
                else Batching[thread] = _batchDepth;
            }
            if (_batchDepth == 0 && !_flushing) Flush();
        }
    }

    /// <summary>Reads signals without registering them as dependencies of the running effect.</summary>
    public static T Untracked<T>(Func<T> func)
    {
        var previous = _current;
        _current = null;
        try { return func(); }
        finally { _current = previous; }
    }

    public static void Untracked(Action action)
    {
        var previous = _current;
        _current = null;
        try { action(); }
        finally { _current = previous; }
    }

    internal static void RunWith(IReactiveSubscriber subscriber, Action body)
    {
        var previous = _current;
        _current = subscriber;
        try { body(); }
        finally { _current = previous; }
    }

    /// <summary>
    /// The same, for the body of an asynchronous effect: what the body does after its first await runs outside the
    /// body (<c>_current</c> is nothing there, so nothing it reads is a dependency), and is the effect's own doing
    /// wherever it runs.
    /// </summary>
    internal static void RunWithContinuation(IReactiveSubscriber subscriber, Action body)
    {
        var previous = _current;
        _current = subscriber;
        var previousWriter = _writer.Value;
        _writer.Value = subscriber;
        try { body(); }
        finally
        {
            _current = previous;
            _writer.Value = previousWriter;
        }
    }

    /// <summary>
    /// Runs the queued effects until there is nothing left it may run (a dispatcher is asked to run what only its
    /// thread may). One effect that throws does not keep the rest of its round from running, nor leave them queued:
    /// all of them run, then the first error is raised.
    /// An effect is this flush's from the moment it takes the effect until it has nothing left to run: no other
    /// thread runs the effect in between, so what it has to say is said here, where it was queued.
    /// </summary>
    private static void Flush()
    {
        _flushing = true;
        Exception? first = null;
        try
        {
            var guard = 0;
            while (true)
            {
                var batch = TakeBatch(out var ask);
                if (ask != null) AskToFlush(ask);
                if (batch.Length == 0) break;
                if (++guard > 10_000)
                {
                    lock (Gate)
                    {
                        foreach (var effect in Queue) effect.Queued = false;
                        Queue.Clear();
                    }
                    first = new InvalidOperationException("[Arazor] Infinite reactive loop detected (an effect keeps invalidating itself).");
                    break;
                }
                foreach (var effect in batch)
                {
                    if (effect.IsDisposed) continue;
                    try
                    {
                        effect.RunIfChanged();
                    }
                    catch (Exception ex)
                    {
                        first ??= ex;
                    }
                }
            }
        }
        finally
        {
            _flushing = false;
            // However the flush ended it is done: what it took is anyone's again when queued. (Its last look at
            // the queue let go already; this is for an end in between.)
            lock (Gate) LetGo();
        }
        if (first is not null) ExceptionDispatchInfo.Capture(first).Throw();
    }

    /// <summary>Under <see cref="Gate"/>: this thread's flush is done, and what it took is anyone's again when queued.</summary>
    private static void LetGo() => FlushingThreads.Remove(Environment.CurrentManagedThreadId);

    /// <summary>
    /// Takes the effects queued for this thread to run, in order. The effects bound to a dispatcher wait for its
    /// thread when this is not it, an effect that is running on another thread is left to it, and so is one that
    /// another thread's flush took and is not done with. What is taken is this flush's from then, until a look
    /// here finds nothing for it: it lets go in that same look, so that an effect queued after it is found free.
    /// What is left bound to another thread is that thread's dispatcher's to run: it comes back in
    /// <paramref name="ask"/>, each dispatcher once until it picks that up.
    /// </summary>
    private static Effect[] TakeBatch(out List<IReactiveDispatcher>? ask)
    {
        ask = null;
        lock (Gate)
        {
            if (Queue.Count == 0)
            {
                LetGo();
                return Array.Empty<Effect>();
            }

            var thread = Environment.CurrentManagedThreadId;
            var count = 0;
            foreach (var effect in Queue)
            {
                if (MayRunHere(effect, thread)) count++;
            }

            if (count == Queue.Count)
            {
                var all = Queue.ToArray();
                Queue.Clear();
                foreach (var effect in all)
                {
                    effect.Queued = false;
                    effect.FlushOwner = thread;
                }
                FlushingThreads.Add(thread);
                return all;
            }

            var mine = new List<Effect>(count);
            for (var i = Queue.Count - 1; i >= 0; i--) // from the end: removal keeps the lower indices
            {
                var effect = Queue[i];
                if (!MayRunHere(effect, thread)) continue;
                effect.Queued = false;
                effect.FlushOwner = thread;
                mine.Add(effect);
                Queue.RemoveAt(i);
            }
            mine.Reverse();
            if (mine.Count == 0) LetGo();
            else FlushingThreads.Add(thread);

            foreach (var effect in Queue)
            {
                if (effect.BoundTo is { } dispatcher && !dispatcher.CheckAccess() && Asked.Add(dispatcher))
                    (ask ??= new List<IReactiveDispatcher>()).Add(dispatcher);
            }
            return mine.Count == 0 ? Array.Empty<Effect>() : mine.ToArray();
        }
    }

    private static bool MayRunHere(Effect effect, int thread)
    {
        // The effects bound to a dispatcher are its thread's alone.
        if (effect.BoundTo is { } dispatcher && !dispatcher.CheckAccess()) return false;
        // Between two of its runs an effect is queued and runs nowhere: it is its flush's thread's all the same.
        if (effect.FlushOwner != thread && FlushingThreads.Contains(effect.FlushOwner)) return false;
        // Queued in a batch of another thread that goes on still: it runs when that batch is whole, there.
        if (effect.BatchedBy != 0 && effect.BatchedBy != thread && Batching.ContainsKey(effect.BatchedBy)) return false;
        return effect.RunningOn == 0 || effect.RunningOn == thread;
    }

    /// <summary>Runs once on the thread of each what other threads queued for it (once at a time).</summary>
    private static void AskToFlush(List<IReactiveDispatcher> dispatchers)
    {
        foreach (var dispatcher in dispatchers)
        {
            dispatcher.Post(() =>
            {
                lock (Gate) Asked.Remove(dispatcher);
                Flush();
            });
        }
    }

    /// <summary>
    /// Another thread may have queued an effect while its (first) run was still going: nothing else would
    /// pick it up afterwards, so its own thread runs it as soon as it is done.
    /// </summary>
    internal static void FlushIfLeftBehind(Effect effect)
    {
        lock (Gate)
        {
            if (!effect.Queued || _batchDepth != 0 || _flushing) return;
        }
        Flush();
    }
}

/// <summary>
/// Owns effects, child scopes and slots. Disposing a scope disposes everything created inside it.
/// Also carries the deferred-initialisation queue used by slots (content is placed first, nested blocks start after).
/// The control layer adds what it is to a slot (<c>OwnerSlot</c>, in Slots.cs); what the reactive core keeps of a
/// scope is its effects and the thread they run on.
/// </summary>
public sealed partial class ReactiveScope : IDisposable
{
    private readonly ReactiveScope? _parent;
    private readonly List<IDisposable> _owned = new();
    private List<Action>? _pending;
    private IReactiveDispatcher? _dispatcher;
    private CancellationTokenSource? _cancellation;

    public bool IsDisposed { get; private set; }

    /// <summary>
    /// Cancelled when the scope is released (a component's when it is let go of, a row's when it leaves its list).
    /// Hand it to what must not outlive the scope. Nothing is done with it by the scope itself.
    /// </summary>
    public CancellationToken CancellationToken
        => IsDisposed ? new CancellationToken(canceled: true) : (_cancellation ??= new CancellationTokenSource()).Token;

    /// <summary>Cancels <see cref="CancellationToken"/> if anybody was given one. Does nothing more: the scope is not released by it.</summary>
    internal void Cancel() => _cancellation?.Cancel();

    /// <summary>
    /// The thread the effects of this scope run on: the one it is bound to (<see cref="BindTo"/>), else that of the
    /// scope above it. A component binds its scope, for its effects change its controls. Null for a plain scope.
    /// </summary>
    internal IReactiveDispatcher? Dispatcher => _dispatcher ?? _parent?.Dispatcher;

    /// <summary>Makes this scope and every scope below it run their effects on the dispatcher's thread only.</summary>
    internal void BindTo(IReactiveDispatcher dispatcher) => _dispatcher = dispatcher;

    public ReactiveScope() : this(null)
    {
    }

    private ReactiveScope(ReactiveScope? parent)
    {
        _parent = parent;
        parent?._owned.Add(this);
    }

    public ReactiveScope CreateChild() => new(this);

    /// <summary>Creates an effect owned by this scope (runs immediately).</summary>
    public Effect Effect(Action run) => Add(global::Arazor.Runtime.Effect.Create(run));

    /// <summary>The same, named (<see cref="Effect.Name"/>): said of a run of it where effects are explained.</summary>
    public Effect Effect(Action run, string name) => Add(global::Arazor.Runtime.Effect.Create(run, name));

    /// <summary>Creates an effect owned by this scope that returns what has to be let go before it runs again (runs immediately).</summary>
    public Effect EffectWithTeardown(Func<IDisposable?> run) => Add(global::Arazor.Runtime.Effect.WithTeardown(run));

    /// <summary>The same, named (<see cref="Effect.Name"/>).</summary>
    public Effect EffectWithTeardown(Func<IDisposable?> run, string name) => Add(global::Arazor.Runtime.Effect.WithTeardown(run, name));

    /// <summary>Creates an asynchronous effect owned by this scope: it starts now, and again when what it read before its first await changes.</summary>
    public Effect AsyncEffect(Func<CancellationToken, Task> run) => Add(global::Arazor.Runtime.Effect.Async(run));

    /// <summary>The same, named (<see cref="Effect.Name"/>).</summary>
    public Effect AsyncEffect(Func<CancellationToken, Task> run, string name) => Add(global::Arazor.Runtime.Effect.Async(run, name));

    /// <summary>The same, for a body that takes no token.</summary>
    public Effect AsyncEffect(Func<Task> run) => Add(global::Arazor.Runtime.Effect.Async(_ => run()));

    /// <summary>The same, named (<see cref="Effect.Name"/>).</summary>
    public Effect AsyncEffect(Func<Task> run, string name) => Add(global::Arazor.Runtime.Effect.Async(_ => run(), name));

    public T Add<T>(T disposable) where T : IDisposable
    {
        if (disposable is Effect effect)
        {
            effect.Scope = this;
            effect.BoundTo = Dispatcher;
        }
        if (IsDisposed) disposable.Dispose();
        else _owned.Add(disposable);
        return disposable;
    }

    /// <summary>Registers an already created disposable (e.g. a lazily built computed) with this scope.</summary>
    public T Own<T>(T disposable) where T : IDisposable => Add(disposable);

    /// <summary>
    /// Takes a disposable out again that has been disposed by hand already, because its time was up before the
    /// scope's: a row that left its list. Left in, it would be kept (with what it refers to) until the scope goes.
    /// </summary>
    internal void Forget(IDisposable disposable) => _owned.Remove(disposable);

    internal void Defer(Action action)
    {
        if (IsDisposed) return;
        (_pending ??= new List<Action>()).Add(action);
    }

    /// <summary>Runs deferred slot initialisations (including ones queued while running).</summary>
    public void RunPending()
    {
        if (IsDisposed) return;
        while (_pending is { Count: > 0 })
        {
            var list = _pending;
            _pending = null;
            foreach (var action in list) action();
        }
    }

    public void Dispose()
    {
        if (IsDisposed) return;
        IsDisposed = true;
        _pending = null;
        // What was handed the token is told first: it may still be using what the owned dispose below.
        var cancellation = _cancellation;
        _cancellation = null;
        if (cancellation != null)
        {
            try { cancellation.Cancel(); }
            finally { cancellation.Dispose(); }
        }
        for (var i = _owned.Count - 1; i >= 0; i--) _owned[i].Dispose();
        _owned.Clear();
        _parent?._owned.Remove(this);
    }
}

internal sealed class ActionDisposable : IDisposable
{
    private Action? _action;

    public ActionDisposable(Action action) => _action = action;

    public void Dispose()
    {
        var action = _action;
        _action = null;
        action?.Invoke();
    }
}
