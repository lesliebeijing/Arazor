using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using FlowDeck.Components;
using FlowDeck.Models;
using FlowDeck.Services;
using Xunit;

namespace FlowDeck.Tests;

public sealed class SearchTests
{
    [AvaloniaFact]
    public void Search_matches_titles_and_notes_case_insensitively_and_shows_the_counts()
    {
        var (window, view) = OpenWithSearchableCards();

        TestUi.SetText(window, "搜索卡片…", "GREEN");
        Assert.Equal(new[] { "Beta" }, VisibleCardTitles(view));
        Assert.Contains(TestUi.FindAll<TextBlock>(view), text => text.Text == "3 列 · 匹配 1/3 张");

        TestUi.SetText(window, "搜索卡片…", "alpha");
        Assert.Equal(new[] { "Alpha" }, VisibleCardTitles(view));

        TestUi.SetText(window, "搜索卡片…", "nothing-matches");
        Assert.Empty(VisibleCardTitles(view));
        Assert.Contains(TestUi.FindAll<TextBlock>(view), text => text.Text == "没有匹配的卡片");
        Assert.Equal(3, TestUi.FindAll<Border>(view).Count(border => border.Classes.Contains("board-column") && IsEffectivelyVisible(border)));

        TestUi.SetText(window, "搜索卡片…", "");
        Assert.Equal(new[] { "Alpha", "Beta", "Gamma" }, VisibleCardTitles(view));
    }

    [AvaloniaFact]
    public void Filtering_disables_dragging_and_keyboard_moving_but_not_editing()
    {
        var (window, view) = OpenWithSearchableCards();
        TestUi.SetText(window, "搜索卡片…", "Alpha");
        var card = DeckUi.Card(view, "Alpha");
        var doing = DeckUi.Column(view, "进行中");
        var target = TestUi.Center(window, doing);

        DeckUi.DragCardTo(window, card, target);
        Assert.Equal(new[] { "Alpha", "Beta" }, Titles(view, "待办"));
        Assert.Equal(new[] { "Gamma" }, Titles(view, "进行中"));
        Assert.Empty(TestUi.FindAll<CardEditorDialog>(window));
        Assert.False(TestUi.Button(DeckUi.Column(view, "待办"), "＋ 卡片").IsEnabled);

        card = DeckUi.Card(view, "Alpha");
        card.Focus();
        TestUi.Settle(window);
        TestUi.Key(window, PhysicalKey.ArrowDown, RawInputModifiers.Control);
        Assert.Equal(new[] { "Alpha", "Beta" }, Titles(view, "待办"));
        TestUi.Key(window, PhysicalKey.ArrowRight, RawInputModifiers.Control);
        Assert.Equal(new[] { "Alpha", "Beta" }, Titles(view, "待办"));
        Assert.Equal(new[] { "Gamma" }, Titles(view, "进行中"));

        TestUi.Click(window, DeckUi.Card(view, "Alpha"));
        Assert.NotNull(TestUi.Find<CardEditorDialog>(window));
    }

    private static (Window Window, MainView View) OpenWithSearchableCards()
    {
        var workspace = BoardOps.CreateDefaultWorkspace();
        var board = workspace.Boards[0];
        var todo = board.Columns[0];
        var doing = board.Columns[1];
        workspace = BoardOps.AddCard(workspace, board.Id, todo.Id, Guid.NewGuid(), "Alpha", "first note");
        workspace = BoardOps.AddCard(workspace, board.Id, todo.Id, Guid.NewGuid(), "Beta", "green note");
        workspace = BoardOps.AddCard(workspace, board.Id, doing.Id, Guid.NewGuid(), "Gamma", "BLUE note");
        var (window, view) = DeckUi.OpenFreshApp();
        view.ShowWorkspaceForTests(workspace);
        TestUi.Settle(window);
        return (window, view);
    }

    private static string[] VisibleCardTitles(MainView view)
        => TestUi.FindAll<Border>(view)
            .Where(border => border.Classes.Contains("card") && border.IsEffectivelyVisible)
            .Select(border => TestUi.Descendants(border).OfType<TextBlock>().First().Text ?? "")
            .ToArray();

    private static bool IsEffectivelyVisible(Control control) => control.IsEffectivelyVisible;

    private static string[] Titles(MainView view, string columnTitle)
        => view.WorkspaceForTests.Boards[0].Columns
            .Single(column => column.Title == columnTitle)
            .Cards.Select(card => card.Title).ToArray();

    private static List<BoardCard> Cards(MainView view, string columnTitle)
        => view.WorkspaceForTests.Boards[0].Columns
            .Single(column => column.Title == columnTitle).Cards.ToList();
}
