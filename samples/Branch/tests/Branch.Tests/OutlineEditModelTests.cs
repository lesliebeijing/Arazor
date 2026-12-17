using Branch.Models;
using Branch.Services;
using Xunit;

namespace Branch.Tests;

public sealed class OutlineEditModelTests
{
    [Fact]
    public void Adding_children_siblings_and_top_level_nodes_selects_and_focuses_the_new_node()
    {
        var root = new OutlineNode(title: "root");
        var sibling = new OutlineNode(title: "sibling");
        var session = Session(root, sibling);
        session.MarkSaved();

        var child = session.AddChild(root);
        Assert.Same(root, child.Parent);
        Assert.Same(child, Assert.Single(root.Children));
        Assert.Same(child, session.Selected.Value);
        Assert.True(session.Dirty.Value);
        Assert.Same(child, session.FocusRequested.Value!.Node);
        Assert.True(session.FocusRequested.Value!.SelectAll);

        session.MarkSaved();
        var after = session.AddSiblingAfter(child);
        Assert.Same(root, after.Parent);
        Assert.Equal(new[] { child, after }, root.Children);
        Assert.Same(after, session.Selected.Value);

        var top = session.AddTopLevel();
        Assert.Null(top.Parent);
        Assert.Same(top, session.Roots[^1]);
        Assert.Same(top, session.Selected.Value);
    }

    [Fact]
    public void Adding_a_child_expands_a_collapsed_parent()
    {
        var root = new OutlineNode(title: "root", expanded: false);
        var session = Session(root);

        var child = session.AddChild(root);

        Assert.True(root.Expanded);
        Assert.Same(child, Assert.Single(root.Children));
    }

    [Fact]
    public void Indent_and_outdent_move_the_node_between_sibling_lists_and_keep_parent_links()
    {
        var first = new OutlineNode(title: "first");
        var second = new OutlineNode(title: "second");
        var third = new OutlineNode(title: "third");
        var session = Session(first, second, third);
        Assert.False(session.Indent(first));
        Assert.True(session.CanIndent(second));

        Assert.True(session.Indent(second));
        Assert.Same(first, second.Parent);
        Assert.Same(second, Assert.Single(first.Children));
        Assert.Equal(new[] { first, third }, session.Roots);
        Assert.Same(second, session.Selected.Value);
        Assert.False(session.CanIndent(second));
        Assert.True(session.CanOutdent(second));

        Assert.True(session.Outdent(second));
        Assert.Null(second.Parent);
        Assert.Equal(new[] { first, second, third }, session.Roots);
        Assert.Empty(first.Children);
        Assert.Same(second, session.Selected.Value);
        Assert.False(session.Outdent(first));
    }

    [Fact]
    public void Moving_stays_inside_the_current_sibling_array()
    {
        var a = new OutlineNode(title: "a");
        var b = new OutlineNode(title: "b");
        var c = new OutlineNode(title: "c");
        var session = Session(a, b, c);
        session.Select(c);

        Assert.True(session.MoveUp(c));
        Assert.Equal(new[] { a, c, b }, session.Roots);
        Assert.True(session.CanMoveUp(c));
        Assert.True(session.CanMoveDown(c));
        Assert.False(session.MoveUp(a));
        Assert.False(session.MoveDown(b));
        Assert.Equal(new[] { a, c, b }, session.Roots);
        Assert.Same(c, session.Selected.Value);
    }

    [Fact]
    public void Deleting_a_selected_node_chooses_next_previous_or_parent()
    {
        var a = new OutlineNode(title: "a");
        var b = new OutlineNode(title: "b");
        var c = new OutlineNode(title: "c");
        var session = Session(a, b, c);
        session.Select(b);
        Assert.True(session.Delete(b));
        Assert.Same(c, session.Selected.Value);
        Assert.False(b.IsSelected);

        session.Select(c);
        Assert.True(session.Delete(c));
        Assert.Same(a, session.Selected.Value);

        var child = session.AddChild(a);
        session.Select(child);
        Assert.True(session.Delete(child));
        Assert.Same(a, session.Selected.Value);

        Assert.True(session.Delete(a));
        Assert.Null(session.Selected.Value);
        Assert.Empty(session.Roots);
    }

    [Fact]
    public void Deleting_a_parent_removes_the_subtree_and_its_selection()
    {
        var grandchild = new OutlineNode(title: "grandchild");
        var child = new OutlineNode(title: "child", children: new[] { grandchild });
        var root = new OutlineNode(title: "root", children: new[] { child });
        var session = Session(root);
        session.Select(grandchild);

        Assert.True(session.Delete(child));

        Assert.Empty(root.Children);
        Assert.Same(root, session.Selected.Value);
        Assert.False(child.IsSelected);
        Assert.False(grandchild.IsSelected);
        Assert.Null(child.Parent);
    }

    [Fact]
    public void Collapsing_a_node_with_the_selection_inside_selects_the_collapsed_node()
    {
        var leaf = new OutlineNode(title: "leaf");
        var child = new OutlineNode(title: "child", children: new[] { leaf });
        var root = new OutlineNode(title: "root", children: new[] { child });
        var session = Session(root);
        session.Select(leaf);

        session.ToggleExpanded(root);
        Assert.False(root.Expanded);
        Assert.Same(root, session.Selected.Value);

        session.ToggleExpanded(root);
        Assert.True(root.Expanded);
        Assert.Same(root, session.Selected.Value);
        session.ToggleExpanded(leaf);
        Assert.True(leaf.Expanded);
    }

    [Fact]
    public void Expand_all_and_collapse_all_touch_only_nodes_with_children()
    {
        var leaf = new OutlineNode(title: "leaf");
        var child = new OutlineNode(title: "child", children: new[] { leaf });
        var root = new OutlineNode(title: "root", children: new[] { child });
        var other = new OutlineNode(title: "other", expanded: false, children: new[] { new OutlineNode(title: "x") });
        var session = Session(root, other);
        session.Select(child);
        session.CollapseAll();

        Assert.False(root.Expanded);
        Assert.False(child.Expanded);
        Assert.True(leaf.Expanded);
        Assert.False(other.Expanded);
        Assert.Same(root, session.Selected.Value);

        session.ExpandAll();
        Assert.True(root.Expanded);
        Assert.True(child.Expanded);
        Assert.True(other.Expanded);
    }

    [Fact]
    public void Predicates_queries_and_paths_describe_the_tree()
    {
        var leaf = new OutlineNode(title: "leaf");
        var child = new OutlineNode(title: "child", children: new[] { leaf });
        var root = new OutlineNode(title: "root", children: new[] { child });
        var other = new OutlineNode(title: "other");
        var session = Session(root, other);

        Assert.Equal(4, session.CountNodes());
        Assert.Equal(3, session.CountSubtree(root));
        Assert.Equal(1, session.CountSubtree(other));
        Assert.Equal("root / child / leaf", session.PathOf(leaf));
        Assert.True(session.CanIndent(other));
        Assert.True(session.CanMoveUp(other));
        Assert.False(session.CanMoveDown(other));
        Assert.True(session.CanDelete(other));
        Assert.False(session.CanDelete(null));
        Assert.False(session.CanIndent(null));
    }

    private static OutlineSession Session(params OutlineNode[] roots)
        => new("/tmp/" + Guid.NewGuid().ToString("N") + ".branch.json", roots);
}
