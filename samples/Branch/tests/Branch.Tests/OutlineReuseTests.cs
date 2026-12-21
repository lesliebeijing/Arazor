using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Branch.Components;
using Branch.Models;
using Branch.Services;
using Xunit;

namespace Branch.Tests;

public sealed class OutlineReuseTests
{
    [AvaloniaFact]
    public void Inserting_a_sibling_and_moving_a_node_reuse_the_unaffected_keyed_component_instances()
    {
        var (window, view, session) = Open(
            new OutlineNode(title: "A"),
            new OutlineNode(title: "B"),
            new OutlineNode(title: "C"));
        var a = session.Roots[0];
        var b = session.Roots[1];
        var c = session.Roots[2];
        var viewA = NodeView(window, a);
        var viewB = NodeView(window, b);
        var viewC = NodeView(window, c);
        var mountedBefore = session.NodeViewsMounted;

        Focus(window, a);
        TestUi.Key(window, PhysicalKey.Enter);

        Assert.Equal(4, session.Roots.Count);
        Assert.Equal(mountedBefore + 1, session.NodeViewsMounted);
        Assert.Same(viewA, NodeView(window, a));
        Assert.Same(viewB, NodeView(window, b));
        Assert.Same(viewC, NodeView(window, c));

        Focus(window, c);
        TestUi.Key(window, PhysicalKey.ArrowUp, RawInputModifiers.Alt);

        Assert.Equal(new[] { "A", "新条目", "C", "B" }, session.Roots.Select(node => node.Title).ToArray());
        Assert.Equal(mountedBefore + 1, session.NodeViewsMounted);
        Assert.Same(viewA, NodeView(window, a));
        Assert.Same(viewB, NodeView(window, b));
        Assert.Same(viewC, NodeView(window, c));
        window.Close();
    }

    [AvaloniaFact]
    public void Replacing_the_document_unmounts_every_view_of_the_old_session()
    {
        var firstPath = Path.Combine(TestData.NewDirectory(), "first.branch.json");
        var secondPath = Path.Combine(TestData.NewDirectory(), "second.branch.json");
        var oldSeed = new OutlineNode(title: "Old root", children: new[]
        {
            new OutlineNode(title: "Old child", children: new[] { new OutlineNode(title: "Old grandchild") }),
        });
        Assert.Null(OutlineDocumentStore.Save(firstPath, new OutlineSession(firstPath, new[] { oldSeed })));
        Assert.Null(OutlineDocumentStore.Save(secondPath,
            new OutlineSession(secondPath, new[] { new OutlineNode(title: "New root") })));
        TestData.SetDocument(firstPath);
        var (window, view) = BranchUi.OpenApp();
        var oldSession = view.SessionForTests;
        Assert.Equal(3, oldSession.LiveNodeViews);
        var oldUnmounted = oldSession.NodeViewsUnmounted;

        TestUi.Click(window, TestUi.Button(window, "打开…"));
        var dialog = TestUi.Find<TextPromptDialog>(window);
        TestUi.SetText(window, "例如：/tmp/notes.branch.json", secondPath);
        TestUi.Click(window, TestUi.Button(dialog, "打开"));
        TestUi.WaitUntil(window, () => view.SessionForTests.DocumentPath == secondPath);

        Assert.Equal(0, oldSession.LiveNodeViews);
        Assert.Equal(oldUnmounted + 3, oldSession.NodeViewsUnmounted);
        Assert.Equal(1, view.SessionForTests.LiveNodeViews);
        window.Close();
    }

    private static (Window Window, MainView View, OutlineSession Session) Open(params OutlineNode[] roots)
    {
        var path = Path.Combine(TestData.NewDirectory(), "reuse.branch.json");
        Assert.Null(OutlineDocumentStore.Save(path, new OutlineSession(path, roots)));
        TestData.SetDocument(path);
        var (window, view) = BranchUi.OpenApp();
        return (window, view, view.SessionForTests);
    }

    private static OutlineNodeView NodeView(Window window, OutlineNode node)
        => TestUi.Find<OutlineNodeView>(window, view => ReferenceEquals(view.Node, node));

    private static void Focus(Window window, OutlineNode node)
    {
        NodeView(window, node).TitleBox!.Focus();
        TestUi.Settle(window);
    }
}
