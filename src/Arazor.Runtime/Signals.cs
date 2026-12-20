using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.ExceptionServices;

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

    public Signal(T initial) => _value = initial;

    /// <summary>
    /// Current value. Reading it inside an effect or computed registers a dependency: on the signal, and on the object
    /// it holds when that reports changes (<see cref="Rx.Follow"/>).
    /// </summary>
    public T Value
    {
        get { Rx.Track(this); if (Followed<T>.Maybe) Rx.Follow(_value); return _value; }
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
    private readonly object _gate = new();

    public Computed(Func<T> fn)
    {
        _fn = fn;
        _dependencies = new DependencyList(this);
    }

    private readonly DependencyList _dependencies;
    DependencyList IReactiveSubscriber.Dependencies => _dependencies;

    /// <summary>
    /// Current value. Reading it inside an effect or computed registers a dependency: on this value, and on the object
    /// it is when that reports changes (<see cref="Rx.Follow"/>).
    /// </summary>
    public T Value
    {
        get { Refresh(); Rx.Track(this); if (Followed<T>.Maybe) Rx.Follow(_value); return _value; }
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
        lock (_gate)
        {
            if (_dirty) return;
            _dirty = true;
        }
        NotifySubscribers();
    }
}

/// <summary>Side effect that re-runs whenever any signal it read during the last run changes.</summary>
public sealed class Effect : IReactiveSubscriber, IDisposable
{
    private readonly Action _run;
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
    /// Where the effect runs when its scope is bound to a dispatcher: the effects below a component change its
    /// controls, so they run on that dispatcher's thread only. Null for the effect of a plain scope, which owns
    /// no controls and runs where it is queued.
    /// </summary>
    internal IReactiveDispatcher? BoundTo;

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
        RunningOn = Environment.CurrentManagedThreadId;
        _dependencies.UnsubscribeAll();
        var completed = false;
        try
        {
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
            completed = true;
        }
        finally
        {
            RunningOn = 0;
            // Not while an exception is on its way up: running more effects then could hide it.
            if (completed) Rx.FlushIfLeftBehind(this);
        }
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
    private readonly object _gate = new();
    private List<IReactiveSubscriber>? _subscribers;

    /// <summary>Increments whenever the value changes.</summary>
    public int Version { get; private set; }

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
            foreach (var subscriber in snapshot) subscriber.NotifyChanged();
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
    /// a plain object, so there is no telling which of its properties were read.
    /// </summary>
    public void DependOn(INotifyPropertyChanged notify)
    {
        var objects = _objects ??= new List<ObjectDependency>(2);
        for (var i = 0; i < _objectCount; i++)
        {
            if (ReferenceEquals(objects[i].Object, notify)) return;
        }
        if (objects.Count == _objectCount) objects.Add(new ObjectDependency(this));
        objects[_objectCount++].Watch(notify);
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
    /// One followed object. It carries its own handler, so that a change reported from another thread while the list
    /// is being rebuilt here touches nothing of the list.
    /// </summary>
    private sealed class ObjectDependency
    {
        private readonly DependencyList _list;
        private readonly PropertyChangedEventHandler _handler;

        public INotifyPropertyChanged? Object { get; private set; }

        /// <summary>Set when the object reported a change since it was watched, and cleared when it is watched again.</summary>
        public volatile bool Changed;

        public ObjectDependency(DependencyList list)
        {
            _list = list;
            _handler = Reported;
        }

        public void Watch(INotifyPropertyChanged notify)
        {
            Object = notify;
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
            // A change made while the owner itself is running is its own doing: running again for it would only make
            // it over. (A signal that is written to during the run does make it run again: a write there carries a
            // value to compare, which an object's report does not.)
            if (Rx.IsRunning(_list._owner)) return;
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

    // Shared by every thread: the queue is guarded, the nesting state is per thread.
    private static readonly object Gate = new();
    private static readonly List<Effect> Queue = new();

    /// <summary>Under <see cref="Gate"/>: the threads whose flush is going and took an effect. They keep what they took.</summary>
    private static readonly HashSet<int> FlushingThreads = new();
    [ThreadStatic] private static int _batchDepth;
    [ThreadStatic] private static bool _flushing;

    /// <summary>Under <see cref="Gate"/>: the dispatchers asked to run what only their thread may, and not running it yet.</summary>
    private static readonly HashSet<IReactiveDispatcher> Asked = new(ReferenceEqualityComparer.Instance);

    /// <summary>Uncaught exceptions thrown by effects. Defaults to rethrowing.</summary>
    public static Action<Exception>? OnError { get; set; }

    internal static void Track(ReactiveSource source) => _current?.Dependencies.DependOn(source);

    /// <summary>
    /// Makes the currently running effect or computed depend on an object that reports changes, when the value is
    /// one: it then runs again (computes again) whenever the object reports a change. This is what makes an object
    /// held by a state or handed out by a derived value count however long it stays the same object: a derived value
    /// that is the same object as before is not a change, but a change inside it is.
    /// </summary>
    internal static void Follow(object? value)
    {
        if (_current != null && value is INotifyPropertyChanged notify) _current.Dependencies.DependOn(notify);
    }

    /// <summary>True while the subscriber's own body is running, on this thread: a change made then is its own.</summary>
    internal static bool IsRunning(IReactiveSubscriber subscriber) => ReferenceEquals(_current, subscriber);

    internal static void Enqueue(Effect effect)
    {
        bool flush;
        lock (Gate)
        {
            if (effect.Queued) return;
            effect.Queued = true;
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

    public bool IsDisposed { get; private set; }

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
