using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using SnippetVault.Components;
using Xunit;

namespace SnippetVault.Tests;

public sealed class EditorTests
{
    [AvaloniaFact]
    public void Create_edit_favorite_and_delete_update_the_model()
    {
        var (window, view) = TestUi.OpenFreshApp();

        Assert.Empty(view.Snippets);

        TestUi.Click(window, TestUi.Button(window, "+ 新建"));
        TestUi.SetText(window, "给片段起个名字", "  First  ");
        TestUi.SetText(window, "例如 C#、JavaScript、SQL", "  C#  ");
        TestUi.SetText(window, "用逗号分隔，例如 C#、异步", "C#, async, C#");
        TestUi.SetText(window, "在这里写代码片段...", "Console.WriteLine(\"hi\");\n");

        Assert.Contains(TestUi.FindAll<TextBlock>(window), text => text.Text == "● 未保存");
        TestUi.Click(window, TestUi.Button(window, "保存"));

        var snippet = Assert.Single(view.Snippets);
        Assert.Equal("First", snippet.Title);
        Assert.Equal("C#", snippet.Language);
        Assert.Equal(new[] { "C#", "async" }, snippet.Tags);
        Assert.Equal("Console.WriteLine(\"hi\");\n", snippet.Content);
        Assert.False(snippet.IsFavorite);
        Assert.False(view.IsDirty);
        Assert.Contains("selected", TestUi.SnippetButton(window, "First").Classes);

        TestUi.SetText(window, "给片段起个名字", "First edited");
        TestUi.Click(window, TestUi.Button(window, "保存"));
        Assert.Equal("First edited", snippet.Title);
        Assert.Contains("selected", TestUi.SnippetButton(window, "First edited").Classes);

        var favorite = TestUi.Find<CheckBox>(window, checkBox => checkBox.Content is string label && label == "收藏这个片段");
        TestUi.Click(window, favorite);
        TestUi.Click(window, TestUi.Button(window, "保存"));
        Assert.True(snippet.IsFavorite);
        Assert.Contains(TestUi.Descendants(TestUi.SnippetButton(window, "First edited")).OfType<TextBlock>(),
            text => text.Text == "★");

        TestUi.Click(window, TestUi.Button(window, "删除"));
        var dialog = TestUi.Dialog(window);
        Assert.Contains(TestUi.FindAll<TextBlock>(dialog), text => text.Text?.Contains("确定删除") == true);
        Assert.Single(view.Snippets);

        TestUi.Click(window, TestUi.Find<Button>(dialog, button => button.Content is string label && label == "删除"));
        Assert.Empty(view.Snippets);
    }

    [AvaloniaFact]
    public void Unsaved_changes_are_confirmed_before_switching_or_creating()
    {
        var (window, view) = TestUi.OpenFreshApp();

        TestUi.CreateSnippet(window, "Alpha", "C#", "one", "alpha body");
        TestUi.CreateSnippet(window, "Beta", "SQL", "two", "beta body");
        Assert.Equal(2, view.Snippets.Count);

        TestUi.Click(window, TestUi.SnippetButton(window, "Alpha"));
        TestUi.SetText(window, "给片段起个名字", "Alpha changed");

        TestUi.Click(window, TestUi.Button(window, "+ 新建"));
        var dialog = TestUi.Dialog(window);
        Assert.Contains(TestUi.FindAll<TextBlock>(dialog), text => text.Text?.Contains("有未保存的修改") == true);
        TestUi.Click(window, TestUi.Find<Button>(dialog, button => button.Content is string label && label == "取消"));
        Assert.Empty(TestUi.FindAll<ConfirmDialog>(window));
        Assert.Equal("Alpha changed", TestUi.Find<TextBox>(window, box => box.PlaceholderText == "给片段起个名字").Text);

        TestUi.Click(window, TestUi.Button(window, "+ 新建"));
        dialog = TestUi.Dialog(window);
        TestUi.Click(window, TestUi.Find<Button>(dialog, button => button.Content is string label && label == "放弃修改"));
        Assert.Empty(TestUi.FindAll<ConfirmDialog>(window));
        Assert.Equal("", TestUi.Find<TextBox>(window, box => box.PlaceholderText == "给片段起个名字").Text);

        TestUi.Click(window, TestUi.Button(window, "重置"));
        TestUi.Click(window, TestUi.SnippetButton(window, "Beta"));
        Assert.Equal("Beta", TestUi.Find<TextBox>(window, box => box.PlaceholderText == "给片段起个名字").Text);
    }

    [AvaloniaFact]
    public void Reset_discards_existing_edits_and_exits_a_new_draft()
    {
        var (window, view) = TestUi.OpenFreshApp();

        TestUi.CreateSnippet(window, "Persisted", "C#", "tag", "body");
        TestUi.Click(window, TestUi.SnippetButton(window, "Persisted"));
        TestUi.SetText(window, "给片段起个名字", "Changed");
        TestUi.Click(window, TestUi.Button(window, "重置"));

        Assert.Equal("Persisted", TestUi.Find<TextBox>(window, box => box.PlaceholderText == "给片段起个名字").Text);
        Assert.False(view.IsDirty);
        Assert.Equal("Persisted", Assert.Single(view.Snippets).Title);

        TestUi.Click(window, TestUi.Button(window, "+ 新建"));
        TestUi.SetText(window, "给片段起个名字", "Discard me");
        TestUi.Click(window, TestUi.Button(window, "重置"));

        Assert.DoesNotContain(TestUi.FindAll<TextBox>(window), box => box.PlaceholderText == "给片段起个名字");
        Assert.Contains(TestUi.FindAll<TextBlock>(window), text => text.Text == "选择一个片段开始编辑");
    }

    [AvaloniaFact]
    public void Copy_reports_success()
    {
        var (window, view) = TestUi.OpenFreshApp();
        TestUi.CreateSnippet(window, "Copy test", "", "", "copy-me");
        TestUi.Click(window, TestUi.SnippetButton(window, "Copy test"));
        TestUi.Click(window, TestUi.Button(window, "复制"));

        Assert.False(view.IsDirty);
        Assert.Contains(TestUi.FindAll<TextBlock>(window), text => text.Text == "已复制正文。");
    }
}
