using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Branch.Components;
using Branch.Models;
using Branch.Services;
using Xunit;

namespace Branch.Tests;

public sealed class OutlineEditUiTests
{
    [AvaloniaFact]
    public void Enter_adds_a_sibling_and_control_enter_adds_a_child_then_focuses_both()
    {
        var (window, view, session) = Open(new OutlineNode(title: "A"));
        var root = session.Roots[0];
        Focus(window, root);

        TestUi.Key(window, PhysicalKey.Enter);

        var sibling = Assert.IsType<OutlineNode>(session.Selected.Value);
        Assert.NotSame(root, sibling);
        Assert.Equal(2, session.Roots.Count);
        Assert.Same(sibling, session.Roots[1]);
        Assert.Equal("新条目", sibling.Title);
        WaitForFocus(window, sibling);
        var siblingBox = NodeView(window, sibling).TitleBox!;
        Assert.Equal("新条目", siblingBox.SelectedText);

        TestUi.Key(window, PhysicalKey.Enter, RawInputModifiers.Control);

        var child = Assert.IsType<OutlineNode>(session.Selected.Value);
        Assert.Same(sibling, child.Parent);
        Assert.Same(child, Assert.Single(sibling.Children));
        WaitForFocus(window, child);
        window.Close();
    }

    [AvaloniaFact]
    public void Tab_and_shift_tab_change_the_parent_and_keep_the_focus_on_that_node()
    {
        var (window, view, session) = Open(
            new OutlineNode(title: "A"),
            new OutlineNode(title: "B"));
        var a = session.Roots[0];
        var b = session.Roots[1];
        Focus(window, b);

        TestUi.Key(window, PhysicalKey.Tab);

        Assert.Same(a, b.Parent);
        Assert.Same(b, Assert.Single(a.Children));
        Assert.Same(b, session.Selected.Value);
        WaitForFocus(window, b);

        TestUi.Key(window, PhysicalKey.Tab, RawInputModifiers.Shift);

        Assert.Null(b.Parent);
        Assert.Equal(new[] { a, b }, session.Roots);
        Assert.Empty(a.Children);
        WaitForFocus(window, b);
        window.Close();
    }

    [AvaloniaFact]
    public void Alt_arrows_move_a_node_inside_its_sibling_array_and_keep_the_focus()
    {
        var (window, view, session) = Open(
            new OutlineNode(title: "A"),
            new OutlineNode(title: "B"),
            new OutlineNode(title: "C"));
        var c = session.Roots[2];
        Focus(window, c);

        TestUi.Key(window, PhysicalKey.ArrowUp, RawInputModifiers.Alt);

        Assert.Equal(new[] { "A", "C", "B" }, session.Roots.Select(node => node.Title).ToArray());
        Assert.Same(c, session.Roots[1]);
        WaitForFocus(window, c);

        TestUi.Key(window, PhysicalKey.ArrowDown, RawInputModifiers.Alt);

        Assert.Equal(2, session.Roots.IndexOf(c));
        WaitForFocus(window, c);
        window.Close();
    }

    [AvaloniaFact]
    public void Editing_the_title_box_and_a_model_change_flow_in_both_directions()
    {
        var (window, view, session) = Open(new OutlineNode(title: "Original"));
        var root = session.Roots[0];
        var box = NodeView(window, root).TitleBox!;

        box.Text = "Edited";
        TestUi.Settle(window);
        Assert.Equal("Edited", root.Title);
        Assert.True(session.Dirty.Value);

        root.Title = "From model";
        TestUi.Settle(window);
        Assert.Equal("From model", NodeView(window, root).TitleBox!.Text);
        window.Close();
    }

    [AvaloniaFact]
    public void Toolbar_buttons_follow_selection_and_restore_focus_to_the_new_node()
    {
        var (window, view, session) = Open(
            new OutlineNode(title: "A"),
            new OutlineNode(title: "B"));
        var a = session.Roots[0];
        var b = session.Roots[1];
        Focus(window, b);

        Assert.True(TestUi.Button(window, "添加子项").IsEnabled);
        Assert.True(TestUi.Button(window, "添加同级").IsEnabled);
        Assert.True(TestUi.Button(window, "缩进").IsEnabled);
        Assert.False(TestUi.Button(window, "反缩进").IsEnabled);
        Assert.True(TestUi.Button(window, "上移").IsEnabled);
        Assert.False(TestUi.Button(window, "下移").IsEnabled);
        Assert.True(TestUi.Button(window, "删除").IsEnabled);

        TestUi.Click(window, TestUi.Button(window, "添加子项"));

        var child = Assert.IsType<OutlineNode>(session.Selected.Value);
        Assert.Same(b, child.Parent);
        Assert.Same(child, Assert.Single(b.Children));
        WaitForFocus(window, child);

        TestUi.Click(window, TestUi.Button(window, "反缩进"));
        Assert.Null(child.Parent);
        Assert.Equal(new[] { a, b, child }, session.Roots);
        WaitForFocus(window, child);
        window.Close();
    }

    [AvaloniaFact]
    public void Delete_opens_a_confirmation_and_Escape_cancels_without_changing_the_tree()
    {
        var (window, view, session) = Open(Chain(3)[0]);
        var root = session.Roots[0];
        Focus(window, root);

        TestUi.Click(window, TestUi.Button(window, "删除"));
        var dialog = TestUi.Find<ConfirmDialog>(window);
        Assert.Contains(TestUi.FindAll<TextBlock>(dialog), text =>
            text.Text?.Contains(root.Title, StringComparison.Ordinal) == true &&
            text.Text.Contains("2 个节点", StringComparison.Ordinal));

        TestUi.Key(window, PhysicalKey.Escape);

        Assert.Empty(TestUi.FindAll<ConfirmDialog>(window));
        Assert.Same(root, session.Roots[0]);
        WaitForFocus(window, root);
        window.Close();
    }

    [AvaloniaFact]
    public void Confirm_delete_removes_the_subtree_and_shows_the_empty_state()
    {
        var (window, view, session) = Open(Chain(3)[0]);
        var root = session.Roots[0];
        Focus(window, root);

        TestUi.Click(window, TestUi.Button(window, "删除"));
        var dialog = TestUi.Find<ConfirmDialog>(window);
        TestUi.Click(window, TestUi.Button(dialog, "删除"));

        Assert.Empty(session.Roots);
        Assert.Null(session.Selected.Value);
        Assert.Equal(0, session.LiveNodeViews);
        Assert.Contains(TestUi.FindAll<TextBlock>(window), block => block.Text == "这个大纲是空的");
        Assert.False(TestUi.Button(window, "添加同级").IsEnabled);
        Assert.False(TestUi.Button(window, "删除").IsEnabled);
        Assert.Empty(TestUi.FindAll<ConfirmDialog>(window));
        window.Close();
    }

    private static (Window Window, MainView View, OutlineSession Session) Open(params OutlineNode[] roots)
    {
        var path = Path.Combine(TestData.NewDirectory(), "edit.branch.json");
        Assert.Null(OutlineDocumentStore.Save(path, new OutlineSession(path, roots)));
        TestData.SetDocument(path);
        var (window, view) = BranchUi.OpenApp();
        return (window, view, view.SessionForTests);
    }

    private static OutlineNode[] Chain(int depth)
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

    private static OutlineNodeView NodeView(Window window, OutlineNode node)
        => TestUi.Find<OutlineNodeView>(window, view => ReferenceEquals(view.Node, node));

    private static void Focus(Window window, OutlineNode node)
    {
        NodeView(window, node).TitleBox!.Focus();
        TestUi.Settle(window);
    }

    private static void WaitForFocus(Window window, OutlineNode node)
    {
        TestUi.WaitUntil(window, () =>
        {
            var view = TestUi.FindAll<OutlineNodeView>(window).FirstOrDefault(candidate =>
                ReferenceEquals(candidate.Node, node));
            return view?.TitleBox != null &&
                   ReferenceEquals(window.FocusManager?.GetFocusedElement(), view.TitleBox);
        });
    }
}
