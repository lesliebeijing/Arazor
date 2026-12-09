using System;
using System.Collections.Generic;

namespace Arazor.Runtime;

/// <summary>
/// A reactive value that effects and <c>[Derived]</c> computations can depend on.
/// Zero reflection and NativeAOT friendly. Single-threaded by design: use from the UI thread.
/// </summary>
public sealed class Signal<T> : ReactiveSource
{
    private T _value;

    public Signal(T initial) => _value = initial;

    /// <summary>Current value. Reading it inside an effect or computed registers a dependency.</summary>
    public T Value
    {
        get { Rx.Track(this); return _value; }
        set => Set(value);
    }

    /// <summary>Current value without registering a dependency.</summary>
    public T Peek() => _value;

    public void Set(T value)
    {
        if (EqualityComparer<T>.Default.Equals(_value, value)) return;
        _value = value;
        BumpVersion();
        NotifySubscribers();
    }

    public override void Refresh()
    {
    }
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

    public Computed(Func<T> fn)
    {
        _fn = fn;
        _dependencies = new DependencyList(this);
    }

    private readonly DependencyList _dependencies;
    DependencyList IReactiveSubscriber.Dependencies => _dependencies;

    public T Value
    {
        get { Refresh(); Rx.Track(this); return _value; }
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
        _disposed = true;
        _dirty = true;
        _dependencies.UnsubscribeAll();
    }

    public override void Refresh()
    {
        if (!_dirty) return;
        if (_computing) throw new InvalidOperationException("[Arazor] Circular dependency detected in a [Derived] value.");

        if (_disposed)
        {
            // No owner to notify any more: recompute on demand without subscribing to anything.
            var fresh = _fn();
            if (!EqualityComparer<T>.Default.Equals(_value, fresh)) BumpVersion();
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

    public void NotifyChanged()
    {
        if (_dirty) return;
        _dirty = true;
        NotifySubscribers();
    }
}

/// <summary>Side effect that re-runs whenever any signal it read during the last run changes.</summary>
public sealed class Effect : IReactiveSubscriber, IDisposable
{
    private readonly Action _run;
    private bool _disposed;
    internal bool Queued;

    public bool IsDisposed => _disposed;

    private Effect(Action run)
    {
        _run = run;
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

    public static Effect Create(Action run) => new(run);

    /// <summary>Re-runs the effect now and re-collects its dependencies.</summary>
    public void Run()
    {
        if (_disposed) return;
        _dependencies.UnsubscribeAll();
        Rx.RunWith(this, () =>
        {
            try
            {
                _run();
            }
            catch (Exception ex)
            {
                if (Rx.OnError is { } handler) handler(ex);
                else throw;
            }
        });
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
        _dependencies.UnsubscribeAll();
    }
}

/// <summary>Anything a signal/computed can be observed through (signals and computeds).</summary>
public abstract class ReactiveSource
{
    private List<IReactiveSubscriber>? _subscribers;

    /// <summary>Increments whenever the value changes.</summary>
    public int Version { get; private set; }

    /// <summary>Effects and computeds currently observing this source. A number that only grows points at a leak.</summary>
    public int SubscriberCount => _subscribers?.Count ?? 0;

    public abstract void Refresh();

    /// <summary>Makes the currently running effect or computed depend on this source.</summary>
    public void Track() => Rx.Track(this);

    protected void BumpVersion() => Version++;

    internal void Subscribe(IReactiveSubscriber subscriber) => (_subscribers ??= new List<IReactiveSubscriber>(4)).Add(subscriber);

    internal void Unsubscribe(IReactiveSubscriber subscriber) => _subscribers?.Remove(subscriber);

    protected void NotifySubscribers()
    {
        if (_subscribers is not { Count: > 0 } subscribers) return;
        Rx.Batch(() =>
        {
            var snapshot = subscribers.ToArray();
            foreach (var subscriber in snapshot) subscriber.NotifyChanged();
        });
    }
}

internal interface IReactiveSubscriber
{
    DependencyList Dependencies { get; }
    void NotifyChanged();
}

/// <summary>The sources an effect / computed read during its last run, with the versions it observed.</summary>
internal sealed class DependencyList
{
    private readonly IReactiveSubscriber _owner;
    private readonly List<(ReactiveSource Source, int Version)> _items = new();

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

    public void UnsubscribeAll()
    {
        foreach (var item in _items) item.Source.Unsubscribe(_owner);
        _items.Clear();
    }

    /// <summary>True when any observed source really changed (lazily refreshing computeds on the way).</summary>
    public bool HasChanged()
    {
        foreach (var item in _items)
        {
            item.Source.Refresh();
            if (item.Source.Version != item.Version) return true;
        }
        return false;
    }
}

/// <summary>Reactive scheduling primitives.</summary>
public static class Rx
{
    [ThreadStatic] private static IReactiveSubscriber? _current;
    private static readonly List<Effect> Queue = new();
    private static int _batchDepth;
    private static bool _flushing;

    /// <summary>Uncaught exceptions thrown by effects. Defaults to rethrowing.</summary>
    public static Action<Exception>? OnError { get; set; }

    internal static void Track(ReactiveSource source) => _current?.Dependencies.DependOn(source);

    internal static void Enqueue(Effect effect)
    {
        if (effect.Queued) return;
        effect.Queued = true;
        Queue.Add(effect);
        if (_batchDepth == 0 && !_flushing) Flush();
    }

    internal static void Dequeue(Effect effect)
    {
        if (!effect.Queued) return;
        effect.Queued = false;
        Queue.Remove(effect);
    }

    /// <summary>Groups mutations so affected effects run once, after the batch completes.</summary>
    public static void Batch(Action action)
    {
        _batchDepth++;
        try
        {
            action();
        }
        finally
        {
            _batchDepth--;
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

    private static void Flush()
    {
        _flushing = true;
        try
        {
            var guard = 0;
            while (Queue.Count > 0)
            {
                if (++guard > 10_000)
                {
                    foreach (var effect in Queue) effect.Queued = false;
                    Queue.Clear();
                    throw new InvalidOperationException("[Arazor] Infinite reactive loop detected (an effect keeps invalidating itself).");
                }
                var batch = Queue.ToArray();
                Queue.Clear();
                foreach (var effect in batch)
                {
                    effect.Queued = false;
                    if (!effect.IsDisposed) effect.RunIfChanged();
                }
            }
        }
        finally
        {
            _flushing = false;
        }
    }
}

/// <summary>
/// Owns effects, child scopes and slots. Disposing a scope disposes everything created inside it.
/// Also carries the deferred-initialisation queue used by slots (content is placed first, nested blocks start after).
/// </summary>
public sealed class ReactiveScope : IDisposable
{
    private readonly ReactiveScope? _parent;
    private readonly List<IDisposable> _owned = new();
    private List<Action>? _pending;

    public bool IsDisposed { get; private set; }

    /// <summary>The slot (row / branch) this scope renders content for, if any.</summary>
    public Slot? OwnerSlot { get; }

    public ReactiveScope() : this(null, null)
    {
    }

    private ReactiveScope(ReactiveScope? parent, Slot? ownerSlot)
    {
        _parent = parent;
        OwnerSlot = ownerSlot;
        parent?._owned.Add(this);
    }

    public ReactiveScope CreateChild() => new(this, null);

    internal ReactiveScope CreateChild(Slot owner) => new(this, owner);

    /// <summary>Creates an effect owned by this scope (runs immediately).</summary>
    public Effect Effect(Action run) => Add(global::Arazor.Runtime.Effect.Create(run));

    public T Add<T>(T disposable) where T : IDisposable
    {
        if (IsDisposed) disposable.Dispose();
        else _owned.Add(disposable);
        return disposable;
    }

    /// <summary>Registers an already created disposable (e.g. a lazily built computed) with this scope.</summary>
    public T Own<T>(T disposable) where T : IDisposable => Add(disposable);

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
