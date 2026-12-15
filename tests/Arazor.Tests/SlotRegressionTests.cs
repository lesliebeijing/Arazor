using Arazor.Runtime;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// Regression scenarios for loops that sit inside a normal container (a StackPanel) which
/// itself is inside an if branch. A loop's owner is the branch, but its list is the inner
/// panel's child list; both lists must stay separate when it finds its place.
/// </summary>
public sealed class SlotRegressionTests
{
    private sealed class Entry
    {
        public Entry(string name) => Name = name;

        public string Name { get; }
    }

    private sealed class RecordingList : ChildList
    {
        public readonly List<Control> Controls = new();

        public override int Count => Controls.Count;
        public override Control? At(int index) => index >= 0 && index < Controls.Count ? Controls[index] : null;
        public override void Insert(int index, Control control) => Controls.Insert(index, control);
        public override void RemoveAt(int index) => Controls.RemoveAt(index);
        public override int IndexOf(Control control) => Controls.IndexOf(control);
    }

    private static Control[] Row(ReactiveScope scope, Signal<int> version, Entry entry)
        => new Control[] { new Border { Name = entry.Name } };

    private static ChildNode Bind(Control control, ChildNode? previous = null)
    {
        var node = new ChildNode { Prev = previous };
        if (previous != null) previous.Next = node;
        node.Bind(control);
        return node;
    }

    [AvaloniaFact]
    public void A_keyed_loop_nested_in_a_branch_can_gain_rows_around_its_existing_row()
    {
        var a = new Entry("A");
        var b = new Entry("B");
        var c = new Entry("C");
        var all = new[] { a, b, c };
        var onlyB = new Signal<bool>(true);
        var panel = new StackPanel();
        var inner = ChildList.Of(panel);
        var outer = new RecordingList();
        var head = new Border { Name = "head" };
        var tail = new Border { Name = "tail" };
        outer.Controls.Add(head);
        outer.Controls.Add(tail);

        var headNode = Bind(head);
        var ifNode = new ChildNode { Prev = headNode };
        headNode.Next = ifNode;
        var tailNode = new ChildNode { Prev = ifNode };
        ifNode.Next = tailNode;
        tailNode.Bind(tail);

        using var scope = new ReactiveScope();
        new IfSlot(scope, outer, ifNode,
            new IfSlot.Branch(() => true, branch =>
            {
                CreateLoop(branch, inner, () => onlyB.Value ? new[] { b } : all);
                return new Control[] { panel };
            }),
            new IfSlot.Branch(null, _ => Array.Empty<Control>()));
        scope.RunPending();

        // [B] -> [A, B, C], keeping the keyed B row while inserting rows around it.
        onlyB.Value = false;

        Assert.Equal("A B C", TextOf(inner));
    }

    [AvaloniaFact]
    public void A_loop_created_on_the_first_visit_to_an_if_branch_places_its_rows()
    {
        var a = new Entry("A");
        var b = new Entry("B");
        var show = new Signal<bool>(false);
        var panel = new StackPanel();
        var inner = ChildList.Of(panel);
        var outer = new RecordingList();
        var head = new Border { Name = "head" };
        var tail = new Border { Name = "tail" };
        outer.Controls.Add(head);
        outer.Controls.Add(tail);

        var headNode = Bind(head);
        var ifNode = new ChildNode { Prev = headNode };
        headNode.Next = ifNode;
        var tailNode = new ChildNode { Prev = ifNode };
        ifNode.Next = tailNode;
        tailNode.Bind(tail);

        using var scope = new ReactiveScope();
        new IfSlot(scope, outer, ifNode,
            new IfSlot.Branch(() => show.Value, branch =>
            {
                CreateLoop(branch, inner, () => new[] { a, b });
                return new Control[] { panel };
            }),
            new IfSlot.Branch(null, _ => new Control[] { new Border { Name = "empty" } }));
        scope.RunPending();

        show.Value = true;

        Assert.Equal("A B", TextOf(inner));
    }

    [AvaloniaFact]
    public void A_branch_whose_root_is_a_container_reports_that_container_as_its_first_control()
    {
        var a = new Entry("A");
        var b = new Entry("B");
        var panel = new StackPanel();
        var inner = ChildList.Of(panel);
        using var scope = new ReactiveScope();
        var ifSlot = new IfSlot(scope, new RecordingList(), new ChildNode(),
            new IfSlot.Branch(() => true, branchScope =>
            {
                CreateLoop(branchScope, inner, () => new[] { a, b });
                return new Control[] { panel };
            }));

        scope.RunPending();

        Assert.Same(panel, ifSlot.First);
        Assert.Equal("A B", TextOf(inner));
    }

    private static void CreateLoop(ReactiveScope scope, ChildList list, Func<IEnumerable<Entry>> items)
    {
        _ = new ForEachSlot<Entry>(
            scope,
            list,
            new ChildNode(),
            items,
            Row,
            entry => entry.Name);
    }

    private static string TextOf(ChildList list)
        => string.Join(" ", Enumerable.Range(0, list.Count).Select(i => list.At(i)?.Name));
}
