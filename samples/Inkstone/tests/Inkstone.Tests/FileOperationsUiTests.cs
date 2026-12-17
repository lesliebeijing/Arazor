using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Inkstone.Components;
using Xunit;

namespace Inkstone.Tests;

public sealed class FileOperationsUiTests
{
    [AvaloniaFact]
    public void The_path_prompt_opens_a_markdown_file()
    {
        var target = TestData.NewMarkdownFile("# Opened\n\nFrom the prompt.");
        var (window, view) = TestUi.OpenEmptyApp();

        TestUi.Click(window, TestUi.Button(window, "打开…"));
        var dialog = TestUi.Find<PathPromptDialog>(window);
        TestUi.Find<TextBox>(dialog).Text = target;
        TestUi.Settle(window);
        TestUi.Click(window, TestUi.Button(dialog, "打开"));
        TestUi.WaitUntil(window, () => view.FilePathForTests == Path.GetFullPath(target) &&
                                      view.MarkdownForTests.StartsWith("# Opened"));

        Assert.False(view.IsPromptOpenForTests);
        Assert.False(view.IsDirtyForTests);
        Assert.Equal("# Opened\n\nFrom the prompt.", view.MarkdownForTests);
        window.Close();
    }

    [AvaloniaFact]
    public void Save_writes_the_current_text_and_clears_the_dirty_state()
    {
        var path = TestData.NewMarkdownFile("old");
        var (window, view) = TestUi.OpenFileApp(path);
        TestUi.Editor(window).Text = "new text";
        TestUi.Settle(window);
        Assert.True(view.IsDirtyForTests);

        TestUi.Click(window, TestUi.Button(window, "保存"));
        TestUi.WaitUntil(window, () => File.ReadAllText(path) == "new text" && !view.IsDirtyForTests);
        Assert.Equal("", view.NoticeForTests);
        Assert.Equal(Path.GetFullPath(path), view.FilePathForTests);
        window.Close();
    }

    [AvaloniaFact]
    public void Control_S_saves_and_Control_Shift_S_opens_save_as()
    {
        var path = TestData.NewMarkdownFile("old");
        var (window, view) = TestUi.OpenFileApp(path);
        TestUi.Editor(window).Text = "keyboard save";
        TestUi.Settle(window);

        TestUi.Key(window, PhysicalKey.S, RawInputModifiers.Control);
        TestUi.WaitUntil(window, () => File.ReadAllText(path) == "keyboard save" && !view.IsDirtyForTests);
        TestUi.Key(window, PhysicalKey.S, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.Single(TestUi.FindAll<PathPromptDialog>(window));
        Assert.True(view.IsSavePromptForTests);
        window.Close();
    }

    [AvaloniaFact]
    public void Save_as_creates_a_new_file_and_updates_the_document_path()
    {
        var target = Path.Combine(TestData.NewDirectory(), "saved-as.md");
        var (window, view) = TestUi.OpenEmptyApp();
        TestUi.Editor(window).Text = "# Saved as";
        TestUi.Settle(window);
        TestUi.Click(window, TestUi.Button(window, "另存为…"));
        var dialog = TestUi.Find<PathPromptDialog>(window);
        Assert.True(view.IsSavePromptForTests);
        TestUi.Find<TextBox>(dialog).Text = target;
        TestUi.Settle(window);
        TestUi.Click(window, TestUi.Button(dialog, "保存"));
        TestUi.WaitUntil(window, () => File.Exists(target) && view.FilePathForTests == Path.GetFullPath(target));

        Assert.Equal("# Saved as", File.ReadAllText(target));
        Assert.False(view.IsDirtyForTests);
        window.Close();
    }

    [AvaloniaFact]
    public void Dirty_new_and_open_ask_before_discarding_edits()
    {
        var path = TestData.NewMarkdownFile("original");
        var (window, view) = TestUi.OpenFileApp(path);
        TestUi.Editor(window).Text = "changed";
        TestUi.Settle(window);

        TestUi.Click(window, TestUi.Button(window, "打开…"));
        var confirm = TestUi.Find<ConfirmDialog>(window);
        Assert.Empty(TestUi.FindAll<PathPromptDialog>(window));
        TestUi.Click(window, TestUi.Button(confirm, "取消"));
        Assert.Equal("changed", view.MarkdownForTests);
        Assert.True(view.IsDirtyForTests);

        TestUi.Click(window, TestUi.Button(window, "打开…"));
        confirm = TestUi.Find<ConfirmDialog>(window);
        TestUi.Click(window, TestUi.Button(confirm, "放弃并继续"));
        Assert.Single(TestUi.FindAll<PathPromptDialog>(window));
        TestUi.Click(window, TestUi.Button(TestUi.Find<PathPromptDialog>(window), "取消"));
        Assert.Equal("changed", view.MarkdownForTests);

        TestUi.Click(window, TestUi.Button(window, "新建"));
        confirm = TestUi.Find<ConfirmDialog>(window);
        TestUi.Click(window, TestUi.Button(confirm, "放弃并继续"));
        Assert.Equal("", view.MarkdownForTests);
        Assert.Null(view.FilePathForTests);
        Assert.False(view.IsDirtyForTests);
        window.Close();
    }

    [AvaloniaFact]
    public void Missing_open_paths_report_an_error_and_keep_the_current_note()
    {
        var path = TestData.NewMarkdownFile("keep me");
        var (window, view) = TestUi.OpenFileApp(path);
        var missing = Path.Combine(TestData.NewDirectory(), "missing.md");
        TestUi.Click(window, TestUi.Button(window, "打开…"));
        var dialog = TestUi.Find<PathPromptDialog>(window);
        TestUi.Find<TextBox>(dialog).Text = missing;
        TestUi.Settle(window);
        TestUi.Click(window, TestUi.Button(dialog, "打开"));

        TestUi.WaitUntil(window, () => view.NoticeForTests.Contains("找不到文件", StringComparison.Ordinal) &&
                                      !view.IsBusyForTests);
        Assert.Equal("keep me", view.MarkdownForTests);
        Assert.Equal(Path.GetFullPath(path), view.FilePathForTests);
        Assert.False(view.IsDirtyForTests);
        window.Close();
    }

    [AvaloniaFact]
    public void Invalid_save_directories_keep_the_dirty_document()
    {
        var (window, view) = TestUi.OpenEmptyApp();
        TestUi.Editor(window).Text = "unsaved";
        TestUi.Settle(window);
        TestUi.Click(window, TestUi.Button(window, "另存为…"));
        var dialog = TestUi.Find<PathPromptDialog>(window);
        var target = Path.Combine(TestData.NewDirectory(), "missing-dir", "note.md");
        TestUi.Find<TextBox>(dialog).Text = target;
        TestUi.Settle(window);
        TestUi.Click(window, TestUi.Button(dialog, "保存"));

        TestUi.WaitUntil(window, () => view.NoticeForTests.Contains("保存位置不存在", StringComparison.Ordinal));
        Assert.Equal("unsaved", view.MarkdownForTests);
        Assert.Null(view.FilePathForTests);
        Assert.True(view.IsDirtyForTests);
        Assert.False(File.Exists(target));
        window.Close();
    }

    [AvaloniaFact]
    public void Oversize_and_non_UTF8_files_are_rejected_without_changing_the_note()
    {
        var current = TestData.NewMarkdownFile("current");
        var (window, view) = TestUi.OpenFileApp(current);
        var directory = TestData.NewDirectory();
        var huge = Path.Combine(directory, "huge.md");
        using (var stream = File.Create(huge)) stream.SetLength(4 * 1024 * 1024 + 1);
        var bad = Path.Combine(directory, "bad.md");
        File.WriteAllBytes(bad, new byte[] { 0xC3, 0x28, 0x0A });

        foreach (var (path, expected) in new[] { (huge, "文件太大"), (bad, "UTF-8") })
        {
            TestUi.Click(window, TestUi.Button(window, "打开…"));
            var dialog = TestUi.Find<PathPromptDialog>(window);
            TestUi.Find<TextBox>(dialog).Text = path;
            TestUi.Settle(window);
            TestUi.Click(window, TestUi.Button(dialog, "打开"));
            TestUi.WaitUntil(window, () => view.NoticeForTests.Contains(expected, StringComparison.Ordinal) &&
                                          !view.IsBusyForTests);
            Assert.Equal("current", view.MarkdownForTests);
            Assert.Equal(Path.GetFullPath(current), view.FilePathForTests);
        }
        window.Close();
    }

    [AvaloniaFact]
    public void CRLF_BOM_input_is_normalized_and_saved_as_UTF8_without_a_BOM()
    {
        var directory = TestData.NewDirectory();
        var path = Path.Combine(directory, "crlf.md");
        File.WriteAllBytes(path, new byte[] { 0xEF, 0xBB, 0xBF }
                                   .Concat(System.Text.Encoding.UTF8.GetBytes("# Title\r\n\r\nLine"))
                                   .ToArray());
        var (window, view) = TestUi.OpenFileApp(path);
        Assert.Equal("# Title\n\nLine", view.MarkdownForTests);

        TestUi.Click(window, TestUi.Button(window, "保存"));
        TestUi.WaitUntil(window, () => !view.IsDirtyForTests && !view.IsBusyForTests);
        var bytes = File.ReadAllBytes(path);
        Assert.False(bytes.Take(3).SequenceEqual(new byte[] { 0xEF, 0xBB, 0xBF }));
        Assert.Equal("# Title\n\nLine", System.Text.Encoding.UTF8.GetString(bytes));
        Assert.DoesNotContain('\r', System.Text.Encoding.UTF8.GetString(bytes));
        window.Close();
    }

    [AvaloniaFact]
    public void Control_O_opens_the_prompt_and_prompt_blocks_other_shortcuts()
    {
        var path = TestData.NewMarkdownFile("hello");
        var (window, view) = TestUi.OpenFileApp(path);
        TestUi.Editor(window).Focus();
        TestUi.Settle(window);

        TestUi.Key(window, PhysicalKey.O, RawInputModifiers.Control);
        Assert.True(view.IsPromptOpenForTests);
        TestUi.Key(window, PhysicalKey.N, RawInputModifiers.Control);
        Assert.False(view.IsConfirmDiscardOpenForTests);
        Assert.True(view.IsPromptOpenForTests);
        TestUi.Key(window, PhysicalKey.Escape);
        Assert.False(view.IsPromptOpenForTests);

        TestUi.Editor(window).Text = "changed by keyboard test";
        TestUi.Settle(window);
        TestUi.Key(window, PhysicalKey.N, RawInputModifiers.Control);
        var confirm = TestUi.Find<ConfirmDialog>(window);
        TestUi.Click(window, TestUi.Button(confirm, "取消"));
        Assert.Equal("changed by keyboard test", view.MarkdownForTests);
        Assert.True(view.IsDirtyForTests);
        window.Close();
    }

    [AvaloniaFact]
    public void The_open_prompt_prefills_the_current_file_path()
    {
        var path = TestData.NewMarkdownFile("current");
        var (window, view) = TestUi.OpenFileApp(path);
        TestUi.Click(window, TestUi.Button(window, "打开…"));
        var dialog = TestUi.Find<PathPromptDialog>(window);
        Assert.Equal(Path.GetFullPath(path), TestUi.Find<TextBox>(dialog).Text);
        TestUi.Click(window, TestUi.Button(dialog, "取消"));
        Assert.False(view.IsPromptOpenForTests);
        window.Close();
    }

    [AvaloniaFact]
    public void Control_S_without_a_path_opens_save_as_and_empty_paths_are_validated()
    {
        var (window, view) = TestUi.OpenEmptyApp();
        TestUi.Editor(window).Text = "new note";
        TestUi.Settle(window);
        TestUi.Key(window, PhysicalKey.S, RawInputModifiers.Control);
        Assert.True(view.IsPromptOpenForTests);
        Assert.True(view.IsSavePromptForTests);

        var dialog = TestUi.Find<PathPromptDialog>(window);
        TestUi.Find<TextBox>(dialog).Text = "";
        TestUi.Settle(window);
        TestUi.Click(window, TestUi.Button(dialog, "保存"));
        Assert.Contains(TestUi.FindAll<TextBlock>(dialog), text => text.Text == "路径不能为空。");
        Assert.True(view.IsPromptOpenForTests);
        TestUi.Click(window, TestUi.Button(dialog, "取消"));
        Assert.False(view.IsPromptOpenForTests);
        Assert.Equal("new note", view.MarkdownForTests);
        window.Close();
    }

    [AvaloniaFact]
    public void A_missing_startup_file_reports_an_error_and_still_opens_the_app()
    {
        var missing = Path.Combine(TestData.NewDirectory(), "no-such-note.md");
        TestData.SetFile(missing);
        var (window, view) = TestUi.OpenApp();
        TestData.ClearFile();
        TestUi.WaitUntil(window, () => view.HasLoadedFileForTests);
        Assert.Contains("找不到文件", view.NoticeForTests);
        Assert.Equal("", view.MarkdownForTests);
        Assert.False(view.IsDirtyForTests);
        Assert.Null(view.FilePathForTests);
        window.Close();
    }

    [AvaloniaFact]
    public void Save_writes_the_text_snapshot_from_when_it_started()
    {
        var path = TestData.NewMarkdownFile("old");
        var (window, view) = TestUi.OpenFileApp(path);
        var first = new string('a', 120_000);
        TestUi.Editor(window).Text = first;
        TestUi.Settle(window);
        TestUi.Click(window, TestUi.Button(window, "保存"));
        TestUi.Editor(window).Text = "newer text";
        TestUi.Settle(window);

        TestUi.WaitUntil(window, () => { try { return new FileInfo(path).Length == first.Length; } catch (IOException) { return false; } });
        Assert.Equal(first.Length, new FileInfo(path).Length);
        Assert.True(view.IsDirtyForTests);
        TestUi.Click(window, TestUi.Button(window, "保存"));
        TestUi.WaitUntil(window, () => File.ReadAllText(path) == "newer text" && !view.IsDirtyForTests);
        window.Close();
    }
}
