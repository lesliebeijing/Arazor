using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.VisualTree;

namespace Arazor.Controls;

/// <summary>
/// A list whose rows are picked, without the selection of a <see cref="ListBox"/>: the highlight that stays on a row,
/// the scroll that follows it, the selection that survives when the row is rebuilt. A pick — a left click on a row, or
/// Up, Down, Home or End while the focus is in the list, as a click on a row leaves it — raises <see cref="RowSelected"/>
/// once, and nothing stays selected. For a list of anything to open, rename or delete — the rows are written with
/// <c>@template</c>, as for any items control.
/// </summary>
public sealed class RowList : ListBox
{
    private bool _clearing;
    private bool _pressed;
    private int _cursor = -1;

    public RowList()
    {
        // The look of a list: a theme is found by the exact type, so a subclass asks for its base's where the application
        // keeps it. Without this the list would have no panel to lay its rows out in.
        if (Application.Current is { } application && application.TryGetResource(typeof(ListBox), ActualThemeVariant, out var theme) && theme is ControlTheme look)
            Theme = look;
        SelectionMode = SelectionMode.Single;
        AutoScrollToSelectedItem = false;
        // Asked of a pointer press before any row is, so that the selection a row makes under the press can be told
        // from one the base class makes under a key.
        AddHandler(PointerPressedEvent, (_, e) => _pressed = e.GetCurrentPoint(this).Properties.IsLeftButtonPressed, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, (_, _) => _pressed = false, RoutingStrategies.Tunnel);
        SelectionChanged += Changed;
    }

    /// <summary>A row was picked, with a click or with the arrow keys: what it shows, and where it is in the list.</summary>
    public event EventHandler<RowSelectedEventArgs>? RowSelected;

    /// <summary>
    /// The row the arrow keys start from: the one picked last, by a click or by them; -1 before any, so that Down goes
    /// to the first row and Up to the last. Nothing is highlighted by it. A page that is asked for a row and keeps the
    /// one it shows — a document with unsaved changes, whose leaving was declined — puts that row back here, and the
    /// list is scrolled to it.
    /// </summary>
    public int CursorIndex
    {
        get => _cursor;
        set
        {
            _cursor = value;
            if (value >= 0 && value < ItemCount) ScrollIntoView(value);
        }
    }

    /// <summary>
    /// Up, Down, Home and End move the pick from <see cref="CursorIndex"/>, as they would move a selection, and bring the
    /// row into view; they are taken here, before the base class makes a selection. The keys of a text box inside a row
    /// are the box's, and a key held with Ctrl, Alt or Meta is not the list's.
    /// </summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        var typed = e.Source is Visual from && from.FindAncestorOfType<TextBox>(includeSelf: true) != null;
        var held = (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) != 0;
        if (e.Handled || typed || held || ItemCount == 0 || e.Key is not (Key.Up or Key.Down or Key.Home or Key.End))
        {
            base.OnKeyDown(e);
            return;
        }
        e.Handled = true;
        Move(e.Key switch
        {
            Key.Up => _cursor < 0 ? ItemCount - 1 : Math.Max(Math.Min(_cursor, ItemCount - 1) - 1, 0),
            Key.Down => _cursor < 0 ? 0 : Math.Min(_cursor + 1, ItemCount - 1),
            Key.Home => 0,
            _ => ItemCount - 1,
        });
    }

    // The pick goes to the row: the keys start from it next time, it is brought into view, and the page is told — unless
    // the keys were already on it, and it is only brought into view.
    private void Move(int index)
    {
        var moved = index != _cursor;
        _cursor = index;
        ScrollIntoView(index);
        if (moved && Items[index] is { } item) RowSelected?.Invoke(this, new RowSelectedEventArgs(item, index));
    }

    private void Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (_clearing) return;
        var item = SelectedItem;
        var index = SelectedIndex;
        var pressed = _pressed;
        // What was selected is cleared at once, before a frame can show it. Clearing raises the event again: that one
        // is not a pick.
        _clearing = true;
        try
        {
            SelectedItem = null;
        }
        finally
        {
            _clearing = false;
        }
        // A click picks a row. What the page sets selects nothing that stays here and picks nothing: there is no
        // selection to move (the arrow keys are taken in OnKeyDown, before one is made). The right button asks for the
        // menu of the row.
        if (item != null && pressed)
        {
            _cursor = index;
            RowSelected?.Invoke(this, new RowSelectedEventArgs(item, index));
        }
    }
}

/// <summary>What row was picked, and its place in the list.</summary>
public sealed class RowSelectedEventArgs(object item, int index) : EventArgs
{
    public object Item { get; } = item;
    public int Index { get; } = index;
}
