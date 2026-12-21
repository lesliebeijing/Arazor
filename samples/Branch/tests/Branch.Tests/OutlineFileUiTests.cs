using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Branch.Components;
using Branch.Models;
using Branch.Services;
using Xunit;

namespace Branch.Tests;

public sealed class OutlineFileUiTests
{
    private const string PromptPlaceholder = "例如：/tmp/notes.branch.json";

    [AvaloniaFact]
    public void A_fresh_start_creates_and_saves_the_starter_outline()
    {
        TestData.UseFreshDocument();
        var path = Environment.GetEnvironmentVariable(TestData.DocumentEnvironmentVariable)!;
        Assert.False(File.Exists(path));

        var (window, view) = BranchUi.OpenApp();

        Assert.True(File.Exists(path));
        var loaded = OutlineDocumentStore.Load(path).Session;
        Assert.NotNull(loaded);
        Assert.True(loaded!.Roots.Count >= 3);
        Assert.True(view.SessionForTests.Roots.Count >= 3);
        window.Close();
    }

    [AvaloniaFact]
    public void Autosave_writes_the_changed_title_after_the_debounce()
    {
        var (window, view, path) = OpenSingle("Before");
        var root = view.SessionForTests.Roots[0];
        var box = NodeView(window, root).TitleBox!;

        box.Text = "After";
        TestUi.Settle(window);
        Assert.True(view.SessionForTests.Dirty.Value);
        TestUi.WaitUntil(window, () => ReadFirstTitle(path) == "After", 3000, 10);

        Assert.Equal("After", root.Title);
        Assert.False(view.SessionForTests.Dirty.Value);
        Assert.StartsWith("已保存", view.SaveStatusForTests);
        window.Close();
    }

    [AvaloniaFact]
    public void The_save_button_writes_immediately_and_clears_dirty()
    {
        var (window, view, path) = OpenSingle("Before");
        var root = view.SessionForTests.Roots[0];
        NodeView(window, root).TitleBox!.Text = "Clicked save";

        TestUi.Click(window, TestUi.Button(window, "保存"));

        Assert.Equal("Clicked save", ReadFirstTitle(path));
        Assert.False(view.SessionForTests.Dirty.Value);
        Assert.StartsWith("已保存", view.SaveStatusForTests);
        window.Close();
    }

    [AvaloniaFact]
    public void Closing_the_window_flushes_a_pending_autosave()
    {
        var (window, view, path) = OpenSingle("Before");
        var root = view.SessionForTests.Roots[0];
        NodeView(window, root).TitleBox!.Text = "Saved on close";

        window.Close();

        Assert.Equal("Saved on close", ReadFirstTitle(path));
    }

    [AvaloniaFact]
    public void Opening_a_file_through_the_prompt_flushes_the_current_file_and_switches()
    {
        var firstPath = Path.Combine(TestData.NewDirectory(), "first.branch.json");
        var secondPath = Path.Combine(TestData.NewDirectory(), "second.branch.json");
        SaveSingle(firstPath, "Alpha");
        SaveSingle(secondPath, "Beta");
        TestData.SetDocument(firstPath);
        var (window, view) = BranchUi.OpenApp();
        var root = view.SessionForTests.Roots[0];
        NodeView(window, root).TitleBox!.Text = "Alpha edited";
        TestUi.Settle(window);

        TestUi.Click(window, TestUi.Button(window, "打开…"));
        var dialog = TestUi.Find<TextPromptDialog>(window);
        TestUi.SetText(window, PromptPlaceholder, secondPath);
        TestUi.Click(window, TestUi.Button(dialog, "打开"));
        TestUi.WaitUntil(window, () => view.SessionForTests.DocumentPath == secondPath);

        Assert.Equal("Beta", view.SessionForTests.Roots[0].Title);
        Assert.Equal("Alpha edited", ReadFirstTitle(firstPath));
        window.Close();
    }

    [AvaloniaFact]
    public void Opening_a_broken_or_missing_file_keeps_the_current_document_and_shows_a_notice()
    {
        var (window, view, currentPath) = OpenSingle("Current");
        var brokenPath = Path.Combine(TestData.NewDirectory(), "broken.branch.json");
        File.WriteAllText(brokenPath, "{ not a document");

        TestUi.Click(window, TestUi.Button(window, "打开…"));
        var dialog = TestUi.Find<TextPromptDialog>(window);
        TestUi.SetText(window, PromptPlaceholder, brokenPath);
        TestUi.Click(window, TestUi.Button(dialog, "打开"));

        Assert.Equal(currentPath, view.SessionForTests.DocumentPath);
        Assert.Equal("Current", view.SessionForTests.Roots[0].Title);
        Assert.Contains("读取大纲失败", view.NoticeForTests);

        var missingPath = Path.Combine(TestData.NewDirectory(), "does-not-exist.branch.json");
        TestUi.Click(window, TestUi.Button(window, "打开…"));
        dialog = TestUi.Find<TextPromptDialog>(window);
        TestUi.SetText(window, PromptPlaceholder, missingPath);
        TestUi.Click(window, TestUi.Button(dialog, "打开"));

        Assert.Equal(currentPath, view.SessionForTests.DocumentPath);
        Assert.Contains("找不到文件", view.NoticeForTests);
        window.Close();
    }

    [AvaloniaFact]
    public void Creating_a_new_file_creates_the_parent_directory_and_a_single_root()
    {
        var (window, view, currentPath) = OpenSingle("Old");
        var root = view.SessionForTests.Roots[0];
        NodeView(window, root).TitleBox!.Text = "Old edited";
        TestUi.Settle(window);
        var newPath = Path.Combine(TestData.NewDirectory(), "nested", "fresh.branch.json");

        TestUi.Click(window, TestUi.Button(window, "新建…"));
        var dialog = TestUi.Find<TextPromptDialog>(window);
        TestUi.SetText(window, PromptPlaceholder, newPath);
        TestUi.Click(window, TestUi.Button(dialog, "新建"));
        TestUi.WaitUntil(window, () => view.SessionForTests.DocumentPath == newPath);

        Assert.True(File.Exists(newPath));
        Assert.Single(view.SessionForTests.Roots);
        Assert.Equal("新条目", view.SessionForTests.Roots[0].Title);
        Assert.Equal("Old edited", ReadFirstTitle(currentPath));
        var loaded = OutlineDocumentStore.Load(newPath).Session;
        Assert.NotNull(loaded);
        Assert.Equal("新条目", loaded!.Roots[0].Title);
        window.Close();
    }

    [AvaloniaFact]
    public void New_refuses_an_existing_path_and_the_shortcuts_open_save_and_blocked_dialog_behavior()
    {
        var (window, view, path) = OpenSingle("Before");
        var root = view.SessionForTests.Roots[0];
        NodeView(window, root).TitleBox!.Text = "Keyboard save";
        TestUi.Key(window, PhysicalKey.S, RawInputModifiers.Control);
        Assert.Equal("Keyboard save", ReadFirstTitle(path));

        TestUi.Key(window, PhysicalKey.O, RawInputModifiers.Control);
        Assert.NotNull(TestUi.FindAll<TextPromptDialog>(window).Single());
        Assert.Contains("打开大纲文件", TestUi.FindAll<TextBlock>(window).Select(block => block.Text));
        TestUi.Key(window, PhysicalKey.Escape);
        Assert.Empty(TestUi.FindAll<TextPromptDialog>(window));

        TestUi.Key(window, PhysicalKey.N, RawInputModifiers.Control);
        Assert.NotNull(TestUi.FindAll<TextPromptDialog>(window).Single());
        Assert.Contains("新建大纲文件", TestUi.FindAll<TextBlock>(window).Select(block => block.Text));
        TestUi.Key(window, PhysicalKey.Escape);

        TestUi.Click(window, TestUi.Button(window, "新建…"));
        var dialog = TestUi.Find<TextPromptDialog>(window);
        TestUi.SetText(window, PromptPlaceholder, path);
        TestUi.Click(window, TestUi.Button(dialog, "新建"));
        Assert.Equal(path, view.SessionForTests.DocumentPath);
        Assert.Contains("文件已存在", view.NoticeForTests);
        window.Close();
    }

    [AvaloniaFact]
    public void A_corrupt_startup_file_is_backed_up_before_a_new_starter_is_written()
    {
        var directory = TestData.NewDirectory();
        var path = Path.Combine(directory, "outline.branch.json");
        File.WriteAllText(path, "{ this is not valid json");
        TestData.SetDocument(path);

        var (window, view) = BranchUi.OpenApp();

        Assert.Contains("备份", view.NoticeForTests);
        Assert.True(File.Exists(path));
        var backups = Directory.GetFiles(directory, "outline.branch.json.broken-*");
        Assert.Single(backups);
        Assert.Equal("{ this is not valid json", File.ReadAllText(backups[0]));
        var loaded = OutlineDocumentStore.Load(path).Session;
        Assert.NotNull(loaded);
        Assert.True(loaded!.Roots.Count >= 3);
        window.Close();
    }

    private static (Window Window, MainView View, string Path) OpenSingle(string title)
    {
        var path = Path.Combine(TestData.NewDirectory(), "single.branch.json");
        SaveSingle(path, title);
        TestData.SetDocument(path);
        var (window, view) = BranchUi.OpenApp();
        return (window, view, path);
    }

    private static void SaveSingle(string path, string title)
    {
        var session = new OutlineSession(path, new[] { new OutlineNode(title: title) });
        Assert.Null(OutlineDocumentStore.Save(path, session));
    }

    private static OutlineNodeView NodeView(Window window, OutlineNode node)
        => TestUi.Find<OutlineNodeView>(window, view => ReferenceEquals(view.Node, node));

    private static string? ReadFirstTitle(string path)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            return document.RootElement.GetProperty("roots")[0].GetProperty("title").GetString();
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return null;
        }
    }
}
