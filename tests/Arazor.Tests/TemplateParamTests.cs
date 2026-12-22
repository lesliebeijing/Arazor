using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Arazor.Demo.Models;
using Arazor.Runtime;
using Arazor.Tests.Fixtures.WithTemplate;
using Avalonia.VisualTree;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// End to end: a template with a context given to a component (a <c>Template&lt;TItem&gt;</c> parameter, written with
/// <c>@template</c> where the component is used and shown with <c>@Row(item)</c> inside it).
/// </summary>
public sealed class TemplateParamTests
{
    /// <summary>A template that reads its item in an effect, and counts the scopes that were let go of.</summary>
    private sealed class Probe
    {
        public int Released;

        public Template<TodoItem> Template => (scope, version, item) =>
        {
            var text = new TextBlock();
            scope.Own(new ActionDisposable(() => Released++));
            scope.Effect(() => { _ = version.Value; text.Text = item.Title; });
            return text;
        };
    }

    private static Window Show(Control content)
    {
        var window = new Window { Width = 400, Height = 400, Content = content };
        window.Show();
        Settle();
        return window;
    }

    /// <summary>Also runs what the dispatcher has queued, between the frames: a list follows a change only after that.</summary>
    private static void Settle(int frames = 3)
    {
        for (var i = 0; i < frames; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }
    }

    private static T Find<T>(Control root) where T : Control => root.GetVisualDescendants().OfType<T>().First();

    /// <summary>What is shown for the selected item: the control the template built, or null where nothing is.</summary>
    private static Control? Shown(Control root)
    {
        var child = root.GetVisualDescendants().OfType<Border>().First(border => border.Name == "selected").Child;
        return child is TemplateHost host ? host.Child : null;
    }

    private static string[] Titles(Control root) => root.GetVisualDescendants().OfType<TextBlock>().Select(text => text.Text ?? "").ToArray();

    private static ReactiveList<TodoItem> Rows() => new(new[] { new TodoItem(1, "one", false), new TodoItem(2, "two", true) });

    [AvaloniaFact]
    public void Each_item_is_shown_with_the_template_written_where_the_component_is_used()
    {
        var rows = Rows();
        var host = new RowPickerHost { Rows = rows };
        Show(host);

        var picker = Find<RowPicker>(host);
        Assert.Equal(new[] { "one", "False", "two", "True" }, Titles(picker));
        // Nothing is selected: nothing is shown for it.
        Assert.Null(Shown(picker));

        // An item that reports a change is read again in place: the controls of the row are the same.
        var first = picker.GetVisualDescendants().OfType<TextBlock>().First();
        rows[0].Title = "uno";
        Settle();
        Assert.Same(first, picker.GetVisualDescendants().OfType<TextBlock>().First());
        Assert.Equal("uno", first.Text);

        // An item that comes is shown with it too; one that goes is let go of.
        rows.Add(new TodoItem(3, "three", false));
        Settle();
        Assert.Equal(new[] { "uno", "False", "two", "True", "three", "False" }, Titles(picker));
        rows.RemoveAt(1);
        Settle();
        Assert.Equal(new[] { "uno", "False", "three", "False" }, Titles(picker));
    }

    [AvaloniaFact]
    public void A_template_shown_for_what_changes_shows_it_on_a_scope_of_its_own_and_lets_go_of_the_one_before()
    {
        var rows = Rows();
        var probe = new Probe();
        var picker = new RowPicker { Items = rows, Selected = rows[0], Row = probe.Template };
        Show(picker);

        var shown = Assert.IsType<TextBlock>(Shown(picker));
        Assert.Equal("one", shown.Text);
        // Read again in place when the item reports a change: the same control, nothing let go of.
        rows[0].Title = "uno";
        Settle();
        Assert.Same(shown, Shown(picker));
        Assert.Equal("uno", shown.Text);
        Assert.Equal(0, probe.Released);

        // Another item: shown anew, and what was shown before is let go of — with the scope of its effects.
        picker.Selected = rows[1];
        Settle();
        Assert.NotSame(shown, Shown(picker));
        Assert.Equal("two", Assert.IsType<TextBlock>(Shown(picker)).Text);
        Assert.Equal(1, probe.Released);

        // Nothing selected: nothing shown, and the last one is let go of.
        picker.Selected = null;
        Settle();
        Assert.Null(Shown(picker));
        Assert.Equal(2, probe.Released);

        // Given another template, what shows it is shown anew: the rows, and the selected one.
        picker.Selected = rows[0];
        picker.Row = (scope, version, item) => new TextBlock { Text = "again " + item.Title };
        Settle();
        Assert.Equal(new[] { "again uno", "again two", "again uno" }, Titles(picker));
        Assert.Equal(5, probe.Released);
    }

    [AvaloniaFact]
    public void An_items_control_takes_the_template_a_view_was_given_by_name()
    {
        var rows = Rows();
        var probe = new Probe();
        var host = new RowPickerHost { Rows = rows, Row = probe.Template };
        Show(host);
        var list = host.GetVisualDescendants().OfType<ListBox>().First(listBox => listBox.Name == "list");

        static TextBlock Row(Control container) => container.GetVisualDescendants().OfType<TextBlock>().First();
        Assert.Equal(2, list.GetRealizedContainers().Count());
        Assert.Equal(new[] { "one", "two" }, list.GetRealizedContainers().Select(Row).Select(text => text.Text).ToArray());

        // A row is read again in place when its item reports a change: the same control.
        var first = Row(list.GetRealizedContainers().First());
        rows[0].Title = "uno";
        Settle();
        Assert.Same(first, Row(list.GetRealizedContainers().First()));
        Assert.Equal("uno", first.Text);
        Assert.Equal(0, probe.Released);

        // Where no template is given, a row shows nothing, and the rows that showed something are let go of.
        host.Row = null;
        Settle();
        Assert.All(list.GetRealizedContainers(), container => Assert.DoesNotContain(container.GetVisualDescendants().OfType<TextBlock>(), text => !string.IsNullOrEmpty(text.Text)));
        Assert.Equal(2, probe.Released);
    }

    [AvaloniaFact]
    public void Where_no_template_is_given_nothing_is_shown()
    {
        var picker = new RowPicker { Items = Rows() };
        Show(picker);
        var panel = picker.GetVisualDescendants().OfType<StackPanel>().First(stack => stack.Name == "picker");
        Assert.Equal(2, panel.Children.OfType<TemplateHost>().Count());
        Assert.All(panel.Children.OfType<TemplateHost>(), shown => Assert.Null(shown.Child));
    }
}
