using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;

namespace Arazor.Runtime;

/// <summary>
/// A list whose reads (Count, indexer, enumeration) register a dependency on the running
/// effect / derived value, and which notifies on structural changes and on item property changes.
/// </summary>
public class ReactiveList<T> : IList<T>, IReadOnlyList<T>, INotifyCollectionChanged, INotifyPropertyChanged
{
    private readonly List<T> _items;
    private readonly Signal<int> _version = new(0);
    private readonly HashSet<INotifyPropertyChanged> _observed = new(ReferenceEqualityComparer.Instance);

    public ReactiveList() => _items = new List<T>();

    public ReactiveList(IEnumerable<T> items)
    {
        _items = new List<T>(items);
        SyncObserved();
    }

    public event NotifyCollectionChangedEventHandler? CollectionChanged;
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Number of changes applied so far (structural or item property changes).</summary>
    public int Version => _version.Peek();

    public int Count
    {
        get { _version.Track(); return _items.Count; }
    }

    public T this[int index]
    {
        get { _version.Track(); return _items[index]; }
        set
        {
            var old = _items[index];
            _items[index] = value;
            SyncObserved();
            OnChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Replace, value, old, index));
        }
    }

    bool ICollection<T>.IsReadOnly => false;

    public void Add(T item)
    {
        _items.Add(item);
        SyncObserved();
        OnChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, item, _items.Count - 1));
    }

    public void Insert(int index, T item)
    {
        _items.Insert(index, item);
        SyncObserved();
        OnChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, item, index));
    }

    public bool Remove(T item)
    {
        var index = _items.IndexOf(item);
        if (index < 0) return false;
        RemoveAt(index);
        return true;
    }

    public void RemoveAt(int index)
    {
        var item = _items[index];
        _items.RemoveAt(index);
        SyncObserved();
        OnChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Remove, item, index));
    }

    /// <summary>
    /// Moves an item as a single change. Unlike RemoveAt + Insert it never removes the item, so rows keyed by it
    /// (a @foreach with @key) keep their controls and are only re-positioned.
    /// </summary>
    public void Move(int oldIndex, int newIndex)
    {
        var item = _items[oldIndex];
        _items.RemoveAt(oldIndex);
        _items.Insert(newIndex, item);
        OnChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Move, item, newIndex, oldIndex));
    }

    public void Clear()
    {
        _items.Clear();
        SyncObserved();
        OnChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }

    public T Find(Predicate<T> match)
    {
        _version.Track();
        return _items.Find(match)!;
    }

    public int IndexOf(T item)
    {
        _version.Track();
        return _items.IndexOf(item);
    }

    public bool Contains(T item) => IndexOf(item) >= 0;

    public void CopyTo(T[] array, int arrayIndex)
    {
        _version.Track();
        _items.CopyTo(array, arrayIndex);
    }

    public IEnumerator<T> GetEnumerator()
    {
        _version.Track();
        return _items.GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    private void OnChanged(NotifyCollectionChangedEventArgs args)
    {
        CollectionChanged?.Invoke(this, args);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Count"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        _version.Set(_version.Peek() + 1);
    }

    private void OnItemChanged(object? sender, PropertyChangedEventArgs e)
    {
        _version.Set(_version.Peek() + 1);
    }

    private void SyncObserved()
    {
        var current = new HashSet<INotifyPropertyChanged>(ReferenceEqualityComparer.Instance);
        foreach (var item in _items)
        {
            if (item is INotifyPropertyChanged notify && current.Add(notify) && _observed.Add(notify))
            {
                notify.PropertyChanged += OnItemChanged;
            }
        }
        foreach (var stale in _observed)
        {
            if (!current.Contains(stale)) stale.PropertyChanged -= OnItemChanged;
        }
        _observed.IntersectWith(current);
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
