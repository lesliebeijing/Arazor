using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Branch.Components;
using Branch.Models;
using Branch.Services;
using Xunit;

namespace Branch.Tests;

public sealed class OutlineTreeUiTests
{
    [AvaloniaFact]
    public void Recursive_components_render_a_four_level_chain()
    {
        var path = Path.Combine(TestData.NewDirectory(), "chain.branch.json");
        var nodes = MakeChain(4);
        Assert.Null(OutlineDocumentStore.Save(path, new OutlineSession(path, new[] { nodes[0] })));
        TestData.SetDocument(path);
        var (window, view) = BranchUi.OpenApp();
        var session = view.SessionForTests;
        var loadedNodes = session.AllNodes().ToArray();

        Assert.Equal(4, TestUi.FindAll<OutlineNodeView>(window).Length);
        foreach (var node in loadedNodes)
        {
            Assert.Contains(TestUi.FindAll<TextBox>(window), box => box.Text == node.Title);
        }
        Assert.Equal(4, session.LiveNodeViews);
        window.Close();
    }

    [AvaloniaFact]
    public void Collapsing_a_node_removes_its_descendant_views_and_expanding_brings_them_back()
    {
        var path = Path.Combine(TestData.NewDirectory(), "collapse.branch.json");
        var nodes = MakeChain(3);
        Assert.Null(OutlineDocumentStore.Save(path, new OutlineSession(path, new[] { nodes[0] })));
        TestData.SetDocument(path);
        var (window, view) = BranchUi.OpenApp();
        var session = view.SessionForTests;
        var root = session.Roots[0];
        var child = root.Children[0];
        var grandchild = child.Children[0];
        Assert.Equal(3, session.LiveNodeViews);

        var rootView = NodeView(window, root.Id);
        TestUi.Click(window, TestUi.Find<Button>(rootView, button => button.Classes.Contains("node-toggle")));
        Assert.False(root.Expanded);
        Assert.Equal(1, session.LiveNodeViews);
        Assert.DoesNotContain(TestUi.FindAll<TextBox>(window), box => box.Text == child.Title);

        var collapsed = NodeView(window, root.Id);
        TestUi.Click(window, TestUi.Find<Button>(collapsed, button => button.Classes.Contains("node-toggle")));
        Assert.True(root.Expanded);
        Assert.Equal(3, session.LiveNodeViews);
        Assert.Contains(TestUi.FindAll<TextBox>(window), box => box.Text == grandchild.Title);
        window.Close();
    }

    [AvaloniaFact]
    public void Focusing_a_node_selects_it_and_collapsing_an_ancestor_selects_the_collapsed_node()
    {
        var path = Path.Combine(TestData.NewDirectory(), "selection.branch.json");
        var nodes = MakeChain(3);
        Assert.Null(OutlineDocumentStore.Save(path, new OutlineSession(path, new[] { nodes[0] })));
        TestData.SetDocument(path);
        var (window, view) = BranchUi.OpenApp();
        var session = view.SessionForTests;
        var root = session.Roots[0];
        var child = root.Children[0];
        var grandchild = child.Children[0];
        Assert.Same(root, session.Selected.Value);

        NodeView(window, grandchild.Id).TitleBox!.Focus();
        TestUi.Settle(window);
        Assert.Same(grandchild, session.Selected.Value);
        Assert.True(grandchild.IsSelected);

        var rootView = NodeView(window, root.Id);
        TestUi.Click(window, TestUi.Find<Button>(rootView, button => button.Classes.Contains("node-toggle")));
        Assert.Same(root, session.Selected.Value);
        Assert.True(root.IsSelected);
        Assert.False(grandchild.IsSelected);
        window.Close();
    }

    [AvaloniaFact]
    public void The_default_document_is_a_nested_starter_outline()
    {
        var (window, view) = BranchUi.OpenFreshApp();
        var session = view.SessionForTests;

        Assert.True(session.Roots.Count >= 3);
        Assert.True(session.CountNodes() >= 10);
        Assert.Contains(session.AllNodes(), node => node.Expanded == false && node.Children.Count > 0);
        Assert.Contains(session.AllNodes(), node => node.Children.Any(child => child.Children.Count > 0));
        Assert.True(TestUi.FindAll<OutlineNodeView>(window).Length >= 8);
        window.Close();
    }

    private static OutlineNode[] MakeChain(int depth)
    {
        OutlineNode? child = null;
        var result = new List<OutlineNode>();
        for (var i = depth - 1; i >= 0; i--)
        {
            child = new OutlineNode(title: $"level {i}", children: child == null ? null : new[] { child });
            result.Insert(0, child);
        }
        return result.ToArray();
    }

    private static OutlineNodeView NodeView(Window window, Guid id)
        => TestUi.Find<OutlineNodeView>(window, view => view.Node.Id == id);
}
