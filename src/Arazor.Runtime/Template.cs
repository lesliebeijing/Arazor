using System;
using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace Arazor.Runtime;

/// <summary>
/// A template with a context: what a component is given to show many things one way — a row, a tab, a choice.
/// Whoever uses the component writes it (<c>@template="row"</c> on the element that is it), and the component calls it
/// for each thing (<c>@Row(item)</c>). It builds the root control of one, in the scope of that one: the effects made
/// inside belong to the scope, and go with it. <paramref name="version"/> is read first by every effect inside that
/// looks at <paramref name="item"/>: once that says the item changed, they run again, in place.
/// </summary>
public delegate Control Template<TItem>(ReactiveScope scope, Signal<int> version, TItem item);

/// <summary>
/// Where a template is shown for one item at a time (<c>@Row(Selected)</c>): what was shown before is released when
/// another one is shown — its components, then the scope of its effects — and the last one when this is. Shown in the
/// row whose item it is (<see cref="Show{TItem}(Template{TItem}?, ReactiveScope, Signal{int}, TItem)"/>), it is let go
/// of the same way, and what looks at the item runs again in place when the item changed.
/// </summary>
public sealed class TemplateHost : Decorator, IDisposable
{
    private readonly ReactiveScope _owner;

    /// <summary>Read first by every effect inside the template that looks at the item; changed when that has to run again.</summary>
    private readonly Signal<int> _version = new(0);

    /// <summary>The scope of what is shown, where it is this host's to let go of: null while nothing is shown.</summary>
    private ReactiveScope? _own;

    /// <summary>What is shown now: the template, and the item as the effect that shows it last read it (a value type boxed).</summary>
    private object? _template;
    private object? _item;

    private bool _shown;

    public TemplateHost(ReactiveScope owner) => _owner = owner;

    /// <summary>
    /// The template for what <paramref name="itemOf"/> gives, in an effect of the owner's: it is read there, so that it
    /// runs again when that changes — another item, or a change inside the same one (an effect follows the object it
    /// reads). Another item: shown anew, on a scope of its own, and what was shown before is let go of then. The same
    /// item with something inside it changed: what looks at it inside the template runs again, in place. Where there
    /// is no template, or no item, nothing is shown — and what was shown before is let go of.
    /// </summary>
    public void Show<TItem>(Template<TItem>? template, Func<TItem?> itemOf)
    {
        _owner.Effect(() =>
        {
            var item = itemOf();
            if (_shown && ReferenceEquals(template, _template) && EqualityComparer<object?>.Default.Equals(item, _item))
            {
                _version.Set(_version.Peek() + 1);
                return;
            }
            _template = template;
            _item = item;
            _shown = true;
            Place(template, _owner.CreateChild(), _version, item);
        }, "template");
    }

    /// <summary>
    /// The template for the item of the row it is in (<c>@Row(item)</c> inside the <c>@template="item"</c> that is it): on
    /// a scope of the row's, with the signal that says the row's item changed — what looks at the item runs again in
    /// place then, and this is not run again for that. Shown from an effect, the template is read there: given another
    /// one, it is shown anew, and what was shown before is let go of.
    /// </summary>
    public void Show<TItem>(Template<TItem>? template, ReactiveScope row, Signal<int> version, TItem? item)
        => Place(template, row.CreateChild(), version, item);

    /// <summary>Shows what the template builds for the item on <paramref name="scope"/>, which goes with what it shows; what was shown before is let go of.</summary>
    private void Place<TItem>(Template<TItem>? template, ReactiveScope scope, Signal<int> version, TItem? item)
    {
        Control? control = null;
        if (template != null && item != null)
        {
            try
            {
                control = template(scope, version, item!);
                scope.RunPending();
            }
            catch (Exception error)
            {
                // What was half made must not stay: its effects would be subscribed to what they read.
                scope.Dispose();
                if (Rx.OnError is not { } onError) throw;
                onError(error);
                control = new TextBlock { Text = "[Arazor] A template could not be built: " + error.Message, TextWrapping = TextWrapping.Wrap };
                // Shown without a scope of its own; the one before is let go of here, with its scope.
                var broken = Child;
                Child = control;
                if (broken != null) ArazorDisposal.DisposeTree(broken);
                _own?.Dispose();
                _own = null;
                return;
            }
        }

        // The one before: its components, then the scope of its effects.
        var before = Child;
        var earlier = _own;
        Child = control;
        _own = scope;
        if (before != null && !ReferenceEquals(before, control)) ArazorDisposal.DisposeTree(before);
        earlier?.Dispose();
    }

    public void Dispose()
    {
        var before = Child;
        Child = null;
        if (before != null) ArazorDisposal.DisposeTree(before);
        _own?.Dispose();
        _own = null;
        _shown = false;
        _template = null;
        _item = null;
    }
}
