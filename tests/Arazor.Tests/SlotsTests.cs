using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using Arazor.Runtime;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Xunit;

namespace Arazor.Tests;

/// <summary>The keyed <c>@foreach</c> block on its own: what it does to the children of the panel it is in.</summary>
public sealed class SlotsTests
{
    private sealed class Entry : ReactiveObject
    {
        private string _text;

        public Entry(int id, string text)
        {
            Id = id;
            _text = text;
        }

        public int Id { get; }

        public string Text
        {
            get => _text;
            set => Set(ref _text, value);
        }
    }

    /// <summary>A ChildList over a plain list that counts how often it is searched.</summary>
    private sealed class RecordingList : ChildList
    {
        public readonly List<Control> Controls = new();
        public int IndexOfCalls;

        public override int Count => Controls.Count;
        public override Control? At(int index) => index >= 0 && index < Controls.Count ? Controls[index] : null;
        public override void Insert(int index, Control control) => Controls.Insert(index, control);
        public override void RemoveAt(int index) => Controls.RemoveAt(index);
        public override int IndexOf(Control control)
        {
            IndexOfCalls++;
            return Controls.IndexOf(control);
        }

        public string Text => string.Join(" ", Controls.Select(control => control.Name));

        public Control this[int index] => Controls[index];
    }

    private static ForEachSlot<int> Loop(ReactiveScope scope, ChildList list, ReactiveList<int> items, int controlsPerRow)
        => Slots.ForEach(scope, list, new ChildNode(), () => items,
            (_, _, item) => Enumerable.Range(0, controlsPerRow)
                .Select(i => (Control)new Border { Name = item + ((char)('a' + i)).ToString() }).ToArray(),
            item => item);

    [AvaloniaFact]
    public void Rows_stay_in_order_through_append_insert_move_remove_and_clear()
    {
        var list = new RecordingList();
        var items = new ReactiveList<int>();
        using var scope = new ReactiveScope();
        Loop(scope, list, items, controlsPerRow: 2);
        scope.RunPending();
        Assert.Equal("", list.Text);

        items.Add(1);
        items.Add(2);
        items.Add(3);
        Assert.Equal("1a 1b 2a 2b 3a 3b", list.Text);

        // a new row in front of the existing ones
        items.Insert(0, 9);
        Assert.Equal("9a 9b 1a 1b 2a 2b 3a 3b", list.Text);
        var nine = list[0];

        // rows keep their controls while they are re-positioned
        var three = list[6];
        items.Move(3, 1);
        Assert.Equal("9a 9b 3a 3b 1a 1b 2a 2b", list.Text);
        Assert.Same(nine, list[0]);
        Assert.Same(three, list[2]);

        items.RemoveAt(1);
        Assert.Equal("9a 9b 1a 1b 2a 2b", list.Text);
        Assert.Same(nine, list[0]);

        items.Clear();
        Assert.Equal("", list.Text);

        items.Add(5);
        Assert.Equal("5a 5b", list.Text);
    }

    [AvaloniaFact]
    public void Growing_the_list_one_row_at_a_time_does_not_search_the_children_per_row()
    {
        var list = new RecordingList();
        var items = new ReactiveList<int>();
        using var scope = new ReactiveScope();
        Loop(scope, list, items, controlsPerRow: 1);
        scope.RunPending();
        var searchesBefore = list.IndexOfCalls;

        for (var i = 0; i < 1000; i++) items.Add(i); // one change each, like rows arriving over time

        Assert.Equal(1000, list.Count);
        Assert.Equal(string.Join(" ", Enumerable.Range(0, 1000).Select(i => i + "a")), list.Text);
        var searches = list.IndexOfCalls - searchesBefore;
        Assert.True(searches <= 2, $"the children were searched {searches} times for 1,000 appends");
    }

    /// <summary>One TextBlock per entry, keyed by Id, counting how often each row reads its entry again.</summary>
    private static void Show(ReactiveScope scope, ChildList list, Func<IEnumerable<Entry>> items, Dictionary<int, int> runs)
        => Slots.ForEach(scope, list, new ChildNode(), items,
            (rowScope, version, entry) =>
            {
                var text = new TextBlock();
                rowScope.Effect(() =>
                {
                    _ = version.Value;
                    runs[entry.Id] = runs.GetValueOrDefault(entry.Id) + 1;
                    text.Text = entry.Text;
                });
                return new Control[] { text };
            },
            entry => entry.Id);

    private static string Texts(RecordingList list)
        => string.Join(" ", list.Controls.Select(control => ((TextBlock)control).Text));

    [AvaloniaFact]
    public void A_row_follows_its_own_item_and_other_rows_are_left_alone()
    {
        var list = new RecordingList();
        var items = new ReactiveList<Entry>();
        using var scope = new ReactiveScope();
        var runs = new Dictionary<int, int>();
        Show(scope, list, () => items, runs);
        scope.RunPending();

        items.Add(new Entry(1, "one"));
        items.Add(new Entry(2, "two"));
        Assert.Equal("one two", Texts(list));
        Assert.Equal((1, 1), (runs[1], runs[2]));

        // the item of a row changed: that row reads it again, the others have no reason to
        items[1].Text = "deux";
        Assert.Equal("one deux", Texts(list));
        Assert.Equal((1, 2), (runs[1], runs[2]));

        // the collection changed: existing rows are neither rebuilt nor re-read
        var first = list[0];
        items.Add(new Entry(3, "three"));
        Assert.Equal("one deux three", Texts(list));
        Assert.Same(first, list[0]);
        Assert.Equal((1, 2), (runs[1], runs[2]));

        // a removed row is gone for good: its item changing runs nothing
        var removed = items[0];
        items.RemoveAt(0);
        Assert.Equal("deux three", Texts(list));
        var runsOfRemoved = runs[1];
        removed.Text = "changed";
        Assert.Equal("deux three", Texts(list));
        Assert.Equal(runsOfRemoved, runs[1]);
    }

    [AvaloniaFact]
    public void Rows_of_a_collection_that_is_not_a_ReactiveList_also_follow_their_own_item()
    {
        var list = new RecordingList();
        var items = new ObservableCollection<Entry> { new Entry(1, "one"), new Entry(2, "two") };
        using var scope = new ReactiveScope();
        var runs = new Dictionary<int, int>();
        Show(scope, list, () => items, runs);
        scope.RunPending();

        Assert.Equal("one two", Texts(list));
        Assert.Equal((1, 1), (runs[1], runs[2]));

        items[0].Text = "uno";
        Assert.Equal("uno two", Texts(list));
        Assert.Equal((2, 1), (runs[1], runs[2]));

        items.Add(new Entry(3, "three"));
        Assert.Equal("uno two three", Texts(list));
        Assert.Equal((2, 1, 1), (runs[1], runs[2], runs[3]));
    }

    [AvaloniaFact]
    public void Rows_go_between_the_controls_around_the_loop_and_two_loops_leave_each_other_alone()
    {
        var list = new RecordingList();
        var head = new Border { Name = "head" };
        var tail = new Border { Name = "tail" };
        list.Add(head);
        list.Add(tail);
        // the nodes of one panel, in document order: a control, the first loop, the second loop, a control
        var headNode = new ChildNode();
        headNode.Bind(head);
        var firstNode = new ChildNode { Prev = headNode };
        headNode.Next = firstNode;
        var secondNode = new ChildNode { Prev = firstNode };
        firstNode.Next = secondNode;
        var tailNode = new ChildNode { Prev = secondNode };
        secondNode.Next = tailNode;
        tailNode.Bind(tail);

        static ForEachSlot<int> Loop(ReactiveScope scope, ChildList list, ChildNode node, ReactiveList<int> items, string prefix)
            => Slots.ForEach(scope, list, node, () => items,
                (_, _, item) => new Control[] { new Border { Name = prefix + item } }, item => item);

        var first = new ReactiveList<int>();
        var second = new ReactiveList<int>();
        using var scope = new ReactiveScope();
        Loop(scope, list, firstNode, first, "a");
        Loop(scope, list, secondNode, second, "b");
        scope.RunPending();
        Assert.Equal("head tail", list.Text);

        first.Add(1);
        second.Add(1);
        Assert.Equal("head a1 b1 tail", list.Text);

        first.Add(2); // after the rows of its own loop, before those of the second one
        Assert.Equal("head a1 a2 b1 tail", list.Text);
        first.Insert(0, 9);
        Assert.Equal("head a9 a1 a2 b1 tail", list.Text);
        second.Add(5);
        Assert.Equal("head a9 a1 a2 b1 b5 tail", list.Text);

        first.Move(2, 0);
        Assert.Equal("head a2 a9 a1 b1 b5 tail", list.Text);

        second.RemoveAt(0);
        second.Add(7);
        Assert.Equal("head a2 a9 a1 b5 b7 tail", list.Text);

        first.Clear();
        Assert.Equal("head b5 b7 tail", list.Text);
        first.Add(4);
        Assert.Equal("head a4 b5 b7 tail", list.Text);
    }

    [AvaloniaFact]
    public void Dynamic_content_inside_a_row_moves_and_disappears_with_the_row()
    {
        var list = new RecordingList();
        var items = new ReactiveList<int>();
        var expanded = new Signal<int?>(1);
        using var scope = new ReactiveScope();
        Slots.ForEach(scope, list, new ChildNode(), () => items,
            (rowScope, _, item) =>
            {
                // an @if inside the row, the way the generator emits it: the block has its own node,
                // linked after the control that comes before it in the row
                var name = new Border { Name = "n" + item };
                var detail = new Border { Name = "d" + item };
                var first = new ChildNode();
                first.Bind(name);
                var second = new ChildNode { Prev = first };
                first.Next = second;
                new IfSlot(rowScope, list, second,
                    new IfSlot.Branch(() => expanded.Value == item, _ => new Control[] { detail }),
                    new IfSlot.Branch(null, _ => Array.Empty<Control>()));
                return new Control[] { name };
            },
            item => item);
        scope.RunPending();

        items.Add(1);
        items.Add(2);
        items.Add(3);
        Assert.Equal("n1 d1 n2 n3", list.Text);

        expanded.Value = 3;
        Assert.Equal("n1 n2 n3 d3", list.Text);

        items.Add(4); // after the detail of the row before it
        Assert.Equal("n1 n2 n3 d3 n4", list.Text);

        items.Move(3, 0); // the detail follows its row
        Assert.Equal("n4 n1 n2 n3 d3", list.Text);

        items.RemoveAt(1);
        Assert.Equal("n4 n2 n3 d3", list.Text);

        items.RemoveAt(2); // takes its detail with it
        Assert.Equal("n4 n2", list.Text);

        expanded.Value = 2;
        Assert.Equal("n4 n2 d2", list.Text);

        items.Add(6); // after the detail of the row before it
        Assert.Equal("n4 n2 d2 n6", list.Text);

        items.Move(1, 0); // the detail leads, its row first
        Assert.Equal("n2 d2 n4 n6", list.Text);

        expanded.Value = 4;
        Assert.Equal("n2 n4 d4 n6", list.Text);

        // two rows taken out at once, with rows in between: the rows after them keep their right neighbours
        items.Add(8); // 2, 4, 6, 8
        Assert.Equal("n2 n4 d4 n6 n8", list.Text);
        Rx.Batch(() => { items.RemoveAt(1); items.RemoveAt(1); }); // 4 (with its detail) and 6
        Assert.Equal("n2 n8", list.Text);
        items.Insert(1, 9); // 2, 9, 8
        Assert.Equal("n2 n9 n8", list.Text);
        expanded.Value = 9;
        Assert.Equal("n2 n9 d9 n8", list.Text);
        expanded.Value = 2;
        Assert.Equal("n2 d2 n9 n8", list.Text);
        Rx.Batch(() => { items.RemoveAt(0); items.RemoveAt(1); }); // 2 (with its detail) and 8
        Assert.Equal("n9", list.Text);
        expanded.Value = 9;
        Assert.Equal("n9 d9", list.Text);
    }

    [AvaloniaFact]
    public void Rows_without_controls_do_not_confuse_the_order()
    {
        var list = new RecordingList();
        var items = new ReactiveList<int>();
        using var scope = new ReactiveScope();
        Slots.ForEach(scope, list, new ChildNode(), () => items,
            (_, _, item) => item % 2 == 0 ? Array.Empty<Control>() : new Control[] { new Border { Name = "r" + item } },
            item => item);
        scope.RunPending();

        items.Add(1);
        items.Add(2); // renders nothing
        items.Add(3);
        Assert.Equal("r1 r3", list.Text);

        items.Move(0, 2);
        Assert.Equal("r3 r1", list.Text);
        items.Add(5);
        Assert.Equal("r3 r1 r5", list.Text);

        items.Remove(1);
        items.Insert(1, 7);
        Assert.Equal("r7 r3 r5", list.Text);

        items.Move(1, 3);
        Assert.Equal("r3 r5 r7", list.Text);
    }
    [AvaloniaFact]
    public void A_block_at_the_start_of_a_row_belongs_to_the_row()
    {
        var list = new RecordingList();
        var items = new ReactiveList<int>();
        var threshold = new Signal<int>(0); // rows below it start with a second control
        using var scope = new ReactiveScope();
        Slots.ForEach(scope, list, new ChildNode(), () => items,
            (rowScope, _, item) =>
            {
                var name = new Border { Name = "n" + item };
                var lead = new Border { Name = "l" + item };
                var first = new ChildNode(); // the @if is the first unit of the row
                var second = new ChildNode { Prev = first };
                first.Next = second;
                second.Bind(name);
                new IfSlot(rowScope, list, first,
                    new IfSlot.Branch(() => item < threshold.Value, _ => new Control[] { lead }),
                    new IfSlot.Branch(null, _ => Array.Empty<Control>()));
                return new Control[] { name };
            },
            item => item);
        scope.RunPending();

        items.Add(1);
        items.Add(2);
        items.Add(3);
        items.Add(4);
        Assert.Equal("n1 n2 n3 n4", list.Text);

        threshold.Value = 3;
        Assert.Equal("l1 n1 l2 n2 n3 n4", list.Text);

        items.RemoveAt(0); // what followed the first row starts with a control of its own
        Assert.Equal("l2 n2 n3 n4", list.Text);

        items.Move(2, 0);
        Assert.Equal("n4 l2 n2 n3", list.Text); // the first control follows its row
        items.Move(2, 0);
        Assert.Equal("n3 n4 l2 n2", list.Text);

        threshold.Value = 0;
        Assert.Equal("n3 n4 n2", list.Text);
        threshold.Value = 9;
        Assert.Equal("l3 n3 l4 n4 l2 n2", list.Text);

        items.Clear();
        Assert.Equal("", list.Text);
    }

    [AvaloniaFact]
    public void A_block_at_the_start_of_a_branch_belongs_to_the_branch()
    {
        var list = new RecordingList();
        var head = new Border { Name = "head" };
        var tail = new Border { Name = "tail" };
        list.Add(head);
        list.Add(tail);
        // head, a first @if, a second @if whose branch starts with a third @if, tail
        var headNode = new ChildNode();
        headNode.Bind(head);
        var before = new ChildNode { Prev = headNode };
        headNode.Next = before;
        var second = new ChildNode { Prev = before };
        before.Next = second;
        var tailNode = new ChildNode { Prev = second };
        second.Next = tailNode;
        tailNode.Bind(tail);

        var showBefore = new Signal<bool>(false); // the first @if shows something or not
        var showBranch = new Signal<bool>(false); // the second @if: its branch, or its else
        var showLead = new Signal<bool>(false); // the @if the branch starts with
        using var scope = new ReactiveScope();
        new IfSlot(scope, list, before,
            new IfSlot.Branch(() => showBefore.Value, _ => new Control[] { new Border { Name = "before" } }),
            new IfSlot.Branch(null, _ => Array.Empty<Control>()));
        new IfSlot(scope, list, second,
            new IfSlot.Branch(() => showBranch.Value, branch =>
            {
                var first = new ChildNode(); // the nested @if is the first unit of the branch
                var root = new ChildNode { Prev = first };
                first.Next = root;
                new IfSlot(branch, list, first,
                    new IfSlot.Branch(() => showLead.Value, _ => new Control[] { new Border { Name = "lead" } }),
                    new IfSlot.Branch(null, _ => Array.Empty<Control>()));
                var control = new Border { Name = "root" };
                root.Bind(control);
                return new Control[] { control };
            }),
            new IfSlot.Branch(null, _ => new Control[] { new Border { Name = "else" } }));
        scope.RunPending();

        Assert.Equal("head else tail", list.Text);
        showBranch.Value = true;
        Assert.Equal("head root tail", list.Text);
        showLead.Value = true;
        Assert.Equal("head lead root tail", list.Text);

        showBefore.Value = true; // a block before changes while the branch shows a leading block
        Assert.Equal("head before lead root tail", list.Text);

        showBranch.Value = false; // the branch goes as a whole, leading block included
        Assert.Equal("head before else tail", list.Text);
        showBranch.Value = true; // …and comes back the way it was
        Assert.Equal("head before lead root tail", list.Text);

        showLead.Value = false;
        Assert.Equal("head before root tail", list.Text);
        showLead.Value = true;
        Assert.Equal("head before lead root tail", list.Text);
        showBefore.Value = false;
        Assert.Equal("head lead root tail", list.Text);

        showBranch.Value = false;
        Assert.Equal("head else tail", list.Text);
    }

    [AvaloniaFact]
    public void A_change_made_while_the_rows_are_placed_is_applied_right_after()
    {
        var list = new RecordingList();
        var items = new ReactiveList<int> { 1, 2, 3 };
        using var scope = new ReactiveScope();
        Slots.ForEach(scope, list, new ChildNode(), () => items,
            (_, _, item) =>
            {
                if (item == 1 && items.Count == 3) items.Add(4); // a row changes the list it is in, once
                return new Control[] { new Border { Name = "n" + item } };
            },
            item => item);

        scope.RunPending(); // the rows are placed for the first time here, outside any batch
        Assert.Equal("n1 n2 n3 n4", list.Text);

        items.Add(5);
        Assert.Equal("n1 n2 n3 n4 n5", list.Text);
        items.RemoveAt(1);
        Assert.Equal("n1 n3 n4 n5", list.Text);
    }

    /// <summary>
    /// Shows rows, moves them, and takes every one of them out again. The entries are not handed back, only weak
    /// references to them, and nothing of this method stays on the stack once it has returned.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference[] ShowRowsMoveThemAndRemoveThem(out ReactiveScope scope)
    {
        var list = new RecordingList();
        var items = new ReactiveList<Entry>();
        scope = new ReactiveScope();
        Show(scope, list, () => items, new Dictionary<int, int>());
        scope.RunPending();

        var entries = Enumerable.Range(1, 50).Select(i => new Entry(i, "text " + i)).ToArray();
        foreach (var entry in entries) items.Add(entry);
        items.Move(0, 25);
        Assert.Equal(50, list.Count);

        for (var i = items.Count - 1; i >= 0; i--) items.RemoveAt(i);
        Assert.Equal("", list.Text);
        return entries.Select(entry => new WeakReference(entry)).ToArray();
    }

    [AvaloniaFact]
    public void Rows_that_were_removed_do_not_keep_their_items_alive()
    {
        var references = ShowRowsMoveThemAndRemoveThem(out var scope);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        var alive = references.Count(reference => reference.IsAlive);
        scope.Dispose();
        Assert.True(alive == 0, $"{alive} of {references.Length} rows that were removed keep their item alive, with the loop still there");
    }
}
