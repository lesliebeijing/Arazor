using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Xunit;

namespace SnippetVault.Tests;

public sealed class KeyboardTests
{
    [AvaloniaFact]
    public void Shortcuts_save_new_and_focus_search()
    {
        var (window, view) = VaultUi.OpenFreshApp();

        TestUi.Click(window, TestUi.Button(window, "+ 新建"));
        TestUi.SetText(window, "给片段起个名字", "Shortcut");
        TestUi.SetText(window, "在这里写代码片段...", "shortcut body");
        TestUi.Find<TextBox>(window, box => box.PlaceholderText == "给片段起个名字").Focus();
        TestUi.Settle(window);

        TestUi.Key(window, PhysicalKey.S, RawInputModifiers.Control);
        var snippet = Assert.Single(view.Snippets);
        Assert.Equal("Shortcut", snippet.Title);
        Assert.Equal("shortcut body", snippet.Content);

        TestUi.Key(window, PhysicalKey.N, RawInputModifiers.Meta);
        Assert.Equal("", TestUi.Find<TextBox>(window, box => box.PlaceholderText == "给片段起个名字").Text);

        TestUi.Key(window, PhysicalKey.F, RawInputModifiers.Control);
        Assert.Same(view.SearchBox, window.FocusManager?.GetFocusedElement());
    }

    [AvaloniaFact]
    public void Escape_dismisses_the_confirmation_dialog()
    {
        var (window, view) = VaultUi.OpenFreshApp();

        VaultUi.CreateSnippet(window, "Alpha", "C#", "", "body");
        TestUi.Click(window, VaultUi.SnippetRow(window, "Alpha"));
        TestUi.SetText(window, "给片段起个名字", "Alpha changed");

        TestUi.Click(window, TestUi.Button(window, "+ 新建"));
        Assert.True(TestUi.HasDialog(window));
        TestUi.Key(window, PhysicalKey.Escape);

        Assert.False(TestUi.HasDialog(window));
        Assert.Equal("Alpha changed", TestUi.Find<TextBox>(window, box => box.PlaceholderText == "给片段起个名字").Text);
        Assert.Single(view.Snippets);
    }

    [AvaloniaFact]
    public void Arrow_keys_navigate_the_list_without_leaving_a_native_selection()
    {
        var (window, view) = VaultUi.OpenFreshApp();
        VaultUi.CreateSnippet(window, "Alpha", "C#", "", "alpha");
        VaultUi.CreateSnippet(window, "Beta", "C#", "", "beta");
        VaultUi.CreateSnippet(window, "Gamma", "C#", "", "gamma");

        TestUi.Click(window, VaultUi.SnippetRow(window, "Alpha"));
        var list = TestUi.Find<ListBox>(window, listBox => listBox.Classes.Contains("snippet-list"));
        Assert.Null(list.SelectedItem);

        TestUi.Key(window, PhysicalKey.ArrowDown);
        Assert.Equal("Beta", view.SelectedSnippet?.Title);
        Assert.Null(list.SelectedItem);

        TestUi.Key(window, PhysicalKey.ArrowDown);
        Assert.Equal("Gamma", view.SelectedSnippet?.Title);

        TestUi.Key(window, PhysicalKey.ArrowUp);
        Assert.Equal("Beta", view.SelectedSnippet?.Title);
        Assert.Null(list.SelectedItem);
    }

    [AvaloniaFact]
    public void Arrow_key_selection_uses_the_unsaved_guard()
    {
        var (window, view) = VaultUi.OpenFreshApp();
        VaultUi.CreateSnippet(window, "Alpha", "C#", "", "alpha");
        VaultUi.CreateSnippet(window, "Beta", "C#", "", "beta");

        TestUi.Click(window, VaultUi.SnippetRow(window, "Alpha"));
        TestUi.SetText(window, "给片段起个名字", "Alpha changed");
        TestUi.Key(window, PhysicalKey.ArrowDown);

        Assert.True(TestUi.HasDialog(window));
        Assert.Equal("Alpha changed", TestUi.Find<TextBox>(window, box => box.PlaceholderText == "给片段起个名字").Text);
        Assert.Equal("Alpha", view.SelectedSnippet?.Title);

        TestUi.Key(window, PhysicalKey.Escape);
        Assert.False(TestUi.HasDialog(window));
        Assert.Equal("Alpha changed", TestUi.Find<TextBox>(window, box => box.PlaceholderText == "给片段起个名字").Text);
        Assert.Contains(view.Snippets, snippet => snippet.Title == "Alpha");

        // The keys start again from the row that is still edited: the next one goes to Beta once more, and this time
        // the changes are dropped for it.
        TestUi.Key(window, PhysicalKey.ArrowDown);
        Assert.True(TestUi.HasDialog(window));
        TestUi.Click(window, TestUi.Button(TestUi.DialogBox(window), "放弃修改"));
        Assert.False(TestUi.HasDialog(window));
        Assert.Equal("Beta", view.SelectedSnippet?.Title);
        Assert.Equal("Beta", TestUi.Find<TextBox>(window, box => box.PlaceholderText == "给片段起个名字").Text);
    }
}
