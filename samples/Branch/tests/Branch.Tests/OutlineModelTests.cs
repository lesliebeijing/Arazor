using Branch.Models;
using Branch.Services;
using Xunit;

namespace Branch.Tests;

public sealed class OutlineModelTests
{
    [Fact]
    public void Node_parent_links_are_built_by_the_constructor()
    {
        var leaf = new OutlineNode(title: "leaf");
        var branch = new OutlineNode(title: "branch", children: new[] { leaf });

        Assert.Same(branch, leaf.Parent);
        Assert.Same(leaf, Assert.Single(branch.Children));
    }

    [Fact]
    public void Document_changes_mark_the_session_dirty_and_increment_revision()
    {
        var root = new OutlineNode(title: "root");
        var session = new OutlineSession("/tmp/test.branch.json", new[] { root });
        Assert.False(session.Dirty.Value);
        Assert.Equal(0, session.Revision.Value);

        root.Title = "renamed";
        Assert.True(session.Dirty.Value);
        Assert.Equal(1, session.Revision.Value);

        session.MarkSaved();
        Assert.False(session.Dirty.Value);

        root.Expanded = false;
        Assert.True(session.Dirty.Value);
        Assert.Equal(2, session.Revision.Value);
    }

    [Fact]
    public void Collapsed_state_is_part_of_the_document_change()
    {
        var leaf = new OutlineNode(title: "leaf");
        var root = new OutlineNode(title: "root", children: new[] { leaf });
        var session = new OutlineSession("/tmp/test.branch.json", new[] { root });

        session.ToggleExpanded(root);

        Assert.False(root.Expanded);
        Assert.True(session.Dirty.Value);
        Assert.Same(root, session.Selected.Value);
    }
}
