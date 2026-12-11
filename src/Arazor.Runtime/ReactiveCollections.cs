using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;

namespace Arazor.Runtime;

/// <summary>
/// A list whose reads (Count, indexer, enumeration) register a dependency on the running
/// effect / derived value, and which notifies on structural changes and on item property changes.
/// It may be changed from another thread than the one showing it (one writer at a time): whatever
/// is read is consistent, and the rows of a <c>@foreach</c> over it follow on the UI thread.
/// It is also the <see cref="IList"/> of System.Collections, which is what an ItemsControl takes as a source
/// that notifies: such a control (<c>ItemsSource</c> with <c>@template</c>) follows the list itself, so the
/// list has to be changed on the UI thread for it.
/// </summary>
public class ReactiveList<T> : IList<T>, IReadOnlyList<T>, IList, INotifyCollectionChanged, INotifyPropertyChanged
{
    // Only objects can report a change: a struct in the list is a copy, nobody can reach it to change it.
    private static readonly bool ItemsNotify = typeof(T).IsClass && typeof(INotifyPropertyChanged).IsAssignableFrom(typeof(T));

    private readonly object _gate = new();
    private readonly List<T> _items;
    private readonly Signal<int> _version = new(0);
    private readonly Signal<int> _structure = new(0);

    // The item objects the list listens to, each with how many times it is in the list (it may be in twice).
    private readonly Dictionary<INotifyPropertyChanged, int> _observed = new(ReferenceEqualityComparer.Instance);

    public ReactiveList() => _items = new List<T>();

    public ReactiveList(IEnumerable<T> items)
    {
        _items = new List<T>(items);
        foreach (var item in _items) Observe(item);
    }

    public event NotifyCollectionChangedEventHandler? CollectionChanged;
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Number of changes applied so far (structural or item property changes).</summary>
    public int Version => _version.Peek();

    /// <summary>
    /// Changed by structural changes only, not by item property changes (the rows of a <c>@foreach</c>
    /// each follow their own item). Reading it registers a dependency.
    /// </summary>
    internal Signal<int> StructureVersion => _structure;

    /// <summary>A copy of the items, consistent even while another thread changes the list.</summary>
    internal List<T> Snapshot()
    {
        lock (_gate) return new List<T>(_items); // copies the array in one go
    }

    public int Count
    {
        get { _version.Track(); lock (_gate) return _items.Count; }
    }

    public T this[int index]
    {
        get { _version.Track(); lock (_gate) return _items[index]; }
        set
        {
            T old;
            lock (_gate)
            {
                old = _items[index];
                _items[index] = value;
                Unobserve(old);
                Observe(value);
            }
            OnChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Replace, value, old, index));
        }
    }

    bool ICollection<T>.IsReadOnly => false;

    public void Add(T item)
    {
        int index;
        lock (_gate)
        {
            index = _items.Count;
            _items.Add(item);
            Observe(item);
        }
        OnChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, item, index));
    }

    public void Insert(int index, T item)
    {
        lock (_gate)
        {
            _items.Insert(index, item);
            Observe(item);
        }
        OnChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, item, index));
    }

    public bool Remove(T item)
    {
        int index;
        lock (_gate) index = _items.IndexOf(item);
        if (index < 0) return false;
        RemoveAt(index);
        return true;
    }

    public void RemoveAt(int index)
    {
        T item;
        lock (_gate)
        {
            item = _items[index];
            _items.RemoveAt(index);
            Unobserve(item);
        }
        OnChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Remove, item, index));
    }

    /// <summary>
    /// Moves an item as a single change. Unlike RemoveAt + Insert it never removes the item, so rows keyed by it
    /// (a @foreach with @key) keep their controls and are only re-positioned.
    /// </summary>
    public void Move(int oldIndex, int newIndex)
    {
        T item;
        lock (_gate)
        {
            item = _items[oldIndex];
            _items.RemoveAt(oldIndex);
            _items.Insert(newIndex, item);
        }
        OnChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Move, item, newIndex, oldIndex));
    }

    public void Clear()
    {
        lock (_gate)
        {
            _items.Clear();
            foreach (var notify in _observed.Keys) notify.PropertyChanged -= OnItemChanged;
            _observed.Clear();
        }
        OnChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }

    public T Find(Predicate<T> match)
    {
        _version.Track();
        lock (_gate) return _items.Find(match)!;
    }

    public int IndexOf(T item)
    {
        _version.Track();
        lock (_gate) return _items.IndexOf(item);
    }

    public bool Contains(T item) => IndexOf(item) >= 0;

    public void CopyTo(T[] array, int arrayIndex)
    {
        _version.Track();
        lock (_gate) _items.CopyTo(array, arrayIndex);
    }

    /// <summary>
    /// Enumerates a copy, so that the list may change while it is enumerated (from this or another thread).
    /// </summary>
    public IEnumerator<T> GetEnumerator()
    {
        _version.Track();
        return Snapshot().GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    // System.Collections.IList, through the strongly typed members above. An ItemsControl insists on it for a
    // source that notifies, and reads through it on the UI thread.

    bool ICollection.IsSynchronized => false;

    object ICollection.SyncRoot => _gate;

    bool IList.IsFixedSize => false;

    bool IList.IsReadOnly => false;

    object? IList.this[int index]
    {
        get => this[index];
        set => this[index] = (T)value!;
    }

    int IList.Add(object? value)
    {
        var item = (T)value!;
        int index;
        lock (_gate) index = _items.Count;
        Add(item);
        return index;
    }

    bool IList.Contains(object? value) => value is T item && Contains(item);

    int IList.IndexOf(object? value) => value is T item ? IndexOf(item) : -1;

    void IList.Insert(int index, object? value) => Insert(index, (T)value!);

    void IList.Remove(object? value)
    {
        if (value is T item) Remove(item);
    }

    void IList.RemoveAt(int index) => RemoveAt(index);

    void ICollection.CopyTo(Array array, int index) => ((ICollection)Snapshot().ToArray()).CopyTo(array, index);

    private void OnChanged(NotifyCollectionChangedEventArgs args)
    {
        CollectionChanged?.Invoke(this, args);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Count"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        _structure.Set(_structure.Peek() + 1);
        _version.Set(_version.Peek() + 1);
    }

    private void OnItemChanged(object? sender, PropertyChangedEventArgs e) => _version.Set(_version.Peek() + 1);

    private void Observe(T item)
    {
        if (!ItemsNotify || item is not INotifyPropertyChanged notify) return;
        _observed.TryGetValue(notify, out var times);
        _observed[notify] = times + 1;
        if (times == 0) notify.PropertyChanged += OnItemChanged;
    }

    private void Unobserve(T item)
    {
        if (!ItemsNotify || item is not INotifyPropertyChanged notify) return;
        if (!_observed.TryGetValue(notify, out var times)) return;
        if (times > 1)
        {
            _observed[notify] = times - 1;
        }
        else
        {
            notify.PropertyChanged -= OnItemChanged;
            _observed.Remove(notify);
        }
    }
}

/// <summary>Minimal INotifyPropertyChanged base class (no reflection, NativeAOT friendly).</summary>
public abstract class ReactiveObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    protected bool Set<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Raise(name!);
        return true;
    }
}
