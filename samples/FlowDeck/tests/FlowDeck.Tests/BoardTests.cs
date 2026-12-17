using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using FlowDeck.Components;
using FlowDeck.Services;
using Xunit;

namespace FlowDeck.Tests;

public sealed class BoardTests
{
    [AvaloniaFact]
    public void Boards_can_be_added_switched_renamed_deleted_and_undo_restores_them()
    {
        var (window, view) = TestUi.OpenFreshApp();
        Assert.False(TestUi.Button(window, "删除看板").IsEnabled);

        TestUi.Click(window, TestUi.Button(window, "＋ 看板"));
        TestUi.SetText(window, "例如：工作", "Work");
        TestUi.Click(window, TestUi.Button(TestUi.Find<TextPromptDialog>(window), "创建"));
        TestUi.WaitForSaved(window, view);

        Assert.Equal(2, view.WorkspaceForTests.Boards.Count);
        Assert.Contains("active", TestUi.BoardTab(view, "Work").Classes);
        Assert.True(TestUi.Button(window, "删除看板").IsEnabled);
        Assert.Equal(3, view.WorkspaceForTests.Boards.Single(board => board.Title == "Work").Columns.Count);

        TestUi.Click(window, TestUi.Button(TestUi.Column(view, "待办"), "＋ 卡片"));
        TestUi.SetText(window, "卡片标题", "Work card");
        TestUi.Click(window, TestUi.Button(TestUi.Find<CardEditorDialog>(window), "保存"));
        TestUi.WaitForSaved(window, view);
        Assert.Equal("Work card", Assert.Single(view.WorkspaceForTests.Boards
            .Single(board => board.Title == "Work").Columns[0].Cards).Title);

        TestUi.Click(window, TestUi.BoardTab(view, "我的看板"));
        TestUi.WaitForSaved(window, view);
        Assert.Contains("active", TestUi.BoardTab(view, "我的看板").Classes);
        Assert.DoesNotContain(TestUi.FindAll<Border>(view), border => border.Classes.Contains("card") &&
            TestUi.Descendants(border).OfType<TextBlock>().Any(text => text.Text == "Work card"));

        TestUi.Click(window, TestUi.BoardTab(view, "Work"));
        TestUi.WaitForSaved(window, view);
        Assert.NotNull(TestUi.Card(view, "Work card"));

        TestUi.Click(window, TestUi.Button(window, "重命名看板"));
        TestUi.SetText(window, "输入看板名称", "Personal");
        TestUi.Click(window, TestUi.Button(TestUi.Find<TextPromptDialog>(window), "保存"));
        TestUi.WaitForSaved(window, view);
        Assert.DoesNotContain(TestUi.FindAll<Button>(view), button => button.Classes.Contains("board-tab") &&
            button.Content is string text && text == "Work");
        Assert.Contains("active", TestUi.BoardTab(view, "Personal").Classes);

        TestUi.Click(window, TestUi.Button(window, "删除看板"));
        var confirm = TestUi.Find<ConfirmDialog>(window);
        Assert.Contains("Personal", confirm.Message);
        TestUi.Click(window, TestUi.Button(confirm, "删除"));
        TestUi.WaitForSaved(window, view);

        Assert.Single(view.WorkspaceForTests.Boards);
        Assert.False(TestUi.Button(window, "删除看板").IsEnabled);
        Assert.Contains("active", TestUi.BoardTab(view, "我的看板").Classes);

        TestUi.Click(window, TestUi.Button(window, "撤销"));
        TestUi.WaitForSaved(window, view);
        Assert.Equal(2, view.WorkspaceForTests.Boards.Count);
        Assert.NotNull(TestUi.BoardTab(view, "Personal"));
        Assert.Contains("active", TestUi.BoardTab(view, "我的看板").Classes);
        Assert.NotEqual(view.WorkspaceForTests.Boards[1].Id, view.ActiveBoardIdForTests);
    }

    [AvaloniaFact]
    public void The_active_board_and_all_boards_survive_reopen()
    {
        TestData.UseFreshFile();
        var (window, view) = TestUi.OpenApp();
        TestUi.Click(window, TestUi.Button(window, "＋ 看板"));
        TestUi.SetText(window, "例如：工作", "Work");
        TestUi.Click(window, TestUi.Button(TestUi.Find<TextPromptDialog>(window), "创建"));
        TestUi.WaitForSaved(window, view);
        TestUi.Click(window, TestUi.Button(TestUi.Column(view, "待办"), "＋ 卡片"));
        TestUi.SetText(window, "卡片标题", "Task");
        TestUi.Click(window, TestUi.Button(TestUi.Find<CardEditorDialog>(window), "保存"));
        TestUi.WaitForSaved(window, view);
        TestUi.Click(window, TestUi.BoardTab(view, "我的看板"));
        TestUi.WaitForSaved(window, view);
        window.Close();

        var (reopened, secondView) = TestUi.OpenApp();

        Assert.Equal(2, secondView.WorkspaceForTests.Boards.Count);
        Assert.Contains("active", TestUi.BoardTab(secondView, "我的看板").Classes);
        Assert.Empty(secondView.WorkspaceForTests.Boards
            .Single(board => board.Title == "我的看板").Columns[0].Cards);
        TestUi.Click(reopened, TestUi.BoardTab(secondView, "Work"));
        TestUi.WaitForSaved(reopened, secondView);
        Assert.NotNull(TestUi.Card(secondView, "Task"));
    }

    [AvaloniaFact]
    public void Switching_boards_clears_the_search_filter()
    {
        var workspace = BoardOps.CreateDefaultWorkspace();
        var board = workspace.Boards[0];
        workspace = BoardOps.AddCard(workspace, board.Id, board.Columns[0].Id, Guid.NewGuid(), "Alpha", "");
        workspace = BoardOps.AddBoard(workspace, Guid.NewGuid(), "Other");
        var (window, view) = TestUi.OpenFreshApp();
        view.ShowWorkspaceForTests(workspace);
        TestUi.Settle(window);
        TestUi.SetText(window, "搜索卡片…", "Alpha");
        Assert.Equal("Alpha", view.SearchBox?.Text);

        TestUi.Click(window, TestUi.BoardTab(view, "Other"));
        TestUi.WaitForSaved(window, view);

        Assert.Equal("", view.SearchBox?.Text);
        Assert.Equal("Other", view.WorkspaceForTests.Boards
            .Single(item => item.Id == view.ActiveBoardIdForTests).Title);
        Assert.DoesNotContain(TestUi.FindAll<Border>(view), border => border.Classes.Contains("card"));
    }
}
