using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Branch.Components;
using Branch.Models;
using Branch.Services;
using Xunit;

namespace Branch.Tests;

public sealed class OutlineEdgeTests
{
    [Fact]
    public void Saving_to_a_directory_path_returns_an_error_and_removes_the_temp_file()
    {
        var directory = TestData.NewDirectory();
        var session = new OutlineSession(directory, new[] { new OutlineNode(title: "x") });

        var error = OutlineDocumentStore.Save(directory, session);

        Assert.NotNull(error);
        Assert.Empty(Directory.GetFiles(
            Path.GetDirectoryName(directory)!, Path.GetFileName(directory) + ".*.tmp"));
    }

    [AvaloniaFact]
    public void An_empty_document_shows_the_empty_state_and_the_toolbar_can_add_a_root()
    {
        var path = Path.Combine(TestData.NewDirectory(), "empty.branch.json");
        Assert.Null(OutlineDocumentStore.Save(path, new OutlineSession(path)));
        TestData.SetDocument(path);
        var (window, view) = BranchUi.OpenApp();

        Assert.Empty(view.SessionForTests.Roots);
        Assert.Contains(TestUi.FindAll<TextBlock>(window), block => block.Text == "这个大纲是空的");
        Assert.Empty(TestUi.FindAll<OutlineNodeView>(window));

        TestUi.Click(window, TestUi.Button(window, "添加顶层项"));

        Assert.Single(view.SessionForTests.Roots);
        Assert.Equal("新条目", view.SessionForTests.Roots[0].Title);
        Assert.Single(TestUi.FindAll<OutlineNodeView>(window));
        window.Close();
    }

    [AvaloniaFact]
    public void An_autosave_failure_keeps_the_document_dirty_and_a_later_save_recovers()
    {
        var path = Path.Combine(TestData.NewDirectory(), "unavailable.branch.json");
        Assert.Null(OutlineDocumentStore.Save(path,
            new OutlineSession(path, new[] { new OutlineNode(title: "Before") })));
        TestData.SetDocument(path);
        var (window, view) = BranchUi.OpenApp();
        var root = view.SessionForTests.Roots[0];
        File.Delete(path);
        Directory.CreateDirectory(path);

        TestUi.Find<OutlineNodeView>(window, item => ReferenceEquals(item.Node, root)).TitleBox!.Text = "After";
        TestUi.Settle(window);
        TestUi.WaitUntil(window, () => view.SaveStatusForTests == "保存失败", 3000, 10);

        Assert.True(view.SessionForTests.Dirty.Value);
        Assert.Contains("保存失败", view.NoticeForTests);

        Directory.Delete(path);
        TestUi.Click(window, TestUi.Button(window, "保存"));
        Assert.True(File.Exists(path));
        Assert.False(view.SessionForTests.Dirty.Value);
        Assert.StartsWith("已保存", view.SaveStatusForTests);
        window.Close();
    }

    [AvaloniaFact]
    public void Confirming_delete_of_a_middle_node_selects_and_focuses_the_next_sibling()
    {
        var path = Path.Combine(TestData.NewDirectory(), "delete-neighbour.branch.json");
        Assert.Null(OutlineDocumentStore.Save(path, new OutlineSession(path, new[]
        {
            new OutlineNode(title: "A"),
            new OutlineNode(title: "B"),
            new OutlineNode(title: "C"),
        })));
        TestData.SetDocument(path);
        var (window, view) = BranchUi.OpenApp();
        var session = view.SessionForTests;
        var b = session.Roots[1];
        var c = session.Roots[2];
        TestUi.Find<OutlineNodeView>(window, item => ReferenceEquals(item.Node, b)).TitleBox!.Focus();
        TestUi.Settle(window);

        TestUi.Click(window, TestUi.Button(window, "删除"));
        var dialog = TestUi.Find<ConfirmDialog>(window);
        TestUi.Click(window, TestUi.Button(dialog, "删除"));

        Assert.Equal(new[] { "A", "C" }, session.Roots.Select(node => node.Title).ToArray());
        Assert.Same(c, session.Selected.Value);
        TestUi.WaitUntil(window, () =>
        {
            var nodeView = TestUi.FindAll<OutlineNodeView>(window).FirstOrDefault(item => ReferenceEquals(item.Node, c));
            return nodeView?.TitleBox != null &&
                   ReferenceEquals(window.FocusManager?.GetFocusedElement(), nodeView.TitleBox);
        });
        window.Close();
    }
}
