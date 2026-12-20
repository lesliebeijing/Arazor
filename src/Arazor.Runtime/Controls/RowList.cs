using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Styling;

namespace Arazor.Controls;

/// <summary>
/// A list whose rows are picked with a click, without the selection of a <see cref="ListBox"/>: the highlight that
/// stays on a row, the scroll that follows it, the selection that survives when the row is rebuilt. A click on a row
/// raises <see cref="RowSelected"/> once, and nothing stays selected. For a list of anything to open, rename or
/// delete — the rows are written with <c>@template</c>, as for any items control.
/// </summary>
public sealed class RowList : ListBox
{
    private bool _clearing;
    private bool _pressed;

    public RowList()
    {
        // The look of a list: a theme is found by the exact type, so a subclass asks for its base's where the application
        // keeps it. Without this the list would have no panel to lay its rows out in.
        if (Application.Current is { } application && application.TryGetResource(typeof(ListBox), ActualThemeVariant, out var theme) && theme is ControlTheme look)
            Theme = look;
        SelectionMode = SelectionMode.Single;
        AutoScrollToSelectedItem = false;
        // Asked of a pointer press before any row is, so that the selection a row makes under the press can be told
        // from the one the arrow keys make.
        AddHandler(PointerPressedEvent, (_, e) => _pressed = e.GetCurrentPoint(this).Properties.IsLeftButtonPressed, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, (_, _) => _pressed = false, RoutingStrategies.Tunnel);
        SelectionChanged += Changed;
    }

    /// <summary>A row was picked: what it shows, and where it is in the list.</summary>
    public event EventHandler<RowSelectedEventArgs>? RowSelected;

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
        // A click picks a row. The arrow keys and what the page sets select nothing that stays here and pick nothing:
        // there is no selection to move. The right button asks for the menu of the row.
        if (item != null && pressed) RowSelected?.Invoke(this, new RowSelectedEventArgs(item, index));
    }
}

/// <summary>What row was picked, and its place in the list.</summary>
public sealed class RowSelectedEventArgs(object item, int index) : EventArgs
{
    public object Item { get; } = item;
    public int Index { get; } = index;
}
