using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using FlowDeck.Components;
using Xunit;

namespace FlowDeck.Tests;

public sealed class UndoTests
{
    [AvaloniaFact]
    public void Undo_and_redo_buttons_walk_card_and_column_actions()
    {
        var (window, view) = TestUi.OpenFreshApp();
        Assert.False(TestUi.Button(window, "撤销").IsEnabled);
        Assert.False(TestUi.Button(window, "重做").IsEnabled);

        TestUi.Click(window, TestUi.Button(window, "＋ 列"));
        TestUi.SetText(window, "例如：待办", "Later");
        TestUi.Click(window, TestUi.Button(TestUi.Find<TextPromptDialog>(window), "创建"));
        TestUi.WaitForSaved(window, view);
        Assert.Equal(4, view.WorkspaceForTests.Boards[0].Columns.Count);
        Assert.True(TestUi.Button(window, "撤销").IsEnabled);

        TestUi.Click(window, ColumnButton(view, "Later", "＋ 卡片"));
        TestUi.SetText(window, "卡片标题", "One");
        TestUi.Click(window, TestUi.Button(TestUi.Find<CardEditorDialog>(window), "保存"));
        TestUi.WaitForSaved(window, view);
        Assert.Single(Cards(view, "Later"));

        TestUi.Click(window, TestUi.Button(window, "撤销"));
        TestUi.WaitForSaved(window, view);
        Assert.Empty(Cards(view, "Later"));
        Assert.True(TestUi.Button(window, "重做").IsEnabled);

        TestUi.Click(window, TestUi.Button(window, "重做"));
        TestUi.WaitForSaved(window, view);
        Assert.Equal("One", Assert.Single(Cards(view, "Later")).Title);

        TestUi.Click(window, TestUi.Button(window, "撤销"));
        TestUi.WaitForSaved(window, view);
        TestUi.Click(window, TestUi.Button(window, "撤销"));
        TestUi.WaitForSaved(window, view);
        Assert.Equal(3, view.WorkspaceForTests.Boards[0].Columns.Count);

        TestUi.Click(window, TestUi.Button(window, "重做"));
        TestUi.WaitForSaved(window, view);
        TestUi.Click(window, TestUi.Button(window, "重做"));
        TestUi.WaitForSaved(window, view);
        Assert.Equal("One", Assert.Single(Cards(view, "Later")).Title);

        TestUi.Click(window, TestUi.Button(window, "撤销"));
        TestUi.WaitForSaved(window, view);
        Assert.True(TestUi.Button(window, "重做").IsEnabled);
        TestUi.Click(window, ColumnButton(view, "Later", "改名"));
        TestUi.SetText(window, "输入列名称", "Renamed");
        TestUi.Click(window, TestUi.Button(TestUi.Find<TextPromptDialog>(window), "保存"));
        TestUi.WaitForSaved(window, view);
        Assert.False(TestUi.Button(window, "重做").IsEnabled);
        Assert.Equal("Renamed", view.WorkspaceForTests.Boards[0].Columns[3].Title);
    }

    [AvaloniaFact]
    public void Command_shortcuts_undo_redo_and_focus_search_without_stealing_text_undo()
    {
        var (window, view) = TestUi.OpenFreshApp();
        TestUi.Click(window, ColumnButton(view, "待办", "＋ 卡片"));
        TestUi.SetText(window, "卡片标题", "Shortcut");
        TestUi.Click(window, TestUi.Button(TestUi.Find<CardEditorDialog>(window), "保存"));
        TestUi.WaitForSaved(window, view);

        TestUi.Card(view, "Shortcut").Focus();
        TestUi.Settle(window);
        TestUi.Key(window, PhysicalKey.Z, RawInputModifiers.Control);
        TestUi.WaitForSaved(window, view);
        Assert.Empty(Cards(view, "待办"));

        TestUi.Key(window, PhysicalKey.Z, RawInputModifiers.Control | RawInputModifiers.Shift);
        TestUi.WaitForSaved(window, view);
        Assert.Single(Cards(view, "待办"));

        TestUi.Card(view, "Shortcut").Focus();
        TestUi.Settle(window);
        TestUi.Key(window, PhysicalKey.Z, RawInputModifiers.Control);
        TestUi.WaitForSaved(window, view);
        TestUi.Key(window, PhysicalKey.Y, RawInputModifiers.Control);
        TestUi.WaitForSaved(window, view);
        Assert.Single(Cards(view, "待办"));

        TestUi.Key(window, PhysicalKey.F, RawInputModifiers.Control);
        Assert.Same(view.SearchBox, window.FocusManager?.GetFocusedElement());

        TestUi.SetText(window, "搜索卡片…", "Shortcut");
        TestUi.Key(window, PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Single(Cards(view, "待办"));
        Assert.True(TestUi.Button(window, "撤销").IsEnabled);
    }

    private static Button ColumnButton(Control view, string columnTitle, string buttonLabel)
    {
        var column = TestUi.Column(view, columnTitle);
        return TestUi.Button(column, buttonLabel);
    }

    private static List<FlowDeck.Models.BoardCard> Cards(MainView view, string columnTitle)
        => view.WorkspaceForTests.Boards[0].Columns
            .Single(column => column.Title == columnTitle).Cards.ToList();
}
