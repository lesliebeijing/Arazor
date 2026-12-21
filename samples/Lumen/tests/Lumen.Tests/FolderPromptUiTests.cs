using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Lumen.Components;
using Lumen.Models;
using Xunit;

namespace Lumen.Tests;

public sealed class FolderPromptUiTests
{
    private const string PromptPlaceholder = "例如：/Users/you/Pictures";

    [AvaloniaFact]
    public void The_prompt_loads_a_folder_and_then_prefills_the_current_path()
    {
        var directory = TestData.NewDirectory();
        TestImages.Png(directory, "one.png", 200, 100);
        var (window, view) = LumenUi.OpenEmptyApp();

        TestUi.Click(window, TestUi.Button(window, "打开文件夹…"));
        var dialog = TestUi.Find<TextPromptDialog>(window);
        TestUi.SetText(window, PromptPlaceholder, directory);
        TestUi.Click(window, TestUi.Button(dialog, "打开"));
        TestUi.WaitUntil(window, () => view.LibraryForTests?.FolderPath == directory);
        TestUi.WaitUntil(window, () => view.FullImageForTests != null);

        Assert.Empty(TestUi.FindAll<TextPromptDialog>(window));
        Assert.Single(view.LibraryForTests!.Entries);

        TestUi.Click(window, TestUi.Button(window, "打开文件夹…"));
        dialog = TestUi.Find<TextPromptDialog>(window);
        var field = TestUi.Find<TextBox>(dialog, box => box.PlaceholderText == PromptPlaceholder);
        Assert.Equal(directory, field.Text);
        TestUi.Key(window, PhysicalKey.Escape);
        Assert.Empty(TestUi.FindAll<TextPromptDialog>(window));
        window.Close();
    }

    [AvaloniaFact]
    public void Empty_and_invalid_prompt_paths_are_reported_without_losing_the_current_library()
    {
        var directory = TestData.NewDirectory();
        TestImages.Png(directory, "one.png", 200, 100);
        var (window, view) = LumenUi.OpenFolderApp(directory);
        TestUi.WaitUntil(window, () => view.FullImageForTests != null);
        var original = view.LibraryForTests;
        var missing = Path.Combine(TestData.NewDirectory(), "does-not-exist");

        TestUi.Click(window, TestUi.Button(window, "打开文件夹…"));
        var dialog = TestUi.Find<TextPromptDialog>(window);
        TestUi.SetText(window, PromptPlaceholder, "");
        TestUi.Click(window, TestUi.Button(dialog, "打开"));
        Assert.Contains(TestUi.FindAll<TextBlock>(dialog), text => text.Text == "路径不能为空。");

        TestUi.SetText(window, PromptPlaceholder, missing);
        TestUi.Click(window, TestUi.Button(dialog, "打开"));
        TestUi.WaitUntil(window, () => view.NoticeForTests.Contains("找不到文件夹", StringComparison.Ordinal));
        Assert.Same(original, view.LibraryForTests);
        Assert.Empty(TestUi.FindAll<TextPromptDialog>(window));
        window.Close();
    }

    [AvaloniaFact]
    public void Control_O_opens_the_prompt_while_it_blocks_other_shortcuts()
    {
        var directory = TestData.NewDirectory();
        TestImages.Png(directory, "a.png", 200, 100);
        TestImages.Png(directory, "b.png", 200, 100);
        var (window, view) = LumenUi.OpenFolderApp(directory);
        var entries = view.LibraryForTests!.Entries;
        TestUi.WaitUntil(window, () => view.FullImageForTests != null);
        view.ImageViewer!.Focus();
        TestUi.Settle(window);

        TestUi.Key(window, PhysicalKey.O, RawInputModifiers.Control);
        Assert.Single(TestUi.FindAll<TextPromptDialog>(window));
        TestUi.Key(window, PhysicalKey.ArrowRight);
        Assert.Same(entries[0], view.SelectedEntryForTests);
        TestUi.Key(window, PhysicalKey.Escape);
        Assert.Empty(TestUi.FindAll<TextPromptDialog>(window));
        window.Close();
    }
}
