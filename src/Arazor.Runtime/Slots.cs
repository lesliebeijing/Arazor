using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using Avalonia.Controls;

namespace Arazor.Runtime;

/// <summary>
/// One entry in the ordered child sequence of a container: either a static control
/// (bound after creation) or a dynamic block (slot).
/// </summary>
public sealed class ChildNode
{
    public Control? Control;
    public Slot? Slot;
    public ChildNode? Prev;
    public ChildNode? Next;

    public Control? First => Control ?? Slot?.First;

    public void Bind(Control control) => Control = control;
}

/// <summary>Abstracts the physical collection dynamic content is placed into.</summary>
public abstract class ChildList
{
    public abstract int Count { get; }
    public abstract Control? At(int index);
    public abstract void Insert(int index, Control control);
    public abstract void RemoveAt(int index);
    public abstract int IndexOf(Control control);

    public void Add(Control control) => Insert(Count, control);

    public static ChildList Of(Panel panel) => new PanelChildList(panel);
    public static ChildList OfContent(ContentControl control) => new ContentChildList(control);
    public static ChildList OfChild(Decorator decorator) => new DecoratorChildList(decorator);
    public static ChildList OfItems(IList items) => new ItemChildList(items);

    /// <summary>Adapter for a single-content property that is not Child / Content (for example Popup.Child).</summary>
    public static ChildList OfProperty(Control owner, Func<Control, Control?> get, Action<Control, Control?> set) => new PropertyChildList(owner, get, set);

    private sealed class PanelChildList(Panel panel) : ChildList
    {
        public override int Count => panel.Children.Count;
        public override Control? At(int index) => index >= 0 && index < panel.Children.Count ? panel.Children[index] : null;
        public override void Insert(int index, Control control) => panel.Children.Insert(index, control);
        public override void RemoveAt(int index) => panel.Children.RemoveAt(index);
        public override int IndexOf(Control control) => panel.Children.IndexOf(control);
    }

    private sealed class ContentChildList(ContentControl control) : ChildList
    {
        private Control? Current => control.Content as Control;
        public override int Count => Current != null ? 1 : 0;
        public override Control? At(int index) => index == 0 ? Current : null;
        public override void Insert(int index, Control value) => control.Content = value;
        public override void RemoveAt(int index) => control.Content = null;
        public override int IndexOf(Control value) => ReferenceEquals(Current, value) ? 0 : -1;
    }

    private sealed class DecoratorChildList(Decorator decorator) : ChildList
    {
        private Control? Current => decorator.Child as Control;
        public override int Count => Current != null ? 1 : 0;
        public override Control? At(int index) => index == 0 ? Current : null;
        public override void Insert(int index, Control value) => decorator.Child = value;
        public override void RemoveAt(int index) => decorator.Child = null;
        public override int IndexOf(Control value) => ReferenceEquals(Current, value) ? 0 : -1;
    }

    private sealed class PropertyChildList(Control owner, Func<Control, Control?> get, Action<Control, Control?> set) : ChildList
    {
        private Control? Current => get(owner);
        public override int Count => Current != null ? 1 : 0;
        public override Control? At(int index) => index == 0 ? Current : null;
        public override void Insert(int index, Control value) => set(owner, value);
        public override void RemoveAt(int index) => set(owner, null);
        public override int IndexOf(Control value) => ReferenceEquals(Current, value) ? 0 : -1;
    }

    private sealed class ItemChildList(IList items) : ChildList
    {
        public override int Count => items.Count;
        public override Control? At(int index) => index >= 0 && index < items.Count ? items[index] as Control : null;
        public override void Insert(int index, Control control) => items.Insert(index, control);
        public override void RemoveAt(int index) => items.RemoveAt(index);
        public override int IndexOf(Control control)
        {
            for (var i = 0; i < items.Count; i++)
            {
                if (ReferenceEquals(items[i], control)) return i;
            }
            return -1;
        }
    }
}

/// <summary>
/// Base class of dynamic blocks. A slot owns a contiguous run of controls in a <see cref="ChildList"/>;
/// the run starts at <see cref="First"/> and ends right before the first control that follows the
/// slot in document order (computed from the Prev/Next node links, so nested blocks stay consistent).
/// </summary>
public abstract class Slot : IDisposable
{
    internal ChildList List = null!;
    internal ChildNode Node = null!;
    internal Slot? Owner;
    internal ReactiveScope Scope = null!;

    /// <summary>First control of this slot's content (null while empty).</summary>
    public Control? First { get; internal set; }

    protected Slot(ReactiveScope scope, ChildList list, ChildNode node)
    {
        Scope = scope;
        List = list;
        Node = node;
        Owner = scope.OwnerSlot;
        node.Slot = this;
        scope.Add(this);
        scope.Defer(Initialize);
    }

    protected Slot(ReactiveScope scope, ChildList list, Slot owner)
    {
        Scope = scope;
        List = list;
        Node = new ChildNode { Slot = this };
        Owner = owner;
        scope.Add(this);
    }

    /// <summary>Called once the surrounding content has been placed into the tree.</summary>
    protected abstract void Initialize();

    /// <summary>First control following this slot's content in document order (null = end of list).</summary>
    internal Control? Successor()
    {
        var current = this;
        var node = Node.Next;
        while (true)
        {
            for (; node != null; node = node.Next)
            {
                if (node.Control != null) return node.Control;
                if (node.Slot is { First: not null } slot) return slot.First;
            }
            if (current.Owner == null) return null;
            current = current.Owner;
            node = current.Node.Next;
        }
    }

    /// <summary>Index at which this slot's content starts.</summary>
    protected int IndexBefore()
    {
        var current = this;
        var node = Node.Prev;
        while (true)
        {
            for (; node != null; node = node.Prev)
            {
                if (node.Control != null) return List.IndexOf(node.Control) + 1;
                if (node.Slot is { First: not null } previous)
                {
                    var next = previous.Successor();
                    return next == null ? List.Count : List.IndexOf(next);
                }
            }
            if (current.Owner == null) return 0;
            current = current.Owner;
            node = current.Node.Prev;
        }
    }

    protected void Insert(int index, IReadOnlyList<Control> controls)
    {
        for (var i = 0; i < controls.Count; i++) List.Insert(index + i, controls[i]);
    }

    /// <summary>Removes the slot's controls from the list and returns them (not disposed).</summary>
    internal Control[] Detach()
    {
        var first = First;
        if (first == null) return Array.Empty<Control>();
        First = null;
        var from = List.IndexOf(first);
        if (from < 0) return Array.Empty<Control>();
        var successor = Successor();
        var to = successor == null ? List.Count : List.IndexOf(successor);
        if (to < from) to = from;
        var result = new Control[to - from];
        for (var i = 0; i < result.Length; i++)
        {
            result[i] = List.At(from) ?? throw new InvalidOperationException("[Arazor] Slot range is inconsistent; a control was removed externally.");
            List.RemoveAt(from);
        }
        return result;
    }

    /// <summary>Removes the slot's content and disposes everything inside it.</summary>
    internal void Remove()
    {
        foreach (var control in Detach()) ArazorDisposal.DisposeTree(control);
    }

    public virtual void Dispose() => Remove();
}

/// <summary><c>@if / else if / else</c>: renders exactly one branch, rebuilt only when the active branch changes.</summary>
public sealed class IfSlot : Slot
{
    public readonly struct Branch
    {
        public readonly Func<bool>? When;
        public readonly Func<ReactiveScope, Control[]> Build;

        public Branch(Func<bool>? when, Func<ReactiveScope, Control[]> build)
        {
            When = when;
            Build = build;
        }
    }

    private readonly Branch[] _branches;
    private ReactiveScope? _branchScope;
    private int _active = -1;

    public IfSlot(ReactiveScope scope, ChildList list, ChildNode node, params Branch[] branches)
        : base(scope, list, node)
    {
        _branches = branches;
    }

    protected override void Initialize() => Scope.Effect(Update);

    private void Update()
    {
        var next = -1;
        for (var i = 0; i < _branches.Length; i++)
        {
            var when = _branches[i].When;
            if (when == null || when())
            {
                next = i;
                break;
            }
        }
        if (next == _active) return;

        Rx.Untracked(() =>
        {
            Remove();
            _branchScope?.Dispose();
            _branchScope = null;
            _active = next;
            if (next < 0) return;

            var scope = Scope.CreateChild(this);
            _branchScope = scope;
            var controls = _branches[next].Build(scope);
            Insert(IndexBefore(), controls);
            if (controls.Length > 0) First = controls[0];
            scope.RunPending();
        });
    }

    public override void Dispose()
    {
        base.Dispose();
        _branchScope?.Dispose();
        _branchScope = null;
        _active = -1;
    }
}

/// <summary>
/// <c>@foreach</c>: keyed row reconciliation. Rows keep their controls when the collection changes;
/// rows are moved/removed/created in place and their effects are disposed with them.
/// </summary>
public sealed class ForEachSlot<T> : Slot
{
    public delegate Control[] BuildRow(ReactiveScope scope, Signal<int> itemVersion, T item);

    private sealed class Row : Slot
    {
        public T Item = default!;
        public object? Key;
        public Control[] Roots = Array.Empty<Control>();
        public ReactiveScope Inner = null!;
        public readonly Signal<int> Version = new(0);

        public Row(ForEachSlot<T> owner) : base(owner.Scope, owner.List, owner)
        {
        }

        protected override void Initialize()
        {
        }
    }

    private readonly Func<IEnumerable<T>> _items;
    private readonly BuildRow _build;
    private readonly Func<T, object?>? _key;
    private readonly Signal<int> _version = new(0);
    private readonly List<Row> _rows = new();
    private readonly HashSet<INotifyCollectionChanged> _watchedCollections = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<INotifyPropertyChanged> _watchedItems = new(ReferenceEqualityComparer.Instance);

    public ForEachSlot(ReactiveScope scope, ChildList list, ChildNode node, Func<IEnumerable<T>> items, BuildRow build, Func<T, object?>? key)
        : base(scope, list, node)
    {
        _items = items;
        _build = build;
        _key = key;
    }

    protected override void Initialize()
    {
        Scope.Add(new ActionDisposable(UnwatchAll));
        Scope.Effect(Update);
    }

    private void Update()
    {
        _ = _version.Value;
        IEnumerable<T> source = _items();
        var list = source.ToList();
        Rx.Untracked(() => Apply(list));
        Watch(source, list);
    }

    private void Apply(List<T> list)
    {
        var old = _rows.ToArray();
        var reused = new HashSet<Row>();
        var result = new Row?[list.Count];

        if (_key != null)
        {
            var byKey = new Dictionary<object, Row>();
            foreach (var row in old)
            {
                if (row.Key != null && !byKey.ContainsKey(row.Key)) byKey.Add(row.Key, row);
            }
            for (var i = 0; i < list.Count; i++)
            {
                var key = _key(list[i]);
                if (key != null && byKey.TryGetValue(key, out var row) && !reused.Contains(row) &&
                    EqualityComparer<T>.Default.Equals(row.Item, list[i]))
                {
                    result[i] = row;
                    reused.Add(row);
                }
            }
        }
        else
        {
            for (var i = 0; i < list.Count && i < old.Length; i++)
            {
                if (EqualityComparer<T>.Default.Equals(old[i].Item, list[i]))
                {
                    result[i] = old[i];
                    reused.Add(old[i]);
                }
            }
        }

        foreach (var row in old)
        {
            if (reused.Contains(row)) continue;
            row.Remove();
            row.Inner.Dispose();
        }

        for (var i = 0; i < list.Count; i++)
        {
            if (result[i] != null) continue;
            var row = new Row(this) { Item = list[i], Key = _key?.Invoke(list[i]) };
            row.Inner = Scope.CreateChild(row);
            row.Roots = _build(row.Inner, row.Version, row.Item);
            result[i] = row;
        }

        Place(result);

        _rows.Clear();
        foreach (var row in result)
        {
            if (row != null) _rows.Add(row);
        }
        First = _rows.Select(row => row.First).FirstOrDefault(first => first != null);

        foreach (var row in _rows) row.Inner.RunPending();
        foreach (var row in _rows) row.Version.Set(row.Version.Peek() + 1);
    }

    private void Place(Row?[] result)
    {
        var ordered = result.Where(row => row != null).Cast<Row>().ToArray();
        var placed = ordered.Where(row => row.First != null).ToArray();

        var inOrder = true;
        for (var i = 1; i < placed.Length; i++)
        {
            if (List.IndexOf(placed[i - 1].First!) > List.IndexOf(placed[i].First!))
            {
                inOrder = false;
                break;
            }
        }

        if (!inOrder)
        {
            var slices = new Dictionary<Row, Control[]>();
            foreach (var row in placed) slices[row] = row.Detach();
            var cursor = IndexBefore();
            foreach (var row in ordered)
            {
                var controls = slices.TryGetValue(row, out var slice) ? slice : row.Roots;
                if (controls.Length == 0) continue;
                Insert(cursor, controls);
                row.First = controls[0];
                cursor += controls.Length;
            }
        }
        else
        {
            Row? anchor = null;
            var anchorEnd = -1;
            foreach (var row in ordered)
            {
                if (row.First != null)
                {
                    anchor = row;
                    anchorEnd = List.IndexOf(row.First) + RangeLength(row);
                }
                else if (row.Roots.Length > 0)
                {
                    var index = anchor == null ? IndexBefore() : anchorEnd;
                    Insert(index, row.Roots);
                    row.First = row.Roots[0];
                    anchor = row;
                    anchorEnd = index + row.Roots.Length;
                }
            }
        }

        for (var i = 0; i < ordered.Length; i++)
        {
            ordered[i].Node.Prev = i == 0 ? Node.Prev : ordered[i - 1].Node;
            ordered[i].Node.Next = i == ordered.Length - 1 ? Node.Next : ordered[i + 1].Node;
        }
    }

    private int RangeLength(Row row)
    {
        var start = List.IndexOf(row.First!);
        var successor = row.Successor();
        return (successor == null ? List.Count : List.IndexOf(successor)) - start;
    }

    private void Watch(IEnumerable<T> source, List<T> list)
    {
        if (source is ReactiveList<T>) return; // already tracks structural + item changes itself

        if (source is INotifyCollectionChanged collection && _watchedCollections.Add(collection))
        {
            collection.CollectionChanged += OnExternalChange;
        }

        var items = new HashSet<INotifyPropertyChanged>(ReferenceEqualityComparer.Instance);
        foreach (var item in list)
        {
            if (item is INotifyPropertyChanged notify) items.Add(notify);
        }
        foreach (var stale in _watchedItems)
        {
            if (!items.Contains(stale)) stale.PropertyChanged -= OnExternalChange;
        }
        _watchedItems.IntersectWith(items);
        foreach (var item in items)
        {
            if (_watchedItems.Add(item)) item.PropertyChanged += OnExternalChange;
        }
    }

    private void OnExternalChange(object? sender, EventArgs e) => _version.Set(_version.Peek() + 1);

    private void UnwatchAll()
    {
        foreach (var collection in _watchedCollections) collection.CollectionChanged -= OnExternalChange;
        foreach (var item in _watchedItems) item.PropertyChanged -= OnExternalChange;
        _watchedCollections.Clear();
        _watchedItems.Clear();
    }
}

public static class Slots
{
    public static ForEachSlot<T> ForEach<T>(
        ReactiveScope scope,
        ChildList list,
        ChildNode node,
        Func<IEnumerable<T>> items,
        ForEachSlot<T>.BuildRow build,
        Func<T, object?>? key)
        => new ForEachSlot<T>(scope, list, node, items, build, key);
}
