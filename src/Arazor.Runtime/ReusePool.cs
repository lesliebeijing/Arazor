using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;

namespace Arazor.Runtime;

/// <summary>
/// The components of a view that is being built again (hot reload), in the order they were in it. The new view takes
/// them from here as it comes to where they were: an instance of the type the new code names is taken over as it is;
/// one of an earlier version gives way to a new instance that takes over its state and, from its view, its components.
/// What the new view does not take is disposed of when the pool is released.
/// </summary>
internal sealed class ReusePool
{
    private readonly List<ArazorComponent> _left = new();
    private bool _released;

    private ReusePool()
    {
    }

    /// <summary>
    /// The components directly inside a view, the outermost ones, each whole with what is in it. They are taken out of
    /// the view, so that the view may go without them. A view that is one component is that one, and it is left where
    /// it is: whoever asks for the view to be built again puts what comes out of it in that place. Null when there is none.
    /// </summary>
    internal static ReusePool? Of(Control? root)
    {
        ReusePool? pool = null;
        if (root is ArazorComponent) Keep(root, ref pool, detach: false);
        else if (root != null) Collect(root, ref pool);
        return pool;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Reading the fields of a component is reached only under hot reload, never in a published app.")]
    internal T Take<T>(Func<T> create) where T : ArazorComponent
    {
        var key = HotReload.Key(typeof(T));
        for (var i = 0; i < _left.Count; i++)
        {
            var old = _left[i];
            if (old.IsDisposed || HotReload.Key(old.GetType()) != key) continue;
            _left.RemoveAt(i);
            if (old.GetType() == typeof(T))
            {
                HotReload.TookOver();
                return (T)old;
            }

            // Of an earlier version than the code names now. A new instance takes its place, with what the old one keeps
            // and out of what is in the old one's view (HotReload.Adopt, ArazorComponent.Seed).
            var fresh = create();
            HotReload.Adopt(old, fresh);
            fresh.Seed = old;
            HotReload.ReplacedOne();
            return fresh;
        }
        return create();
    }

    /// <summary>What was not taken over goes with the view it was in.</summary>
    internal void Release()
    {
        if (_released) return;
        _released = true;
        foreach (var left in _left)
        {
            if (!left.IsDisposed) ArazorDisposal.DisposeTree(left);
        }
        HotReload.LetGo(_left.Count);
        _left.Clear();
    }

    /// <summary>
    /// Takes over what another pool still holds, at the end of what this one holds: that one is empty from here on.
    /// </summary>
    internal void Follow(ReusePool other)
    {
        _left.AddRange(other._left);
        other._left.Clear();
    }

    /// <summary>
    /// A component the pool holds that is another's to hand out — the content of a slot, ArazorComponent.Fill — is
    /// left to that one.
    /// </summary>
    internal void Without(ArazorComponent component) => _left.Remove(component);

    private static void Collect(Control control, ref ReusePool? pool)
    {
        switch (control)
        {
            case Panel panel:
                foreach (var inPanel in panel.Children.ToArray()) Keep(inPanel, ref pool);
                break;
            case Decorator decorator:
                if (decorator.Child is { } inDecorator) Keep(inDecorator, ref pool);
                break;
            case ItemsControl items:
                foreach (var inItems in items.Items.OfType<Control>().ToArray()) Keep(inItems, ref pool);
                break;
            case ContentControl content:
                if (content.Content is Control inContent) Keep(inContent, ref pool);
                break;
        }
    }

    private static void Keep(Control child, ref ReusePool? pool, bool detach = true)
    {
        // A component is kept whole. One that cannot be taken out of what holds it goes with it.
        if (child is ArazorComponent component)
        {
            if (!component.IsDisposed && (!detach || Detach(component))) (pool ??= new ReusePool())._left.Add(component);
            return;
        }
        Collect(child, ref pool);
    }

    private static bool Detach(Control child)
    {
        for (var above = child.Parent as Control ?? child.GetVisualParent() as Control; above != null; above = above.GetVisualParent() as Control)
        {
            if (Remove(above, child)) return true;
        }
        return false;
    }

    /// <summary>Takes a control out of the one that holds it directly, if that is one of the kinds content is placed in.</summary>
    private static bool Remove(Control holder, Control child)
    {
        switch (holder)
        {
            case Panel panel:
                return panel.Children.Remove(child);
            case Decorator decorator:
                if (!ReferenceEquals(decorator.Child, child)) return false;
                decorator.Child = null;
                return true;
            case ItemsControl items:
                return items.Items.Remove(child);
            case ContentControl content:
                if (!ReferenceEquals(content.Content, child)) return false;
                content.Content = null;
                return true;
            default:
                return false;
        }
    }
}
