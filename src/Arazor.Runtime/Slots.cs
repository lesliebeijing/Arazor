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
/// What slots need of a scope, the slot layer's part of the class. The reactive core (Signals.cs) keeps a scope to
/// its effects and the thread they run on, and knows no slot.
/// </summary>
public sealed partial class ReactiveScope
{
    /// <summary>The slot (row / branch) this scope renders content for, if any.</summary>
    public Slot? OwnerSlot { get; private set; }

    /// <summary>Makes a scope for the content of a slot: a branch of an <see cref="IfSlot"/>, a row of a <see cref="ForEachSlot{T}"/>.</summary>
    internal ReactiveScope CreateChild(Slot owner) => new(this) { OwnerSlot = owner };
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

    // A block (@if / @foreach) that is directly inside the content of this slot. The content of such a block comes
    // before the roots the slot placed itself when the block is its first unit.
    private protected ChildNode? _unit;

    // True while the content of the slot is in the list. The controls of content that was taken out, or that
    // is built but not put in yet, still exist: until it is back in, the slot shows nothing as far as others see.
    internal bool _inList;

    /// <summary>
    /// First control of this slot's content in the list (null while it shows nothing). Derived from the content,
    /// so that it stays right when a block inside adds or removes content in front of the first root.
    /// </summary>
    public abstract Control? First { get; }

    protected Slot(ReactiveScope scope, ChildList list, ChildNode node)
    {
        Scope = scope;
        List = list;
        Node = node;
        Owner = scope.OwnerSlot;
        node.Slot = this;
        // A block is a unit of the content of its owner only when both place their controls in the same
        // ChildList. A block inside a normal container (for example a StackPanel) has a node in the
        // container's list, while its owner is the enclosing branch/row; their lists are different.
        if (Owner != null && ReferenceEquals(Owner.List, List)) Owner._unit = node;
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

    /// <summary>
    /// The first control of content whose units are chained through <see cref="ChildNode"/>: controls and nested
    /// blocks, of which only some may show something right now.
    /// </summary>
    protected Control? FirstOf(Control? firstRoot)
    {
        var node = _unit;
        if (node == null) return firstRoot;
        while (node.Prev != null) node = node.Prev;
        for (; node != null; node = node.Next)
        {
            if (node.Control != null) return node.Control;
            if (node.Slot is { } block && block.First is { } first) return first;
        }
        return null;
    }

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
            // Only direct units share a ChildList with their owner. A block inside a normal container must
            // stay inside its own list; walking into the owner would use a control from a different list.
            if (current.Owner == null || !ReferenceEquals(current.Owner.List, current.List)) return null;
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
            // See Successor: crossing into an owner with a different ChildList would compute an index for
            // the wrong list. In that case this slot is at the start of its own list.
            if (current.Owner == null || !ReferenceEquals(current.Owner.List, current.List)) return 0;
            current = current.Owner;
            node = current.Node.Prev;
        }
    }

    protected void Insert(int index, IReadOnlyList<Control> controls)
    {
        var end = index == List.Count; // appended: nothing after them moves
        for (var i = 0; i < controls.Count; i++)
        {
            if (end) List.Add(controls[i]);
            else List.Insert(index + i, controls[i]);
        }
    }

    /// <summary>Removes the slot's controls from the list and returns them (not disposed).</summary>
    internal Control[] Detach()
    {
        var first = First;
        if (first == null) return Array.Empty<Control>();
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
        _inList = false;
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
    private Control? _firstRoot;
    private int _active = -1;

    /// <summary>
    /// First control of the active branch: the content of a block at its start, or else its first root.
    /// Null from the moment the branch is taken out until the next one is in the list.
    /// </summary>
    public override Control? First => _active < 0 ? null : FirstOf(_firstRoot);

    public IfSlot(ReactiveScope scope, ChildList list, ChildNode node, params Branch[] branches)
        : base(scope, list, node)
    {
        _branches = branches;
    }

    protected override void Initialize() => Scope.Effect(Update, "@if");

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
            _unit = null; // the next branch has blocks of its own, if any
            _active = -1;
            _firstRoot = null;
            if (next < 0) return;

            var scope = Scope.CreateChild(this);
            _branchScope = scope;
            var controls = _branches[next].Build(scope);
            Insert(IndexBefore(), controls); // looks at what follows this slot: that must not be the content being placed
            _firstRoot = controls.Length > 0 ? controls[0] : null;
            _active = next;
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
/// rows are moved/removed/created in place and their effects are disposed with them. A row reads its
/// item again only when that item reports a change: a change touches the rows it really concerns.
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

        /// <summary>Makes the row read its item again when the item reports a change.</summary>
        public readonly ItemListener Listener = new();

        /// <summary>Changed when the row has to read its item again.</summary>
        public Signal<int> Version => Listener.Version;

        /// <summary>
        /// First control of the row: the content of a block at its start, or else its first root.
        /// Null until the row is placed and from the moment it is taken out.
        /// </summary>
        public override Control? First => _inList ? FirstOf(Roots.Length > 0 ? Roots[0] : null) : null;

        /// <summary>True while the row has controls in the list (a row may render nothing).</summary>
        public bool Shows => _inList && First != null;

        /// <summary>Where the row's first control is in the list while the rows are placed (-1: not in it).</summary>
        public int At = -1;

        /// <summary>Where the row is among the rows of its loop (see <see cref="_rows"/>).</summary>
        public int Place = -1;

        public Row(ForEachSlot<T> owner) : base(owner.Scope, owner.List, owner)
        {
        }

        protected override void Initialize()
        {
        }

        public void Watch(T item) => Listener.Watch(item);

        public void Unwatch() => Listener.Unwatch();
    }

    private readonly Func<IEnumerable<T>> _items;
    private readonly BuildRow _build;
    private readonly Func<T, object?>? _key;
    private readonly Signal<int> _version = new(0);

    // The rows in the order of the list, next to what is needed to match them against the list again:
    // following every row object for that costs a cache miss per row, this costs a sequential walk.
    private struct Placed
    {
        public Row Row;
        public T Item;
        public object? Key;
        public int Mark; // the change that last found the row in the list
    }

    private Placed[] _rows = Array.Empty<Placed>();
    private int _count;

    /// <summary>First control of the first row that shows something.</summary>
    public override Control? First
    {
        get
        {
            for (var i = 0; i < _count; i++)
            {
                if (_rows[i].Row.First is { } first) return first;
            }
            return null;
        }
    }

    private readonly HashSet<INotifyCollectionChanged> _watchedCollections = new(ReferenceEqualityComparer.Instance);

    // The rows by key, kept from one change to the next, and buffers reused the same way: a change
    // costs what it changes, not what the list holds.
    private readonly Dictionary<object, Row> _byKey = new();
    private Row?[] _result = Array.Empty<Row?>(); // the rows in the order of the list while they are placed
    private readonly Dictionary<Control, Row> _firstOf = new();
    private readonly List<(int At, Row Row)> _placed = new();
    private readonly Dictionary<Row, Control[]> _slices = new();
    private readonly List<Row> _added = new();
    private int _mark; // increased by every change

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
        Scope.Effect(Update, "@foreach");
    }

    private void Update()
    {
        _ = _version.Value;
        IEnumerable<T> source = _items();
        if (source is ReactiveList<T> reactive)
        {
            // The list reports its changes and every row follows its own item, so only the structure of the
            // list matters here. Reading the list itself would make a change of any item reconcile all rows.
            _ = reactive.StructureVersion.Value;
        }
        Rx.Untracked(() => Place(source));
        Watch(source);
    }

    /// <summary>The items as they are right now. Enumerating a source that is not a ReactiveList is what tracks it.</summary>
    private static List<T> Copy(IEnumerable<T> source)
        => source is ReactiveList<T> reactive ? reactive.Snapshot() : source.ToList();

    private bool _placing; // the rows are being brought in line with the source right now
    private bool _changedAgain; // …and the source changed meanwhile: it is done once more, with the newest

    /// <summary>Brings the rows in line with the source – also with what changed in it while that was done.</summary>
    private void Place(IEnumerable<T> source)
    {
        if (_placing)
        {
            // A row that was taken out ran code that changed the source. The call above is still placing
            // rows from its copy of it: once it is done, it starts again from what the source is now.
            _changedAgain = true;
            return;
        }
        _placing = true;
        try
        {
            Apply(Copy(source));
            while (_changedAgain)
            {
                _changedAgain = false;
                Apply(Copy(source));
            }
        }
        finally
        {
            _placing = false;
        }
    }

    private void Apply(List<T> list)
    {
        var result = _result;
        if (result.Length < list.Count) _result = result = new Row?[Math.Max(list.Count, result.Length * 2)]; // room to grow: a list that grows does not reallocate every time
        Array.Clear(result, 0, list.Count);
        var rows = _rows;
        if (rows.Length < list.Count)
        {
            Array.Resize(ref rows, Math.Max(list.Count, rows.Length * 2));
            _rows = rows; // the rows of before are in the new array, and this is the one filled from now on
        }
        var was = _count;
        var mark = ++_mark; // a row found again in the list gets this mark; one with another mark is not in it any more

        if (_key != null)
        {
            for (var i = 0; i < list.Count; i++)
            {
                var item = list[i];
                var key = _key(item);
                if (key == null) continue;

                // The row that was at this place before, if it is the same item: no need to look it up.
                if (i < was && rows[i].Mark != mark && key.Equals(rows[i].Key) && EqualityComparer<T>.Default.Equals(rows[i].Item, item))
                {
                    result[i] = rows[i].Row;
                    rows[i].Mark = mark;
                }
                else if (_byKey.TryGetValue(key, out var row) && Find(row).Mark != mark &&
                         EqualityComparer<T>.Default.Equals(row.Item, item))
                {
                    result[i] = row;
                    Find(row).Mark = mark;
                }
            }
        }
        else
        {
            for (var i = 0; i < list.Count && i < was; i++)
            {
                if (rows[i].Mark != mark && EqualityComparer<T>.Default.Equals(rows[i].Item, list[i]))
                {
                    result[i] = rows[i].Row;
                    rows[i].Mark = mark;
                }
            }
        }

        // The rows that are not in the list any more go. Those that stay must still come in their former
        // order: walking both orders side by side tells whether they do.
        var moved = false;
        var next = 0; // where in the new order the next row that stays is looked for
        for (var i = 0; i < was; i++)
        {
            if (rows[i].Mark == mark)
            {
                while (result[next] == null) next++; // a row that is not built yet
                moved |= !ReferenceEquals(result[next], rows[i].Row);
                next++;
                continue;
            }
            var row = rows[i].Row;
            row.Unwatch();
            Forget(rows[i], mark);
            row.Remove();
            row.Inner.Dispose();
            Scope.Forget(row); // gone for good: the scope is not to keep it
        }

        var added = _added;
        added.Clear(); // the rows whose blocks still have to start
        for (var i = 0; i < list.Count; i++)
        {
            if (result[i] != null) continue;
            var item = list[i];
            var row = new Row(this) { Item = item, Key = _key?.Invoke(item) };
            if (row.Key != null) _byKey.TryAdd(row.Key, row);
            row.Inner = Scope.CreateChild(row);
            row.Roots = _build(row.Inner, row.Version, item);
            row.Watch(item);
            result[i] = row;
            added.Add(row);
        }

        // Where the new order starts to differ from the old one, and how much of its end is the same.
        var count = list.Count;
        var first = 0;
        while (first < count && first < was && ReferenceEquals(rows[first].Row, result[first])) first++;
        if (moved) PutBackInOrder(result, count);
        else PutNewRowsIn(result, count, first, First != null);

        // Rows that kept their neighbours keep their links: only what changed is linked again, plus the
        // first row of the part at the end that is the same as before (its predecessor may be another one).
        var same = 0;
        while (same < count - first && same < was - first && ReferenceEquals(result[count - 1 - same], rows[was - 1 - same].Row)) same++;
        var to = same > 0 ? count - same : count - 1;
        for (var i = Math.Max(0, first - 1); i <= to; i++)
        {
            result[i]!.Node.Prev = i == 0 ? Node.Prev : result[i - 1]!.Node;
            result[i]!.Node.Next = i == count - 1 ? Node.Next : result[i + 1]!.Node;
        }

        // The rows as they are now. Nothing reads the old ones from here on, so they are overwritten in place.
        for (var i = 0; i < count; i++)
        {
            var row = result[i]!;
            ref var placed = ref rows[i];
            if (i >= was || !ReferenceEquals(placed.Row, row))
            {
                placed.Row = row;
                placed.Key = row.Key;
            }
            placed.Item = list[i];
            placed.Mark = mark;
        }
        // The places of the rows that are not in the list any more are not read from here on: cleared, so that
        // nothing keeps those rows until new ones take their places.
        if (was > count)
        {
            Array.Clear(rows, count, was - count);
            Array.Clear(result, count, was - count);
        }
        _count = count;

        // Content was placed first: the dynamic blocks inside the new rows start now.
        foreach (var row in added) row.Inner.RunPending();
    }

    /// <summary>Where a row is in <see cref="_rows"/> (it is set with the row).</summary>
    private ref Placed Find(Row row)
    {
        var place = row.Place;
        if ((uint)place >= (uint)_count || !ReferenceEquals(_rows[place].Row, row)) place = IndexOf(row);
        row.Place = place;
        return ref _rows[place];
    }

    private int IndexOf(Row row)
    {
        for (var i = 0; i < _count; i++)
        {
            if (ReferenceEquals(_rows[i].Row, row)) return i;
        }
        throw new InvalidOperationException("[Arazor] A row that is keyed was not placed by this loop.");
    }

    /// <summary>
    /// A row that is not in the list yet is put in between its neighbours: right before the first control of
    /// the next row that is in it, or – if there is none – where the content of this slot ends. No other row
    /// is touched, and the children of the list are not searched for.
    /// </summary>
    private void PutNewRowsIn(Row?[] ordered, int count, int first, bool hadContent)
    {
        Row? following = null; // the next row that is in the list, once it was looked for
        var followingRow = -1; // …from which row on that lookup is still good (looked for from -1 on)
        var followingAt = -1; // …and where its first control is
        var end = -1; // where the content of this slot ends, once it was looked up
        var endShift = 0; // …when this many controls had been put in
        var shift = 0; // controls put in so far: what comes after them has moved down by as much
        for (var i = first; i < count; i++)
        {
            var row = ordered[i]!;
            if (row._inList) continue; // was in the list before: it stays where it is
            row._inList = true; // in its place now: the blocks inside it may add content to it
            if (row.Roots.Length == 0) continue;

            if (i >= followingRow)
            {
                following = null;
                followingRow = int.MaxValue;
                for (var j = i + 1; j < count; j++)
                {
                    if (!ordered[j]!.Shows) continue;
                    following = ordered[j]!;
                    followingRow = j;
                    followingAt = List.IndexOf(following.First!);
                    break;
                }
            }

            int index;
            if (following != null)
            {
                index = followingAt + shift;
            }
            else if (hadContent)
            {
                if (end < 0)
                {
                    var successor = Successor();
                    end = successor == null ? List.Count : List.IndexOf(successor);
                    endShift = shift;
                }
                index = end + shift - endShift;
            }
            else
            {
                index = IndexBefore(); // nothing of this slot is in the list yet
            }

            Insert(index, row.Roots);
            hadContent = true;
            shift += row.Roots.Length;
        }
    }

    /// <summary>
    /// Rows changed places: those in the list are taken out, from the end of the content, and everything is
    /// put back in order, starting where the content began. The children are looked at once, not searched
    /// for every row.
    /// </summary>
    private void PutBackInOrder(Row?[] ordered, int count)
    {
        // Where the rows that are in the list start, in the order they are in it; and where the content of
        // this slot ends (right before the first control that follows it).
        var firstOf = _firstOf;
        firstOf.Clear();
        for (var i = 0; i < count; i++)
        {
            var row = ordered[i]!;
            row.At = -1;
            if (row.First != null) firstOf[row.First] = row;
        }
        var placed = _placed;
        placed.Clear();
        var successor = Successor();
        var end = List.Count;
        for (var i = 0; i < List.Count; i++)
        {
            var control = List.At(i);
            if (control == null) continue;
            if (ReferenceEquals(control, successor)) end = i;
            if (firstOf.TryGetValue(control!, out var row))
            {
                row.At = i;
                placed.Add((i, row));
            }
        }

        var slices = _slices;
        slices.Clear();
        var cursor = end;
        for (var p = placed.Count - 1; p >= 0; p--)
        {
            var (from, row) = placed[p];
            var slice = new Control[cursor - from];
            for (var j = slice.Length - 1; j >= 0; j--)
            {
                slice[j] = List.At(from + j) ?? throw new InvalidOperationException("[Arazor] Slot range is inconsistent; a control was removed externally.");
                List.RemoveAt(from + j);
            }
            slices[row] = slice;
            cursor = from;
        }

        var index = placed.Count > 0 ? cursor : IndexBefore();
        for (var i = 0; i < count; i++)
        {
            var row = ordered[i]!;
            var controls = slices.TryGetValue(row, out var slice) ? slice : row.Roots;
            if (controls.Length == 0) continue;
            Insert(index, controls);
            index += controls.Length;
        }

        // In their place now: the blocks inside the new rows may add content to them.
        for (var i = 0; i < count; i++) ordered[i]!._inList = true;

        // What was needed to move the rows is not needed any more, and would keep rows that leave later.
        firstOf.Clear();
        placed.Clear();
        slices.Clear();
    }

    /// <summary>Rows are found by their key from one change to the next: a row that goes is forgotten.</summary>
    private void Forget(Placed gone, int mark)
    {
        var key = gone.Key;
        if (key == null || !_byKey.TryGetValue(key, out var indexed) || !ReferenceEquals(indexed, gone.Row)) return;
        _byKey.Remove(key);
        // Keys need not be unique: another row with the same key may still be in the list and takes its place.
        for (var i = 0; i < _count; i++)
        {
            var other = _rows[i];
            if (other.Mark != mark || !key.Equals(other.Key)) continue;
            _byKey[key] = other.Row;
            break;
        }
    }

    /// <summary>Listens to collections that do not notify through a signal of their own.</summary>
    private void Watch(IEnumerable<T> source)
    {
        if (source is ReactiveList<T>) return; // already tracks structural + item changes itself

        if (source is INotifyCollectionChanged collection && _watchedCollections.Add(collection))
        {
            collection.CollectionChanged += OnExternalChange;
        }
    }

    private void OnExternalChange(object? sender, NotifyCollectionChangedEventArgs e) => _version.Set(_version.Peek() + 1);

    private void UnwatchAll()
    {
        foreach (var collection in _watchedCollections) collection.CollectionChanged -= OnExternalChange;
        _watchedCollections.Clear();
    }

    public override void Dispose()
    {
        // Items usually outlive the component that showed them: they must not keep its rows alive.
        for (var i = 0; i < _count; i++) _rows[i].Row.Unwatch();
        base.Dispose();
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
