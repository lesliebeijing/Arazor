using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using FlowDeck.Components;
using FlowDeck.Models;
using FlowDeck.Services;
using Xunit;

namespace FlowDeck.Tests;

public sealed class DragTests
{
    [AvaloniaFact]
    public void A_card_can_be_dragged_to_the_end_of_its_own_column()
    {
        var (window, view, workspace) = OpenWithCards();
        var cardA = DeckUi.Card(view, "A");
        var todo = DeckUi.Column(view, "待办");

        DeckUi.DragCardTo(window, cardA, TestUi.Center(window, todo));
        DeckUi.WaitForSaved(window, view);

        Assert.Equal(new[] { "B", "A" }, Titles(view, "待办"));
        Assert.Equal("已移动卡片。", view.MessageForTests);
        Assert.Empty(TestUi.FindAll<CardEditorDialog>(window));
        Assert.Equal(workspace.Boards[0].Columns[0].Id, view.WorkspaceForTests.Boards[0].Columns[0].Id);
    }

    [AvaloniaFact]
    public void A_card_can_be_dragged_to_another_column_and_inserted_by_position()
    {
        var (window, view, _) = OpenWithCards();
        var cardB = DeckUi.Card(view, "B");
        var todo = DeckUi.Column(view, "待办");

        DeckUi.DragCardTo(window, cardB, TestUi.Center(window, todo));
        DeckUi.WaitForSaved(window, view);
        Assert.Equal(new[] { "A", "B" }, Titles(view, "待办"));

        var cardA = DeckUi.Card(view, "A");
        var doing = DeckUi.Column(view, "进行中");
        DeckUi.DragCardTo(window, cardA, TestUi.Center(window, doing));
        DeckUi.WaitForSaved(window, view);

        Assert.Equal(new[] { "C", "A" }, Titles(view, "进行中"));
        Assert.Equal(new[] { "B" }, Titles(view, "待办"));
    }

    [AvaloniaFact]
    public void The_drag_shows_a_ghost_and_drop_indicator_and_disables_editing()
    {
        var (window, view, _) = OpenWithCards();
        var cardA = DeckUi.Card(view, "A");
        var doing = DeckUi.Column(view, "进行中");
        var start = TestUi.Center(window, cardA);

        TestUi.MouseDown(window, start);
        TestUi.MouseMove(window, TestUi.Center(window, doing));

        Assert.False(view.IsLoadingForTests);
        Assert.Equal(0.3, cardA.Opacity);
        Assert.Contains("drop-target", doing.Classes);
        Assert.True(TestUi.Find<Border>(window, border => border.Classes.Contains("drop-indicator")).IsVisible);
        Assert.False(TestUi.Button(window, "＋ 列").IsEnabled);
        Assert.False(TestUi.Button(DeckUi.Column(view, "待办"), "改名").IsEnabled);
        Assert.True(TestUi.Find<Border>(window, border => border.Classes.Contains("drag-ghost")).IsVisible);

        TestUi.MouseUp(window, TestUi.Center(window, doing));
        DeckUi.WaitForSaved(window, view);

        Assert.Equal(1, cardA.Opacity);
        Assert.DoesNotContain("drop-target", DeckUi.Column(view, "进行中").Classes);
        Assert.False(TestUi.Find<Border>(window, border => border.Classes.Contains("drag-ghost")).IsEffectivelyVisible);
        Assert.Empty(TestUi.FindAll<CardEditorDialog>(window));
    }

    [AvaloniaFact]
    public void Escape_cancels_the_drag_without_changing_the_board()
    {
        var (window, view, _) = OpenWithCards();
        var cardA = DeckUi.Card(view, "A");
        var doing = DeckUi.Column(view, "进行中");
        var target = TestUi.Center(window, doing);

        TestUi.MouseDown(window, TestUi.Center(window, cardA));
        TestUi.MouseMove(window, target);
        Assert.Contains("drop-target", doing.Classes);
        TestUi.Key(window, PhysicalKey.Escape);

        Assert.Equal(new[] { "A", "B" }, Titles(view, "待办"));
        Assert.Equal(new[] { "C" }, Titles(view, "进行中"));
        Assert.DoesNotContain("drop-target", DeckUi.Column(view, "进行中").Classes);
        Assert.False(TestUi.Find<Border>(window, border => border.Classes.Contains("drag-ghost")).IsEffectivelyVisible);
        TestUi.MouseUp(window, target);

        Assert.Equal(new[] { "A", "B" }, Titles(view, "待办"));
        Assert.Equal("已取消拖拽。", view.MessageForTests);
    }

    [AvaloniaFact]
    public void Dropping_outside_every_column_cancels_the_drag()
    {
        var (window, view, _) = OpenWithCards();
        var cardA = DeckUi.Card(view, "A");
        var header = TestUi.Find<TextBlock>(window, text => text.Text == "FlowDeck");

        TestUi.MouseDown(window, TestUi.Center(window, cardA));
        TestUi.MouseMove(window, TestUi.Center(window, header));
        TestUi.MouseUp(window, TestUi.Center(window, header));
        DeckUi.WaitForSaved(window, view);

        Assert.Equal(new[] { "A", "B" }, Titles(view, "待办"));
        Assert.Equal(new[] { "C" }, Titles(view, "进行中"));
        Assert.Empty(TestUi.FindAll<CardEditorDialog>(window));
    }

    [AvaloniaFact]
    public void Arrow_keys_with_the_command_modifier_move_a_focused_card_and_keep_focus()
    {
        var (window, view, _) = OpenWithCards();
        var cardA = DeckUi.Card(view, "A");
        cardA.Focus();
        TestUi.Settle(window);

        TestUi.Key(window, PhysicalKey.ArrowDown, RawInputModifiers.Control);
        DeckUi.WaitForSaved(window, view);

        Assert.Equal(new[] { "B", "A" }, Titles(view, "待办"));
        var focused = Assert.IsType<Border>(window.FocusManager?.GetFocusedElement());
        Assert.Equal(CardId(view, "A"), Assert.IsType<Guid>(focused.Tag));

        TestUi.Key(window, PhysicalKey.ArrowRight, RawInputModifiers.Control);
        DeckUi.WaitForSaved(window, view);

        Assert.Equal(new[] { "B" }, Titles(view, "待办"));
        Assert.Equal(new[] { "C", "A" }, Titles(view, "进行中"));
        focused = Assert.IsType<Border>(window.FocusManager?.GetFocusedElement());
        Assert.Equal(CardId(view, "A"), Assert.IsType<Guid>(focused.Tag));
    }

    [AvaloniaFact]
    public void A_card_can_be_dragged_up_above_the_first_card()
    {
        var (window, view, _) = OpenWithCards();
        var cardA = DeckUi.Card(view, "A");
        var cardB = DeckUi.Card(view, "B");
        var aboveA = cardA.TranslatePoint(new Point(cardA.Bounds.Width / 2, 2), window);
        Assert.True(aboveA.HasValue);

        DeckUi.DragCardTo(window, cardB, aboveA!.Value);
        DeckUi.WaitForSaved(window, view);

        Assert.Equal(new[] { "B", "A" }, Titles(view, "待办"));
    }

    [AvaloniaFact]
    public void Enter_edits_a_focused_card_and_delete_asks_for_confirmation()
    {
        var (window, view, _) = OpenWithCards();
        var cardA = DeckUi.Card(view, "A");
        cardA.Focus();
        TestUi.Settle(window);

        TestUi.Key(window, PhysicalKey.Enter);
        Assert.NotNull(TestUi.Find<CardEditorDialog>(window));
        TestUi.Key(window, PhysicalKey.Escape);

        cardA = DeckUi.Card(view, "A");
        cardA.Focus();
        TestUi.Settle(window);
        TestUi.Key(window, PhysicalKey.Delete);
        Assert.True(TestUi.HasDialog(window));
        Assert.Equal(new[] { "A", "B" }, Titles(view, "待办"));
    }

    private static (Window Window, MainView View, Workspace Workspace) OpenWithCards()
    {
        var workspace = BoardOps.CreateDefaultWorkspace();
        var board = workspace.Boards[0];
        var todo = board.Columns[0];
        var doing = board.Columns[1];
        workspace = BoardOps.AddCard(workspace, board.Id, todo.Id, Guid.NewGuid(), "A");
        workspace = BoardOps.AddCard(workspace, board.Id, todo.Id, Guid.NewGuid(), "B");
        workspace = BoardOps.AddCard(workspace, board.Id, doing.Id, Guid.NewGuid(), "C");
        var (window, view) = DeckUi.OpenFreshApp();
        view.ShowWorkspaceForTests(workspace);
        TestUi.Settle(window);
        return (window, view, workspace);
    }

    private static string[] Titles(MainView view, string columnTitle)
        => view.WorkspaceForTests.Boards[0].Columns
            .Single(column => column.Title == columnTitle)
            .Cards.Select(card => card.Title).ToArray();

    private static Guid CardId(MainView view, string title)
        => view.WorkspaceForTests.Boards[0].Columns
            .SelectMany(column => column.Cards)
            .Single(card => card.Title == title).Id;
}
