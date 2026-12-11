using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Arazor.Demo.Components;
using Arazor.Demo.Models;
using Arazor.Runtime;
using Arazor.Tests.Fixtures;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// End to end: the row template of an items control (<c>@template</c>). A list of any length has controls only
/// for the rows in view, and a row that goes is released with all it owns.
/// </summary>
public sealed class RowTemplateTests
{
    // A view of 400 by 400 around a list 240 high: a few more rows than fit are made, never many.
    private const int Few = 30;

    private static IEnumerable<ILogical> Descendants(ILogical root)
    {
        foreach (var child in root.LogicalChildren)
        {
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    private static T Find<T>(Control root) where T : Control => Descendants(root).OfType<T>().First();

    private static IEnumerable<T> FindAll<T>(Control root) => Descendants(root).OfType<T>();

    private static Window Show(Control content, int width = 400, int height = 400)
    {
        var window = new Window { Width = width, Height = height, Content = content };
        window.Show();
        Settle(window);
        return window;
    }

    /// <summary>
    /// Also runs what the dispatcher has queued, between the frames: a list that was given another source, or
    /// another item, only follows after that.
    /// </summary>
    private static void Settle(Window window, int frames = 3)
    {
        for (var i = 0; i < frames; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }
    }

    private static ReactiveList<TodoItem> Rows(int count, int first = 0)
        => new(Enumerable.Range(first, count).Select(i => new TodoItem(i, "Row " + i, false)));

    /// <summary>A BigList that is shown, with what its tests look at.</summary>
    private sealed class View
    {
        public readonly BigList Component;
        public readonly ListBox List;
        public readonly RowTemplate<TodoItem> Template;
        public readonly Window Window;

        public View(BigList component, ListBox list, RowTemplate<TodoItem> template, Window window)
        {
            Component = component;
            List = list;
            Template = template;
            Window = window;
        }

        /// <summary>Rows made so far minus rows released so far: has to be the rows that have controls now.</summary>
        public int StillToRelease => Component._prepared - Component._cleared;

        /// <summary>What the row in a container shows: the text of the CheckBox the row is made of.</summary>
        public string TextOf(Control container) => CheckBoxOf(container) is { Content: string text } ? text : "<a row without a text>";

        public static CheckBox CheckBoxOf(Control container) => container.GetVisualDescendants().OfType<CheckBox>().First();
    }

    private static View Open(ReactiveList<TodoItem> rows)
    {
        var component = new BigList { Rows = rows };
        var window = Show(component);
        var list = Find<ListBox>(component);
        return new View(component, list, (RowTemplate<TodoItem>)list.ItemTemplate!, window);
    }

    [AvaloniaFact]
    public void A_hundred_thousand_rows_and_controls_for_what_is_in_view_only()
    {
        var view = Open(Rows(100_000));

        Assert.Equal(100_000, view.List.ItemCount);
        Assert.InRange(view.Template.LiveRows, 1, Few);
        Assert.Equal(view.Template.LiveRows, view.List.GetRealizedContainers().Count());
        Assert.Equal("Row 0", view.TextOf(view.List.GetRealizedContainers().First()));
        Assert.Equal(view.Template.LiveRows, view.StillToRelease);
        Assert.Contains("100000 rows", Find<TextBlock>(view.Component).Text);
    }

    [AvaloniaFact]
    public void Scrolling_makes_the_rows_that_come_into_view_and_releases_the_others()
    {
        var view = Open(Rows(100_000));
        var made = view.Component._prepared;

        view.List.ScrollIntoView(99_999);
        Settle(view.Window);

        Assert.InRange(view.Template.LiveRows, 1, Few);
        Assert.Equal("Row 99999", view.TextOf(view.List.GetRealizedContainers().Last()));
        Assert.Equal(view.Template.LiveRows, view.StillToRelease);
        Assert.True(view.Component._cleared > 0, "the rows that left the view are released");
        Assert.True(view.Component._prepared > made, "the rows that came into the view are new");

        view.List.ScrollIntoView(0);
        Settle(view.Window);
        Assert.InRange(view.Template.LiveRows, 1, Few);
        Assert.Equal("Row 0", view.TextOf(view.List.GetRealizedContainers().First()));
        Assert.Equal(view.Template.LiveRows, view.StillToRelease);
    }

    [AvaloniaFact]
    public void A_row_follows_its_item_and_an_item_out_of_view_makes_no_row()
    {
        var rows = Rows(1_000);
        var view = Open(rows);
        var live = view.Template.LiveRows;
        var fourth = View.CheckBoxOf(view.List.ContainerFromIndex(3)!);

        rows[0].Title = "Changed";
        rows[3].Done = true;
        Assert.Equal("Changed", view.TextOf(view.List.ContainerFromIndex(0)!));
        Assert.True(fourth.IsChecked);

        rows[900].Title = "Far away";
        Assert.Equal(live, view.Template.LiveRows);
        Assert.Equal(live, view.Component._prepared);
    }

    [AvaloniaFact]
    public void Removing_an_item_clearing_the_list_and_replacing_it_release_the_rows_that_go()
    {
        var rows = Rows(100);
        var view = Open(rows);
        var live = view.Template.LiveRows;

        rows.RemoveAt(0);
        Settle(view.Window);
        Assert.Equal(99, view.List.ItemCount);
        Assert.Equal("Row 1", view.TextOf(view.List.GetRealizedContainers().First()));
        Assert.Equal(view.Template.LiveRows, view.StillToRelease);

        rows.Clear();
        Settle(view.Window);
        Assert.Equal(0, view.Template.LiveRows);
        Assert.Equal(0, view.StillToRelease);

        foreach (var item in Rows(5)) rows.Add(item);
        Settle(view.Window);
        Assert.Equal(5, view.Template.LiveRows);

        view.Component.Rows = Rows(50_000);
        Settle(view.Window);
        Assert.Equal(50_000, view.List.ItemCount);
        Assert.InRange(view.Template.LiveRows, 1, Few);
        Assert.Equal(view.Template.LiveRows, view.StillToRelease);

        view.Component.Dispose();
        Assert.Equal(0, view.Template.LiveRows);
        view.Component.Dispose(); // twice is not one time too many
        Assert.Equal(0, view.Template.LiveRows);
    }

    [AvaloniaFact]
    public void The_selection_is_kept_while_its_row_has_no_controls()
    {
        var rows = Rows(100_000);
        var view = Open(rows);

        view.Component._selected = 99_999;
        Assert.Equal(99_999, view.List.SelectedIndex);
        Assert.Contains("selected 99999: Row 99999", Descendants(view.Component).OfType<TextBlock>().Last().Text);
        Assert.InRange(view.Template.LiveRows, 1, Few); // nothing was brought into view for it

        view.List.ScrollIntoView(99_999);
        Settle(view.Window);
        var last = (ListBoxItem)view.List.ContainerFromIndex(99_999)!;
        Assert.True(last.IsSelected);

        view.List.ScrollIntoView(0);
        Settle(view.Window);
        Assert.Equal(99_999, view.List.SelectedIndex);
        Assert.InRange(view.Template.LiveRows, 1, Few);
    }

    [AvaloniaFact]
    public void The_playground_page_ends_with_a_list_of_a_hundred_thousand_rows()
    {
        var view = new MainView();
        var window = Show(view, 620, 2700); // as tall as the whole page

        var list = Find<VirtualList>(view).List!;

        Assert.Equal(100_000, list.ItemCount);
        Assert.InRange(((RowTemplate<TodoItem>)list.ItemTemplate!).LiveRows, 1, Few);
        Assert.Contains(FindAll<TextBlock>(view), text => text.Text?.StartsWith("此刻有控件的行：") == true);
        window.Close();
    }

    [AvaloniaFact]
    public void A_ReactiveList_is_a_source_that_an_items_control_takes()
    {
        var rows = new ReactiveList<string> { "one" };
        var list = new ListBox { Height = 100, ItemsSource = rows };
        var window = Show(list);

        Assert.Equal(1, list.ItemCount);
        rows.Add("two");
        rows.Insert(0, "none");
        rows[1] = "uno";
        rows.Move(2, 0);
        Settle(window);
        Assert.Equal(new[] { "two", "none", "uno" }, list.ItemsSource!.Cast<string>().ToArray());
        Assert.Equal(3, list.GetRealizedContainers().Count());

        ((System.Collections.IList)rows).Remove("two");
        Assert.Equal(2, list.ItemCount);
    }

    [AvaloniaFact]
    public void A_list_taken_out_of_the_tree_and_put_back_keeps_its_rows()
    {
        var rows = Rows(100);
        var view = Open(rows);
        var live = view.Template.LiveRows;
        var holder = (Panel)view.List.Parent!; // as the content of a flyout is taken out when it closes

        holder.Children.Remove(view.List);
        Assert.Equal(live, view.Template.LiveRows);

        rows[0].Title = "While away";
        holder.Children.Add(view.List);
        Settle(view.Window);
        Assert.Equal(live, view.Template.LiveRows);
        Assert.Equal(live, view.Component._prepared);
        Assert.Equal("While away", view.TextOf(view.List.GetRealizedContainers().First()));
    }

    [AvaloniaFact]
    public void An_ItemsControl_with_a_virtualizing_panel_makes_rows_for_what_is_in_view_only()
    {
        var rows = Rows(10_000);
        var component = new ItemRows { Rows = rows };
        var window = Show(component);
        var items = Find<ItemsControl>(component);
        var template = (RowTemplate<TodoItem>)items.ItemTemplate!;

        Assert.Equal(10_000, items.ItemCount);
        Assert.InRange(template.LiveRows, 1, Few);
        Assert.Equal(template.LiveRows, items.GetRealizedContainers().Count());

        // An ItemsControl with no ScrollViewer of its own does not scroll: its rows change when its source does,
        // and the rows of the source that was replaced are released.
        component.Rows = Rows(3, first: 500);
        Settle(window);
        Assert.Equal(3, template.LiveRows);
        var texts = items.GetRealizedContainers()
            .Select(container => container.GetVisualDescendants().OfType<TextBlock>().First().Text);
        Assert.Equal(new[] { "Row 500", "Row 501", "Row 502" }, texts.ToArray());
    }

    [AvaloniaFact]
    public void Other_items_controls_take_a_row_template_too()
    {
        // A TabControl makes a tab of every item, so every row is in view: nothing is saved there, only written shorter.
        var tabs = new TabRows { Rows = Rows(1_000) };
        var tabWindow = Show(tabs, 600, 400);
        var tabControl = tabs.GetVisualDescendants().OfType<TabControl>().First();
        var tabTemplate = (RowTemplate<TodoItem>)tabControl.ItemTemplate!;
        Assert.Equal(1_000, tabTemplate.LiveRows);
        Assert.Equal(tabTemplate.LiveRows, tabControl.GetRealizedContainers().Count());
        tabs.Rows.Clear();
        Settle(tabWindow);
        Assert.Equal(0, tabTemplate.LiveRows);
        tabWindow.Close();

        // A ComboBox makes rows for its dropdown only: none while it is closed, what fits in it while it is open.
        var combo = new ComboRows { Rows = Rows(10_000) };
        var comboWindow = Show(combo, 600, 400);
        var box = combo.GetVisualDescendants().OfType<ComboBox>().First();
        var comboTemplate = (RowTemplate<TodoItem>)box.ItemTemplate!;
        Assert.Equal(0, comboTemplate.LiveRows);

        box.IsDropDownOpen = true;
        Settle(comboWindow);
        Assert.InRange(comboTemplate.LiveRows, 1, Few);
        Assert.Equal(comboTemplate.LiveRows, box.GetRealizedContainers().Count());

        combo.Rows.Clear();
        Settle(comboWindow);
        Assert.Equal(0, comboTemplate.LiveRows);
        comboWindow.Close();
    }

    [AvaloniaFact]
    public void Rows_are_released_with_the_component_and_a_row_that_fails_to_build_is_not_kept()
    {
        using var scope = new ReactiveScope();
        var list = new ListBox();
        var scopes = new List<ReactiveScope>();
        var template = ArazorRuntime.ItemTemplate(scope, list, () => Array.Empty<TodoItem>(), (rowScope, _, item) =>
        {
            scopes.Add(rowScope);
            if (item.Id == 2) throw new InvalidOperationException("no such row");
            return new TextBlock { Text = item.Title };
        });

        // Given to the control, and for the items of the source only.
        Assert.Same(template, list.ItemTemplate);
        Assert.True(template.Match(new TodoItem(1, "a", false)));
        Assert.False(template.Match("a string"));
        Assert.Null(template.Build("a string"));

        var first = (TextBlock)template.Build(new TodoItem(1, "one", false))!;
        Assert.Equal("one", first.Text);
        Assert.Equal(1, template.LiveRows);

        Assert.Throws<InvalidOperationException>(() => template.Build(new TodoItem(2, "two", false)));
        Assert.True(scopes[1].IsDisposed); // the scope of the row that was not built does not stay behind
        Assert.Equal(1, template.LiveRows);

        scope.Dispose();
        Assert.Equal(0, template.LiveRows);
        Assert.All(scopes, rowScope => Assert.True(rowScope.IsDisposed));
    }
}
