using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Arazor.Demo.Models;
using Arazor.Runtime;
using Arazor.Tests.Fixtures;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// End to end: <c>@key</c> on the root of a <c>@template</c> row. A row that leaves the view while its item is still
/// in the list is kept, and the same key with an equal item gets that row back — its controls are the ones it had.
/// A row whose item is gone, and every row without a key, is released as before.
/// </summary>
public sealed class RowReuseTests
{
    private const int Few = 30;

    private static Window Show(Control content, int width = 400, int height = 400)
    {
        var window = new Window { Width = width, Height = height, Content = content };
        window.Show();
        Settle(window);
        return window;
    }

    private static void Settle(Window window, int frames = 3)
    {
        for (var i = 0; i < frames; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }
    }

    private static ReactiveList<TodoItem> Rows(int count)
        => new(Enumerable.Range(0, count).Select(i => new TodoItem(i, "Row " + i, false)));

    private sealed class View
    {
        public readonly KeyedList Component;
        public readonly ListBox List;
        public readonly RowTemplate<TodoItem> Template;
        public readonly Window Window;

        public View(KeyedList component, ListBox list, RowTemplate<TodoItem> template, Window window)
        {
            Component = component;
            List = list;
            Template = template;
            Window = window;
        }

        public CheckBox BoxAt(int index) => ContainerAt(index).GetVisualDescendants().OfType<CheckBox>().First();

        public ListBoxItem ContainerAt(int index) => (ListBoxItem)List.ContainerFromIndex(index)!;
    }

    private static View Open(ReactiveList<TodoItem> rows, int keep = 0)
    {
        var component = new KeyedList { Rows = rows, Keep = keep };
        var window = Show(component);
        var list = component.GetVisualDescendants().OfType<ListBox>().First();
        return new View(component, list, (RowTemplate<TodoItem>)list.ItemTemplate!, window);
    }

    [AvaloniaFact]
    public void A_keyed_row_that_leaves_the_view_comes_back_as_the_same_controls()
    {
        var view = Open(Rows(10_000));
        var first = view.BoxAt(0);

        view.List.ScrollIntoView(9_999);
        Settle(view.Window);
        Assert.InRange(view.Template.LiveRows, 1, Few);
        Assert.True(view.Template.KeptRows > 0, "the rows that left the view are kept for their keys");

        view.List.ScrollIntoView(0);
        Settle(view.Window);
        Assert.Same(first, view.BoxAt(0));

        // The rows that are in view now are not kept: a row is in one place.
        Assert.InRange(view.Template.LiveRows, 1, Few);
        Assert.Equal(view.Template.LiveRows, view.List.GetRealizedContainers().Count());
        view.Window.Close();
    }

    [AvaloniaFact]
    public void A_keyed_row_still_follows_its_item_while_it_waits_out_of_view()
    {
        var rows = Rows(1_000);
        var view = Open(rows);
        var first = view.BoxAt(0);

        view.List.ScrollIntoView(999);
        Settle(view.Window);
        rows[0].Title = "Changed while away";
        rows[0].Done = true;

        view.List.ScrollIntoView(0);
        Settle(view.Window);
        Assert.Same(first, view.BoxAt(0));
        Assert.Equal("Changed while away", first.Content);
        Assert.True(first.IsChecked);
        view.Window.Close();
    }

    [AvaloniaFact]
    public void The_row_of_an_item_removed_from_the_list_is_let_go()
    {
        var rows = Rows(100);
        var view = Open(rows);

        view.List.ScrollIntoView(99);
        Settle(view.Window);
        var kept = view.Template.KeptRows;
        Assert.True(kept > 0);

        rows.RemoveAt(0);
        Settle(view.Window);
        Assert.Equal(kept - 1, view.Template.KeptRows);

        rows.Clear();
        Settle(view.Window);
        Assert.Equal(0, view.Template.LiveRows);
        Assert.Equal(0, view.Template.KeptRows);

        // Put new items in: none of the rows of before is brought back.
        foreach (var item in Rows(3)) rows.Add(item);
        Settle(view.Window);
        Assert.Equal(3, view.Template.LiveRows);
        Assert.Equal(0, view.Template.KeptRows);
        view.Window.Close();
    }

    [AvaloniaFact]
    public void Replacing_the_source_with_the_same_items_gives_the_rows_back()
    {
        var rows = Rows(100);
        var view = Open(rows);
        var first = view.BoxAt(0);

        view.Component.Rows = new ReactiveList<TodoItem>(rows);
        Settle(view.Window);
        Assert.Same(first, view.BoxAt(0));
        Assert.Equal(view.Template.LiveRows, view.List.GetRealizedContainers().Count());
        view.Window.Close();
    }

    [AvaloniaFact]
    public void Kept_rows_are_released_with_the_component()
    {
        var rows = Rows(1_000);
        var view = Open(rows);
        view.List.ScrollIntoView(999);
        Settle(view.Window);
        Assert.True(view.Template.KeptRows > 0);

        view.Component.Dispose();
        Assert.Equal(0, view.Template.LiveRows);
        Assert.Equal(0, view.Template.KeptRows);
        view.Window.Close();
    }

    [AvaloniaFact]
    public void A_list_keeps_only_the_number_of_keyed_rows_it_was_given()
    {
        var view = Open(Rows(10_000), keep: 3);
        var first = view.BoxAt(0);

        view.List.ScrollIntoView(9_999);
        Settle(view.Window);
        Assert.Equal(3, view.Template.KeptRows);

        // The oldest kept row was let go: its item coming back builds a row anew, not the controls it had.
        view.List.ScrollIntoView(0);
        Settle(view.Window);
        Assert.NotSame(first, view.BoxAt(0));
        Assert.InRange(view.Template.KeptRows, 0, 3);
        view.Window.Close();
    }

    [AvaloniaFact]
    public void A_key_that_now_names_another_item_builds_the_row_anew()
    {
        var rows = Rows(100);
        var view = Open(rows);
        var first = view.BoxAt(0);

        rows[0] = new TodoItem(0, "Another item with the same key", false);
        Settle(view.Window);
        var replaced = view.BoxAt(0);
        Assert.NotSame(first, replaced);
        Assert.Equal("Another item with the same key", replaced.Content);
        view.Window.Close();
    }
}
