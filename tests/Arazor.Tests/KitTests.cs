using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Arazor.Controls;
using Arazor.Tests.Fixtures.Dialogs;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// What the kit adds to markup: a <c>&lt;ContextMenu&gt;</c> written as a child is the right-click menu of its parent
/// (<c>Fixtures/Dialogs/MenuHost.arazor</c>), and a <see cref="RowList"/> is a list whose rows are picked with a click or
/// with the arrow keys, without a selection that stays (<c>Fixtures/Dialogs/PickingRows.arazor</c>).
/// </summary>
public sealed class KitTests
{
    private static IEnumerable<ILogical> Descendants(ILogical root)
    {
        foreach (var child in root.LogicalChildren)
        {
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    private static T Find<T>(Control root, Func<T, bool>? predicate = null) where T : Control
        => Descendants(root).OfType<T>().First(control => predicate == null || predicate(control));

    private static Window Show(Control content)
    {
        var window = new Window { Width = 400, Height = 400, Content = content };
        window.Show();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
        return window;
    }

    private static void ClickMenuItem(MenuItem item) => item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

    private static void ClickRow(Window window, RowList rows, int index, MouseButton button = MouseButton.Left)
    {
        // The rows are made for what is in view: laid out once, they are there.
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
        var made = rows.GetVisualDescendants().OfType<ListBoxItem>().ToArray();
        Assert.True(made.Length > index, $"row {index} has no control: {made.Length} rows have one; item count {rows.ItemCount}, source {rows.ItemsSource?.GetType().Name ?? "null"}, bounds {rows.Bounds}, panel {rows.ItemsPanelRoot?.GetType().Name ?? "none"}, items {rows.Items.Count}");
        var row = made[index];
        var center = row.TranslatePoint(new Avalonia.Point(row.Bounds.Width / 2, row.Bounds.Height / 2), window)!.Value;
        window.MouseDown(center, button, RawInputModifiers.None);
        window.MouseUp(center, button, RawInputModifiers.None);
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
    }

    private static void Press(Window window, Key key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        var physical = key switch
        {
            Key.Up => PhysicalKey.ArrowUp,
            Key.Down => PhysicalKey.ArrowDown,
            Key.Home => PhysicalKey.Home,
            Key.End => PhysicalKey.End,
            _ => throw new ArgumentOutOfRangeException(nameof(key)),
        };
        window.KeyPressQwerty(physical, modifiers);
        window.KeyReleaseQwerty(physical, modifiers);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
    }

    [AvaloniaFact]
    public void A_context_menu_written_as_a_child_is_the_right_click_menu_of_its_parent()
    {
        var host = new MenuHost();
        var window = Show(host);

        // The button: its menu has the items written in it, in their order, and they call the code of the page.
        var target = Find<Button>(host, button => button.Name == "Target");
        var menu = Assert.IsType<ContextMenu>(target.ContextMenu);
        var items = menu.Items.OfType<Control>().ToArray();
        Assert.Equal(new string?[] { "one", null, "two" }, items.Select(item => (item as MenuItem)?.Header?.ToString() ?? (item is Separator ? null : "?")).ToArray());
        ClickMenuItem((MenuItem)items[0]!);
        ClickMenuItem((MenuItem)items[2]!);
        Assert.Equal(2, host.Picked); // "one" set it to 1, "two" to 2

        // A row of a loop: each menu closes over its own item.
        var row = Find<TextBlock>(host, text => text.Name == "b");
        ClickMenuItem((MenuItem)((ContextMenu)row.ContextMenu!).Items[0]!);
        Assert.Equal("b", host.PickedFrom);

        // A single-content parent: the menu takes no room there; the text block is its one child.
        var single = Find<Border>(host, border => border.Name == "Single");
        Assert.IsType<ContextMenu>(single.ContextMenu);
        Assert.Equal("the one child", ((TextBlock)single.Child!).Text);
    }

    [AvaloniaFact]
    public void A_row_list_reports_the_row_that_was_picked_and_keeps_no_selection()
    {
        var list = new PickingRows();
        var window = Show(list);
        var rows = Find<RowList>(list, control => control.Name == "Rows");
        Assert.Equal(SelectionMode.Single, rows.SelectionMode);

        ClickRow(window, rows, 1);
        Assert.Equal("two", list.Picked);
        Assert.Equal(1, list.Times);
        Assert.Null(rows.SelectedItem); // nothing stays selected: not the highlight, not the scroll that follows it
        Assert.Equal(-1, rows.SelectedIndex);

        // The same row again is a pick again: what it means is the page's to say.
        ClickRow(window, rows, 1);
        Assert.Equal(2, list.Times);

        ClickRow(window, rows, 2);
        Assert.Equal("three", list.Picked); // with the place in the list, not only what it shows
        Assert.Equal(3, list.Times);

        // The right button asks for the menu of the row; it does not pick it.
        ClickRow(window, rows, 3, MouseButton.Right);
        Assert.Equal(3, list.Times);
        Assert.Equal("three", list.Picked);
        Assert.Null(rows.SelectedItem);
    }

    /// <summary>
    /// Up, Down, Home and End pick from the row picked last, as they would move a selection, and leave none. A page
    /// that is asked for a row and keeps the one it shows puts its row back, and the keys start from there again.
    /// </summary>
    [AvaloniaFact]
    public void The_arrow_keys_move_the_pick_from_the_row_picked_last_and_leave_no_selection()
    {
        var list = new PickingRows();
        var window = Show(list);
        var rows = Find<RowList>(list, control => control.Name == "Rows");
        Assert.Equal(-1, rows.CursorIndex);

        // A click gives its row the focus — from where the keys come to the list (a row is what takes the focus, as on
        // a ListBox: the list itself does not) — and says where they start from: from the row picked last.
        ClickRow(window, rows, 1);
        Press(window, Key.Down);
        Assert.Equal("three", list.Picked);
        Assert.Equal(2, rows.CursorIndex);
        Assert.Equal(2, list.Times);

        Press(window, Key.End);
        Assert.Equal("five", list.Picked);
        Assert.Equal(3, list.Times);

        // Past the last row there is nothing: the key is taken, and the row is not asked for again.
        Press(window, Key.Down);
        Press(window, Key.End);
        Assert.Equal(3, list.Times);

        Press(window, Key.Home);
        Press(window, Key.Down);
        Press(window, Key.Down);
        Press(window, Key.Up);
        Assert.Equal("two", list.Picked);
        Assert.Equal(1, rows.CursorIndex);
        Assert.Equal(7, list.Times);

        // Nothing stays selected, whichever way the rows were picked.
        Assert.Null(rows.SelectedItem);
        Assert.Equal(-1, rows.SelectedIndex);

        // The page keeps the row it shows (a document whose leaving was declined): it puts it back, and the keys go on from it.
        Press(window, Key.End);
        Assert.Equal(8, list.Times);
        rows.CursorIndex = 1;
        Press(window, Key.Down);
        Assert.Equal("three", list.Picked);
        Assert.Equal(9, list.Times);

        // With no row to start from (also what a page sets when it shows nothing of the list): Up goes to the last row, Down to the first.
        rows.CursorIndex = -1;
        Press(window, Key.Up);
        Assert.Equal("five", list.Picked);
        rows.CursorIndex = -1;
        Press(window, Key.Down);
        Assert.Equal("one", list.Picked);
        Assert.Equal(11, list.Times);
    }

    /// <summary>
    /// A row brought into view by the keys, when the list shows fewer rows than it has; the keys of a text box in a row
    /// are the box's; a key held with Ctrl, Alt or Meta is not the list's.
    /// </summary>
    [AvaloniaFact]
    public void The_keys_bring_the_row_into_view_and_leave_a_text_box_in_a_row_its_keys()
    {
        var list = new PickingRows();
        var window = Show(list);
        var boxed = Find<RowList>(list, control => control.Name == "Boxed");
        ListBoxItem? Row(string name) => boxed.GetVisualDescendants().OfType<ListBoxItem>().SingleOrDefault(row => Equals(row.DataContext, name));

        // Fewer rows are in view than there are rows: a key that goes to a row out of view brings it into view.
        Assert.Null(Row("five")); // below what is in view
        Row("one")!.Focus();
        Press(window, Key.End);
        Assert.Equal("five", list.Picked);
        var last = Row("five")!;
        var top = last.TranslatePoint(default, boxed)!.Value.Y;
        Assert.True(top >= 0 && top + last.Bounds.Height <= boxed.Bounds.Height + 0.5, $"the last row is at {top}–{top + last.Bounds.Height} in a list {boxed.Bounds.Height} high");

        // With Ctrl (and with Meta, Alt): perhaps a shortcut of the window. The pick stays where it was.
        Row("five")!.Focus();
        Press(window, Key.Home, RawInputModifiers.Control);
        Press(window, Key.Home, RawInputModifiers.Meta);
        Assert.Equal("five", list.Picked);
        Assert.Equal(1, list.Times);

        // The keys of a text box in a row are the box's: no row is picked, and the next key of the list starts from where it was.
        var box = boxed.GetVisualDescendants().OfType<TextBox>().First();
        bool? asTheBoxLeftIt = null;
        box.GetVisualAncestors().OfType<ListBoxItem>().First().AddHandler(InputElement.KeyDownEvent, (_, e) => asTheBoxLeftIt = e.Handled, RoutingStrategies.Bubble, handledEventsToo: true);
        box.Focus();
        Press(window, Key.Up);
        Assert.False(asTheBoxLeftIt); // the box leaves the key to the list: the list is the one that must leave it
        Assert.Equal("five", list.Picked);
        box.Focus();
        Press(window, Key.Home);
        Assert.Equal("five", list.Picked);
        Assert.Equal(1, list.Times);
        Assert.Equal(4, boxed.CursorIndex);
        boxed.GetVisualDescendants().OfType<ListBoxItem>().Last().Focus();
        Press(window, Key.Up);
        Assert.Equal("four", list.Picked);
        Assert.Equal(2, list.Times);
    }
}
