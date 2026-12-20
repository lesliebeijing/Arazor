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
/// (<c>Fixtures/Dialogs/MenuHost.arazor</c>), and a <see cref="RowList"/> is a list whose rows are picked without a
/// selection that stays (<c>Fixtures/Dialogs/PickingRows.arazor</c>).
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

        void Click(int index, MouseButton button = MouseButton.Left)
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

        Click(1);
        Assert.Equal("two", list.Picked);
        Assert.Equal(1, list.Times);
        Assert.Null(rows.SelectedItem); // nothing stays selected: not the highlight, not the scroll that follows it
        Assert.Equal(-1, rows.SelectedIndex);

        // The same row again is a pick again: what it means is the page's to say.
        Click(1);
        Assert.Equal(2, list.Times);

        Click(2);
        Assert.Equal("three", list.Picked); // with the place in the list, not only what it shows
        Assert.Equal(3, list.Times);

        // The arrow keys would move a selection, and there is none to move; the right button asks for the menu of the
        // row. Neither picks it.
        rows.Focus();
        window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
        Click(3, MouseButton.Right);
        Assert.Equal(3, list.Times);
        Assert.Equal("three", list.Picked);
        Assert.Null(rows.SelectedItem);
    }
}
