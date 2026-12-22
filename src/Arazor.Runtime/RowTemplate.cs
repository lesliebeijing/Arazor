using System;
using System.Collections.Generic;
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

    // The rows that are alive, by the control Avalonia clears when the row goes: its container once that is
    // known, and until then the root of the row itself.
    private readonly Dictionary<Control, Row> _rows = new();

    /// <summary>How many rows have controls right now: what is in view, as a rule.</summary>
    public int LiveRows => _rows.Count;

    private RowTemplate(ItemsControl control, ReactiveScope owner, BuildRow build)
    {
        _control = control;
        _owner = owner;
        _build = build;
    }

    /// <summary>
    /// Makes the template of the rows of an items control and gives it to the control. The source is passed for
    /// its type only: it names the type of an item, and is not read.
    /// </summary>
    public static RowTemplate<TItem> Create(ReactiveScope owner, ItemsControl control, Func<IEnumerable<TItem>> source, BuildRow build)
    {
        _ = source;
        var template = new RowTemplate<TItem>(control, owner, build);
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
            var row = new RowTemplate<TItem>(control, owner, template() is { } given ? new BuildRow(given.Invoke) : (_, _, _) => new TextBlock());
            control.ContainerClearing += row.Cleared;
            control.ItemTemplate = row;
            return row; // let go of, rows first, when this runs again or goes
        }, "rows");
    }

    public bool Match(object? data) => data is TItem;

    public Control? Build(object? param)
    {
        if (param is not TItem item) return null;
        var row = new Row(this) { Scope = _owner.CreateChild() };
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
        if (_rows.Remove(e.Container, out var row)) row.Dispose();
    }

    public void Dispose()
    {
        _control.ContainerClearing -= Cleared;
        foreach (var row in _rows.Values) row.Dispose();
        _rows.Clear();
    }
}
