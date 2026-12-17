using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using FlowDeck.Models;
using Xunit;

namespace FlowDeck.Tests;

public sealed class BoardRenderTests
{
    [AvaloniaFact]
    public void Columns_and_cards_render_inside_the_active_board()
    {
        var boardId = Guid.NewGuid();
        var firstColumnId = Guid.NewGuid();
        var secondColumnId = Guid.NewGuid();
        var cardA = new BoardCard(Guid.NewGuid(), "Alpha", "First notes");
        var cardB = new BoardCard(Guid.NewGuid(), "Beta", "");
        var workspace = new Workspace(new[]
        {
            new Board(boardId, "测试看板", new[]
            {
                new BoardColumn(firstColumnId, "待办", new[] { cardA, cardB }),
                new BoardColumn(secondColumnId, "进行中", Array.Empty<BoardCard>()),
            }),
        });
        var (window, view) = TestUi.OpenFreshApp();

        view.ShowWorkspaceForTests(workspace);
        TestUi.Settle(window);

        Assert.Equal(2, TestUi.FindAll<Border>(view).Count(border => border.Classes.Contains("board-column")));
        var cards = TestUi.FindAll<Border>(view).Where(border => border.Classes.Contains("card")).ToArray();
        Assert.Equal(2, cards.Length);
        Assert.Equal(new[] { cardA.Id, cardB.Id }, cards.Select(card => Assert.IsType<Guid>(card.Tag)).ToArray());
        var texts = TestUi.FindAll<TextBlock>(view).Select(text => text.Text).ToArray();
        Assert.Contains("Alpha", texts);
        Assert.Contains("Beta", texts);
        Assert.Contains("First notes", texts);
        Assert.Contains("测试看板", texts);
    }

    [AvaloniaFact]
    public void A_keyed_card_row_survives_a_change_in_another_column()
    {
        var boardId = Guid.NewGuid();
        var firstColumnId = Guid.NewGuid();
        var secondColumnId = Guid.NewGuid();
        var cardA = new BoardCard(Guid.NewGuid(), "Alpha", "");
        var cardB = new BoardCard(Guid.NewGuid(), "Beta", "");
        var untouched = new BoardCard(Guid.NewGuid(), "Gamma", "");
        var original = new Board(boardId, "看板", new[]
        {
            new BoardColumn(firstColumnId, "待办", new[] { cardA, cardB }),
            new BoardColumn(secondColumnId, "进行中", new[] { untouched }),
        });
        var changed = original with
        {
            Columns = new[]
            {
                new BoardColumn(firstColumnId, "待办", new[] { cardB, cardA }),
                original.Columns[1],
            },
        };
        var (window, view) = TestUi.OpenFreshApp();

        view.ShowWorkspaceForTests(new Workspace(new[] { original }));
        TestUi.Settle(window);
        var gammaBefore = CardControl(view, untouched.Id);

        view.ShowWorkspaceForTests(new Workspace(new[] { changed }));
        TestUi.Settle(window);

        // The second column and its card were not replaced, so both keyed rows stay the same controls.
        Assert.Same(gammaBefore, CardControl(view, untouched.Id));
        var cards = TestUi.FindAll<Border>(view).Where(border => border.Classes.Contains("card")).ToArray();
        Assert.Equal(3, cards.Length);
    }

    private static Border CardControl(Control root, Guid cardId)
        => Assert.Single(TestUi.FindAll<Border>(root), border =>
            border.Classes.Contains("card") && border.Tag is Guid id && id == cardId);
}
