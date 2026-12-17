using FlowDeck.Models;
using FlowDeck.Services;
using Xunit;

namespace FlowDeck.Tests;

public sealed class BoardOpsTests
{
    [Fact]
    public void A_default_workspace_has_one_board_with_three_empty_columns()
    {
        var workspace = BoardOps.CreateDefaultWorkspace();

        var board = Assert.Single(workspace.Boards);
        Assert.Equal("我的看板", board.Title);
        Assert.Equal(new[] { "待办", "进行中", "完成" }, board.Columns.Select(column => column.Title));
        Assert.All(board.Columns, column => Assert.Empty(column.Cards));
    }

    [Fact]
    public void Adding_a_board_gives_it_the_default_columns()
    {
        var workspace = BoardOps.CreateDefaultWorkspace();
        var boardId = Guid.NewGuid();

        var next = BoardOps.AddBoard(workspace, boardId, "  Work  ");

        var board = Assert.Single(next.Boards, item => item.Id == boardId);
        Assert.Equal("Work", board.Title);
        Assert.Equal(3, board.Columns.Count);
        Assert.NotEqual(workspace, next);
    }

    [Fact]
    public void A_blank_title_or_unknown_id_is_a_no_op()
    {
        var workspace = BoardOps.CreateDefaultWorkspace();
        var board = workspace.Boards[0];
        var column = board.Columns[0];
        var unchanged = BoardOps.AddCard(workspace, board.Id, column.Id, Guid.NewGuid(), "   ");

        Assert.Same(workspace, unchanged);
        Assert.Same(workspace, BoardOps.RenameColumn(workspace, board.Id, column.Id, ""));
        Assert.Same(workspace, BoardOps.MoveCard(workspace, board.Id, Guid.NewGuid(), column.Id, 0));
        Assert.Same(workspace, BoardOps.DeleteBoard(workspace, board.Id));
    }

    [Fact]
    public void Card_title_is_trimmed_and_notes_are_kept()
    {
        var (workspace, boardId, columnId) = EmptyBoard();
        var cardId = Guid.NewGuid();

        var next = BoardOps.AddCard(workspace, boardId, columnId, cardId, "  First  ", "  line 1\nline 2");
        var card = Assert.Single(BoardOps.FindColumn(next.Boards[0], columnId)!.Cards);

        Assert.Equal(cardId, card.Id);
        Assert.Equal("First", card.Title);
        Assert.Equal("  line 1\nline 2", card.Notes);
        Assert.Same(next, BoardOps.UpdateCard(next, boardId, cardId, "First", "  line 1\nline 2"));
    }

    [Fact]
    public void Moving_within_a_column_reorders_and_an_equal_index_is_a_no_op()
    {
        var (workspace, boardId, columnId) = WithCards("A", "B", "C");
        var cards = workspace.Boards[0].Columns[0].Cards;
        var a = cards[0];
        var b = cards[1];

        var noOp = BoardOps.MoveCard(workspace, boardId, a.Id, columnId, 0);
        Assert.Same(workspace, noOp);

        var movedDown = BoardOps.MoveCard(workspace, boardId, a.Id, columnId, 1);
        Assert.Equal(new[] { "B", "A", "C" }, Titles(movedDown));

        var movedUp = BoardOps.MoveCard(workspace, boardId, b.Id, columnId, 0);
        Assert.Equal(new[] { "B", "A", "C" }, Titles(movedUp));

        var appended = BoardOps.MoveCard(workspace, boardId, a.Id, columnId, 99);
        Assert.Equal(new[] { "B", "C", "A" }, Titles(appended));
    }

    [Fact]
    public void Moving_across_columns_uses_the_index_after_removal()
    {
        var workspace = BoardOps.CreateDefaultWorkspace();
        var board = workspace.Boards[0];
        var first = board.Columns[0];
        var second = board.Columns[1];
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var c = Guid.NewGuid();
        var d = Guid.NewGuid();
        workspace = BoardOps.AddCard(workspace, board.Id, first.Id, a, "A");
        workspace = BoardOps.AddCard(workspace, board.Id, first.Id, b, "B");
        workspace = BoardOps.AddCard(workspace, board.Id, second.Id, c, "C");
        workspace = BoardOps.AddCard(workspace, board.Id, second.Id, d, "D");

        var moved = BoardOps.MoveCard(workspace, board.Id, b, second.Id, 1);
        var boardAfter = moved.Boards[0];

        Assert.Equal(new[] { "A" }, boardAfter.Columns[0].Cards.Select(card => card.Title));
        Assert.Equal(new[] { "C", "B", "D" }, boardAfter.Columns[1].Cards.Select(card => card.Title));

        var appended = BoardOps.MoveCard(workspace, board.Id, b, second.Id, 99);
        Assert.Equal(new[] { "C", "D", "B" },
            appended.Boards[0].Columns[1].Cards.Select(card => card.Title));
    }

    [Fact]
    public void Direction_moves_stay_inside_the_board()
    {
        var (workspace, boardId, columnId) = WithCards("A", "B");
        var board = workspace.Boards[0];
        var a = board.Columns[0].Cards[0];

        Assert.Same(workspace, BoardOps.MoveCardInDirection(workspace, boardId, a.Id, MoveDirection.Up));
        Assert.Same(workspace, BoardOps.MoveCardInDirection(workspace, boardId, a.Id, MoveDirection.Left));

        var down = BoardOps.MoveCardInDirection(workspace, boardId, a.Id, MoveDirection.Down);
        Assert.Equal(new[] { "B", "A" }, Titles(down));

        var right = BoardOps.MoveCardInDirection(workspace, boardId, a.Id, MoveDirection.Right);
        Assert.Equal(new[] { "A" }, Titles(right, column: 1));
        Assert.Equal(new[] { "B" }, Titles(right, column: 0));
    }

    [Fact]
    public void Deleting_a_column_does_not_touch_the_other_columns()
    {
        var (workspace, boardId, columnId) = WithCards("A");
        var keep = workspace.Boards[0].Columns[1];

        var next = BoardOps.DeleteColumn(workspace, boardId, columnId);

        Assert.Equal(2, next.Boards[0].Columns.Count);
        Assert.DoesNotContain(next.Boards[0].Columns, column => column.Id == columnId);
        Assert.Contains(next.Boards[0].Columns, column => column.Id == keep.Id);
        Assert.Same(workspace, BoardOps.DeleteColumn(workspace, boardId, Guid.NewGuid()));
    }

    private static (Workspace Workspace, Guid BoardId, Guid ColumnId) EmptyBoard()
    {
        var workspace = BoardOps.CreateDefaultWorkspace();
        var board = workspace.Boards[0];
        return (workspace, board.Id, board.Columns[0].Id);
    }

    private static (Workspace Workspace, Guid BoardId, Guid ColumnId) WithCards(params string[] titles)
    {
        var (workspace, boardId, columnId) = EmptyBoard();
        foreach (var title in titles)
            workspace = BoardOps.AddCard(workspace, boardId, columnId, Guid.NewGuid(), title);
        return (workspace, boardId, columnId);
    }

    private static string[] Titles(Workspace workspace, int column = 0)
        => workspace.Boards[0].Columns[column].Cards.Select(card => card.Title).ToArray();
}
