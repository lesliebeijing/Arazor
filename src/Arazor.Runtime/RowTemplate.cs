using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace Arazor.Runtime;

/// <summary>
/// The template of one row of an items control (<c>@template</c>), and the rows made from it. Avalonia asks for
/// a row when its item comes into view and lets go of the container when the item leaves view or the list: a row
/// is made anew every time and released as soon as it is not shown, with its effects, its slots and the
/// subscription to its item. A list of any length has rows for what is in view only, and a row that is gone
/// takes nothing with it that stays behind.
/// A row with a key (<c>@key</c> on the root of a row) that goes out of view while its item is still in the list is
/// kept: the same key with an equal item gives that row back when it comes into view again, with its controls, its
/// effects and what it showed. A row whose item left the list, and every row without a key, is released as before.
/// </summary>
public sealed class RowTemplate<TItem> : IDataTemplate, IDisposable
{
    /// <summary>Builds the root control of one row: the same shape as a row of a <c>@foreach</c>.</summary>
    public delegate Control BuildRow(ReactiveScope scope, Signal<int> itemVersion, TItem item);

    private sealed class Row : IDisposable
    {
        public readonly RowTemplate<TItem> Owner;
        public ReactiveScope Scope = null!;
        public Control Root = null!;
        public readonly ItemListener Listener = new();
        public bool Live = true;
        public TItem Item = default!;

        /// <summary>What <c>@key</c> said for the item of the row; null when the row has no key (or the key was null).</summary>
        public object? Key;

        /// <summary>When the row was last kept out of view: the lower it is, the sooner it is let go when there is a cap.</summary>
        public long KeptOrder;

        public Row(RowTemplate<TItem> owner) => Owner = owner;

        /// <summary>
        /// Called when the row joins a visual tree: from there its container can be found, and with it the row
        /// when Avalonia clears the container.
        /// </summary>
        public void Joined(object? sender, VisualTreeAttachmentEventArgs e)
        {
            Root.AttachedToVisualTree -= Joined;
            Owner.Placed(this);
        }

        public void Dispose()
        {
            if (!Live) return;
            Live = false;
            Listener.Unwatch(); // items usually outlive the rows that showed them
            if (Root is { } root)
            {
                root.AttachedToVisualTree -= Joined; // a row that never joined a tree is not to come back for it
                ArazorDisposal.DisposeTree(root);
            }
            Scope.Dispose();
        }
    }

    private readonly ItemsControl _control;
    private readonly ReactiveScope _owner;
    private readonly BuildRow _build;
    private readonly Func<TItem, object?>? _key;
    private readonly INotifyCollectionChanged? _items;

    // The rows that are alive, by the control Avalonia clears when the row goes: its container once that is
    // known, and until then the root of the row itself.
    private readonly Dictionary<Control, Row> _rows = new();

    // The keyed rows that are not shown now, by their key: they come back when an equal item with that key does.
    private readonly Dictionary<object, Row> _kept = new();

    // The keys of the items that are in the list now: a keyed row whose item is gone is not to be kept.
    private readonly HashSet<object> _present = new();

    /// <summary>How many rows have controls right now: what is in view, as a rule.</summary>
    public int LiveRows => _rows.Count;

    /// <summary>How many keyed rows are kept out of view: what can come back without being built anew.</summary>
    public int KeptRows => _kept.Count;

    private long _keptClock;

    private RowTemplate(ItemsControl control, ReactiveScope owner, BuildRow build, Func<TItem, object?>? key)
    {
        _control = control;
        _owner = owner;
        _build = build;
        _key = key;
        if (key != null && control.Items is INotifyCollectionChanged items)
        {
            _items = items;
            items.CollectionChanged += ItemsChanged;
            Remember();
        }
    }

    /// <summary>
    /// Makes the template of the rows of an items control and gives it to the control. The source is passed for
    /// its type only: it names the type of an item, and is not read.
    /// </summary>
    public static RowTemplate<TItem> Create(ReactiveScope owner, ItemsControl control, Func<IEnumerable<TItem>> source, BuildRow build, Func<TItem, object?>? key = null)
    {
        _ = source;
        var template = new RowTemplate<TItem>(control, owner, build, key);
        owner.Own(template); // goes with the component, and takes the rows that are alive then
        control.ContainerClearing += template.Cleared;
        control.ItemTemplate = template;
        return template;
    }

    /// <summary>
    /// The same, with a template the view was given (<see cref="Template{TItem}"/>, written by whoever uses the component) that
    /// the rows follow: <paramref name="template"/> is read in an effect, and where it changes the rows are made anew from the
    /// one given now, and those of the one before are let go of. Where none is given, a row shows nothing.
    /// </summary>
    public static void Follow(ReactiveScope owner, ItemsControl control, Func<IEnumerable<TItem>> source, Func<Template<TItem>?> template)
    {
        _ = source;
        owner.EffectWithTeardown(() =>
        {
            var row = new RowTemplate<TItem>(control, owner, template() is { } given ? new BuildRow(given.Invoke) : (_, _, _) => new TextBlock(), null);
            control.ContainerClearing += row.Cleared;
            control.ItemTemplate = row;
            return row; // let go of, rows first, when this runs again or goes
        }, "rows");
    }

    public bool Match(object? data) => data is TItem;

    /// <summary>The keys of the items in the list now: what a kept row, and what goes out of view, is kept by.</summary>
    private void Remember()
    {
        _present.Clear();
        foreach (var item in _control.Items)
        {
            if (item is TItem typed && _key!(typed) is { } key) _present.Add(key);
        }
    }

    private void ItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        Remember();
        // A kept row whose item is no longer in the list is gone for good. A row in view is cleared by Avalonia in
        // the layout pass that follows; it finds its key gone from _present then.
        List<object>? gone = null;
        foreach (var key in _kept.Keys)
        {
            if (!_present.Contains(key)) (gone ??= new List<object>()).Add(key);
        }
        if (gone == null) return;
        foreach (var key in gone)
        {
            if (_kept.Remove(key, out var row)) row.Dispose();
        }
    }

    public Control? Build(object? param)
    {
        if (param is not TItem item) return null;
        var key = _key?.Invoke(item);
        if (key != null && _kept.Remove(key, out var kept))
        {
            if (kept.Live && EqualityComparer<TItem>.Default.Equals(kept.Item, item))
            {
                // The row that was away for the same item: its controls, its effects and its state are still there.
                // Its root is put into the container the panel now shows it in, and found there again by Placed.
                if (!ReferenceEquals(kept.Item, item))
                {
                    kept.Listener.Unwatch();
                    kept.Listener.Watch(item);
                    kept.Item = item;
                }
                kept.Root.AttachedToVisualTree += kept.Joined;
                _rows.Add(kept.Root, kept);
                return kept.Root;
            }
            kept.Dispose(); // the same key, another item: that row was not for this one
        }
        var row = new Row(this) { Scope = _owner.CreateChild(), Item = item, Key = key };
        try
        {
            row.Root = _build(row.Scope, row.Listener.Version, item);
            row.Scope.RunPending();
        }
        catch (Exception error)
        {
            // A half-built row must not survive: its effects would stay subscribed to the item and the state.
            row.Dispose();
            if (Rx.OnError is not { } onError) throw;
            onError(error);
            return new TextBlock { Text = "[Arazor] A row of " + _control.GetType().Name + " could not be built: " + error.Message, TextWrapping = TextWrapping.Wrap };
        }

        row.Listener.Watch(item);
        _rows.Add(row.Root, row);
        row.Root.AttachedToVisualTree += row.Joined;
        return row.Root;
    }

    /// <summary>
    /// The container of a row: the ancestor of its root whose parent is the panel that holds the containers of
    /// the control (a ListBoxItem in a ListBox). At the time the row is cleared it cannot be found any more:
    /// Avalonia has taken the row out of the container before it says so.
    /// </summary>
    private void Placed(Row row)
    {
        if (!row.Live) return;
        Control? container = null;
        for (var current = (Control?)row.Root; current != null; current = current.GetVisualParent() as Control)
        {
            if (current.GetVisualParent() is Panel panel && ReferenceEquals(panel.TemplatedParent, _control))
            {
                container = current;
                break;
            }
        }
        if (container == null || ReferenceEquals(container, row.Root)) return;
        _rows.Remove(row.Root, out _);
        if (_rows.Remove(container, out var earlier)) earlier.Dispose(); // a container shows one row at a time
        _rows.Add(container, row);
    }

    private void Cleared(object? sender, ContainerClearingEventArgs e)
    {
        if (!_rows.Remove(e.Container, out var row)) return;
        if (row.Key is { } key && _present.Contains(key))
        {
            if (_kept.TryGetValue(key, out var earlier) && !ReferenceEquals(earlier, row)) earlier.Dispose();
            Keep(key, row);
            return;
        }
        row.Dispose();
    }

    /// <summary>
    /// Keeps a keyed row that left the view. With <see cref="ArazorRuntime.MaxKeptRowsProperty"/> set on the
    /// control, only that many of the most recently left rows stay; the oldest is let go, controls and all.
    /// </summary>
    private void Keep(object key, Row row)
    {
        _kept[key] = row;
        row.KeptOrder = ++_keptClock;
        var max = ArazorRuntime.GetMaxKeptRows(_control);
        while (max > 0 && _kept.Count > max)
        {
            object? oldestKey = null;
            var oldest = long.MaxValue;
            foreach (var kept in _kept)
            {
                if (kept.Value.KeptOrder >= oldest) continue;
                oldest = kept.Value.KeptOrder;
                oldestKey = kept.Key;
            }
            if (oldestKey == null || !_kept.Remove(oldestKey, out var gone)) break;
            gone.Dispose();
        }
    }

    public void Dispose()
    {
        _control.ContainerClearing -= Cleared;
        if (_items != null) _items.CollectionChanged -= ItemsChanged;
        foreach (var row in _rows.Values) row.Dispose();
        _rows.Clear();
        foreach (var row in _kept.Values) row.Dispose();
        _kept.Clear();
    }
}
