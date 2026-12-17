using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using FlowDeck.Components;
using FlowDeck.Services;
using Xunit;

namespace FlowDeck.Tests;

public sealed class EditorTests
{
    [AvaloniaFact]
    public void Cards_can_be_created_edited_and_deleted_with_the_dialogs()
    {
        var (window, view) = TestUi.OpenFreshApp();
        var board = view.WorkspaceForTests.Boards[0];
        var column = board.Columns[0];
        TestUi.Click(window, ColumnButton(view, "待办", "＋ 卡片"));

        var editor = TestUi.Find<CardEditorDialog>(window);
        TestUi.Click(window, TestUi.Button(editor, "保存"));
        Assert.Contains(TestUi.FindAll<TextBlock>(editor), text => text.Text == "标题不能为空。");
        Assert.NotNull(TestUi.Find<CardEditorDialog>(window));

        TestUi.SetText(window, "卡片标题", "  Buy milk  ");
        TestUi.SetText(window, "补充说明（可选）", "2 bottles");
        TestUi.Click(window, TestUi.Button(editor, "保存"));
        Assert.Empty(TestUi.FindAll<CardEditorDialog>(window));
        TestUi.WaitForSaved(window, view);

        var card = Assert.Single(view.WorkspaceForTests.Boards[0].Columns[0].Cards);
        Assert.Equal("Buy milk", card.Title);
        Assert.Equal("2 bottles", card.Notes);
        Assert.NotNull(TestUi.Card(view, "Buy milk"));
        Assert.Contains("已添加卡片", view.MessageForTests);

        TestUi.Click(window, TestUi.Card(view, "Buy milk"));
        editor = TestUi.Find<CardEditorDialog>(window);
        TestUi.SetText(window, "卡片标题", "Buy milk!");
        TestUi.SetText(window, "补充说明（可选）", "");
        TestUi.Click(window, TestUi.Button(editor, "保存"));
        TestUi.WaitForSaved(window, view);

        card = Assert.Single(view.WorkspaceForTests.Boards[0].Columns[0].Cards);
        Assert.Equal("Buy milk!", card.Title);
        Assert.Equal("", card.Notes);

        TestUi.Click(window, TestUi.Card(view, "Buy milk!"));
        editor = TestUi.Find<CardEditorDialog>(window);
        TestUi.Click(window, TestUi.Button(editor, "删除"));
        var confirm = TestUi.Find<ConfirmDialog>(window);
        Assert.Contains("Buy milk!", confirm.Message);
        TestUi.Click(window, TestUi.Button(confirm, "删除"));
        TestUi.WaitForSaved(window, view);

        Assert.Empty(view.WorkspaceForTests.Boards[0].Columns[0].Cards);
        Assert.Empty(TestUi.FindAll<CardEditorDialog>(window));
        Assert.Empty(TestUi.FindAll<ConfirmDialog>(window));
        Assert.Contains(TestUi.FindAll<TextBlock>(view), text => text.Text == "暂无卡片");
        Assert.Equal(column.Id, view.WorkspaceForTests.Boards[0].Columns[0].Id);
    }

    [AvaloniaFact]
    public void Columns_can_be_added_renamed_and_deleted_with_prompts_and_confirmation()
    {
        var (window, view) = TestUi.OpenFreshApp();

        TestUi.Click(window, TestUi.Button(window, "＋ 列"));
        var prompt = TestUi.Find<TextPromptDialog>(window);
        TestUi.Click(window, TestUi.Button(prompt, "创建"));
        Assert.Contains(TestUi.FindAll<TextBlock>(prompt), text => text.Text == "名称不能为空。");

        TestUi.SetText(window, "例如：待办", "  Review  ");
        TestUi.Click(window, TestUi.Button(prompt, "创建"));
        TestUi.WaitForSaved(window, view);
        Assert.Equal(new[] { "待办", "进行中", "完成", "Review" },
            view.WorkspaceForTests.Boards[0].Columns.Select(column => column.Title));

        TestUi.Click(window, ColumnButton(view, "Review", "改名"));
        prompt = TestUi.Find<TextPromptDialog>(window);
        TestUi.SetText(window, "输入列名称", "复查");
        TestUi.Click(window, TestUi.Button(prompt, "保存"));
        TestUi.WaitForSaved(window, view);
        Assert.Equal(new[] { "待办", "进行中", "完成", "复查" },
            view.WorkspaceForTests.Boards[0].Columns.Select(column => column.Title));

        TestUi.Click(window, ColumnButton(view, "复查", "删除"));
        var confirm = TestUi.Find<ConfirmDialog>(window);
        Assert.Contains("0 张卡片", confirm.Message);
        TestUi.Click(window, TestUi.Button(confirm, "删除"));
        TestUi.WaitForSaved(window, view);
        Assert.Equal(new[] { "待办", "进行中", "完成" },
            view.WorkspaceForTests.Boards[0].Columns.Select(column => column.Title));
    }

    [AvaloniaFact]
    public void Data_survives_reopen_and_the_window_flushes_on_close()
    {
        TestData.UseFreshFile();
        var (window, view) = TestUi.OpenApp();
        TestUi.Click(window, ColumnButton(view, "待办", "＋ 卡片"));
        TestUi.SetText(window, "卡片标题", "Persisted");
        var editor = TestUi.Find<CardEditorDialog>(window);
        TestUi.Click(window, TestUi.Button(editor, "保存"));
        window.Close();

        var (reopened, secondView) = TestUi.OpenApp();

        Assert.Equal("Persisted", Assert.Single(secondView.WorkspaceForTests.Boards[0].Columns[0].Cards).Title);
        Assert.NotNull(TestUi.Card(reopened, "Persisted"));
    }

    [AvaloniaFact]
    public void A_corrupt_file_is_reported_and_the_default_board_stays_editable()
    {
        var path = TestData.UseNewFile();
        File.WriteAllText(path, "{ nope");
        var (window, view) = TestUi.OpenApp();

        Assert.Contains("备份", view.MessageForTests);
        Assert.Equal(3, view.WorkspaceForTests.Boards[0].Columns.Count);
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!, "workspace.corrupt-*.json"));

        TestUi.Click(window, ColumnButton(view, "待办", "＋ 卡片"));
        TestUi.SetText(window, "卡片标题", "After recovery");
        TestUi.Click(window, TestUi.Button(TestUi.Find<CardEditorDialog>(window), "保存"));
        TestUi.WaitForSaved(window, view);
        Assert.Contains("After recovery", File.ReadAllText(path));
    }

    [AvaloniaFact]
    public void A_save_failure_keeps_the_card_and_the_next_change_retries()
    {
        var directory = TestData.NewDirectory();
        var path = Path.Combine(directory, "workspace.json");
        Directory.CreateDirectory(path);
        Environment.SetEnvironmentVariable(FlowDeckStore.DataPathEnvironmentVariable, path);
        var (window, view) = TestUi.OpenApp();

        TestUi.Click(window, ColumnButton(view, "待办", "＋ 卡片"));
        TestUi.SetText(window, "卡片标题", "Keep me");
        TestUi.Click(window, TestUi.Button(TestUi.Find<CardEditorDialog>(window), "保存"));
        TestUi.WaitUntil(window, () => view.SaveFailedForTests);

        Assert.Equal("Keep me", Assert.Single(view.WorkspaceForTests.Boards[0].Columns[0].Cards).Title);
        Assert.Contains("保存失败", view.SaveStatusForTests);

        Directory.Delete(path, recursive: true);
        TestUi.Click(window, TestUi.Card(view, "Keep me"));
        TestUi.SetText(window, "卡片标题", "Keep me too");
        TestUi.Click(window, TestUi.Button(TestUi.Find<CardEditorDialog>(window), "保存"));
        TestUi.WaitForSaved(window, view);

        Assert.False(view.SaveFailedForTests);
        Assert.Equal("已保存", view.SaveStatusForTests);
        Assert.Contains("Keep me too", File.ReadAllText(path));
    }

    [AvaloniaFact]
    public void Escape_cancels_the_card_editor_and_the_name_prompt()
    {
        var (window, view) = TestUi.OpenFreshApp();

        TestUi.Click(window, ColumnButton(view, "待办", "＋ 卡片"));
        Assert.NotNull(TestUi.Find<CardEditorDialog>(window));
        TestUi.Key(window, PhysicalKey.Escape);
        Assert.Empty(TestUi.FindAll<CardEditorDialog>(window));

        TestUi.Click(window, TestUi.Button(window, "＋ 列"));
        Assert.NotNull(TestUi.Find<TextPromptDialog>(window));
        TestUi.Key(window, PhysicalKey.Escape);
        Assert.Empty(TestUi.FindAll<TextPromptDialog>(window));
    }

    [AvaloniaFact]
    public void Fast_edits_end_with_the_latest_snapshot_on_disk()
    {
        var path = TestData.UseNewFile();
        var (window, view) = TestUi.OpenApp();
        TestUi.Click(window, ColumnButton(view, "待办", "＋ 卡片"));
        TestUi.SetText(window, "卡片标题", "v1");
        TestUi.Click(window, TestUi.Button(TestUi.Find<CardEditorDialog>(window), "保存"));
        TestUi.WaitForSaved(window, view);

        TestUi.Click(window, TestUi.Card(view, "v1"));
        TestUi.SetText(window, "卡片标题", "v2");
        TestUi.Click(window, TestUi.Button(TestUi.Find<CardEditorDialog>(window), "保存"));
        TestUi.Click(window, TestUi.Card(view, "v2"));
        TestUi.SetText(window, "卡片标题", "v3");
        TestUi.Click(window, TestUi.Button(TestUi.Find<CardEditorDialog>(window), "保存"));
        TestUi.Click(window, TestUi.Card(view, "v3"));
        TestUi.SetText(window, "卡片标题", "v4");
        TestUi.Click(window, TestUi.Button(TestUi.Find<CardEditorDialog>(window), "保存"));
        TestUi.WaitForSaved(window, view);

        var text = File.ReadAllText(path);
        Assert.Contains("\"v4\"", text);
        Assert.DoesNotContain("\"v3\"", text);
        Assert.Equal("v4", Assert.Single(view.WorkspaceForTests.Boards[0].Columns[0].Cards).Title);
    }

    private static Button ColumnButton(Control view, string columnTitle, string buttonLabel)
    {
        var column = TestUi.Column(view, columnTitle);
        return TestUi.Button(column, buttonLabel);
    }
}
