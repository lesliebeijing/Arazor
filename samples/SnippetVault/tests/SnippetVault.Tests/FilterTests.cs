using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using SnippetVault.Components;
using Xunit;

namespace SnippetVault.Tests;

public sealed class FilterTests
{
    [AvaloniaFact]
    public void Search_tag_and_favorite_filters_narrow_the_list()
    {
        var (window, view) = VaultUi.OpenFreshApp();

        VaultUi.CreateSnippet(window, "Alpha", "C#", "one", "alpha body");
        VaultUi.CreateSnippet(window, "Beta", "SQL", "two", "beta body");

        var favorite = TestUi.Find<CheckBox>(window, checkBox => checkBox.Content is string label && label == "收藏这个片段");
        TestUi.Click(window, favorite);
        TestUi.Click(window, TestUi.Button(window, "保存"));

        VaultUi.CreateSnippet(window, "Gamma", "C#", "one", "gamma body");
        Assert.Equal(3, view.Snippets.Count);
        Assert.Equal(3, view.VisibleSnippets.Count);

        TestUi.SetText(window, "搜索标题、语言、标签或正文", "alpha");
        Assert.Single(view.VisibleSnippets);
        Assert.Equal("Alpha", view.VisibleSnippets[0].Title);

        var sidebar = TestUi.Find<TagSidebar>(view);
        TestUi.Click(window, TestUi.Button(sidebar, "one  2"));
        Assert.Single(view.VisibleSnippets);
        Assert.Equal("Alpha", view.VisibleSnippets[0].Title);

        TestUi.SetText(window, "搜索标题、语言、标签或正文", "");
        Assert.Equal(2, view.VisibleSnippets.Count);

        TestUi.Click(window, TestUi.Button(sidebar, "只看收藏"));
        Assert.Empty(view.VisibleSnippets);
        Assert.Contains(TestUi.FindAll<TextBlock>(window), text => text.Text == "没有匹配的片段");

        TestUi.Click(window, TestUi.Button(sidebar, "全部标签"));
        Assert.Single(view.VisibleSnippets);
        Assert.Equal("Beta", view.VisibleSnippets[0].Title);

        TestUi.Click(window, TestUi.Button(sidebar, "只看收藏"));
        Assert.Equal(3, view.VisibleSnippets.Count);

        TestUi.SetText(window, "搜索标题、语言、标签或正文", "zzz");
        Assert.Empty(view.VisibleSnippets);
        TestUi.Click(window, TestUi.Button(window, "清除搜索和筛选"));
        Assert.Equal(3, view.VisibleSnippets.Count);
    }

    [AvaloniaFact]
    public void Saving_a_new_snippet_clears_filters_that_would_hide_it()
    {
        var (window, view) = VaultUi.OpenFreshApp();

        VaultUi.CreateSnippet(window, "Alpha", "C#", "one", "alpha body");
        TestUi.SetText(window, "搜索标题、语言、标签或正文", "does not match");
        Assert.Empty(view.VisibleSnippets);
        Assert.Contains(TestUi.FindAll<TextBlock>(window), text => text.Text == "没有匹配的片段");

        VaultUi.CreateSnippet(window, "Hidden", "SQL", "two", "hidden body");

        Assert.Equal(2, view.Snippets.Count);
        Assert.Equal(2, view.VisibleSnippets.Count);
        Assert.Equal("", TestUi.Find<TextBox>(window, box => box.PlaceholderText == "搜索标题、语言、标签或正文").Text);
        Assert.Contains(TestUi.Descendants(VaultUi.SnippetRow(window, "Hidden")).OfType<TextBlock>(),
            text => text.Text == "SQL");
    }
}
