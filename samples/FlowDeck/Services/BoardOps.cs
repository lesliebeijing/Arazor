using FlowDeck.Models;

namespace FlowDeck.Services;

public enum MoveDirection
{
    Up,
    Down,
    Left,
    Right,
}

/// <summary>
/// Pure changes to a workspace. Invalid ids, blank titles and moves that leave the order untouched return the
/// same instance, so callers can tell a no-op from a change without comparing snapshots.
/// </summary>
public static class BoardOps
{
    public static Workspace CreateDefaultWorkspace()
    {
        var board = CreateBoard(Guid.NewGuid(), "我的看板");
        return new Workspace(new[] { board });
    }

    public static Board CreateBoard(Guid id, string title)
        => new(id, title, CreateDefaultColumns());

    public static Workspace AddBoard(Workspace workspace, Guid boardId, string title)
    {
        var clean = CleanTitle(title);
        if (clean.Length == 0 || FindBoardIndex(workspace, boardId) >= 0) return workspace;

        var boards = workspace.Boards.ToArray();
        var next = new Board[boards.Length + 1];
        boards.CopyTo(next, 0);
        next[boards.Length] = CreateBoard(boardId, clean);
        return new Workspace(next);
    }

    public static Workspace RenameBoard(Workspace workspace, Guid boardId, string title)
    {
        var clean = CleanTitle(title);
        var index = FindBoardIndex(workspace, boardId);
        if (clean.Length == 0 || index < 0) return workspace;

        var board = workspace.Boards[index];
        if (board.Title == clean) return workspace;

        var boards = workspace.Boards.ToArray();
        boards[index] = board with { Title = clean };
        return new Workspace(boards);
    }

    public static Workspace DeleteBoard(Workspace workspace, Guid boardId)
    {
        var index = FindBoardIndex(workspace, boardId);
        // A workspace always keeps at least one board; deleting the last one is a no-op.
        if (index < 0 || workspace.Boards.Count <= 1) return workspace;

        var boards = new Board[workspace.Boards.Count - 1];
        for (int i = 0, j = 0; i < workspace.Boards.Count; i++)
        {
            if (i == index) continue;
            boards[j++] = workspace.Boards[i];
        }
        return new Workspace(boards);
    }

    public static Workspace AddColumn(Workspace workspace, Guid boardId, Guid columnId, string title)
    {
        var clean = CleanTitle(title);
        var boardIndex = FindBoardIndex(workspace, boardId);
        if (clean.Length == 0 || boardIndex < 0 || FindColumn(workspace.Boards[boardIndex], columnId) != null) return workspace;

        var board = workspace.Boards[boardIndex];
        var columns = new BoardColumn[board.Columns.Count + 1];
        for (var i = 0; i < board.Columns.Count; i++) columns[i] = board.Columns[i];
        columns[board.Columns.Count] = new BoardColumn(columnId, clean, Array.Empty<BoardCard>());
        return ReplaceBoard(workspace, boardIndex, board with { Columns = columns });
    }

    public static Workspace RenameColumn(Workspace workspace, Guid boardId, Guid columnId, string title)
    {
        var clean = CleanTitle(title);
        var boardIndex = FindBoardIndex(workspace, boardId);
        if (clean.Length == 0 || boardIndex < 0) return workspace;

        var board = workspace.Boards[boardIndex];
        var columnIndex = FindColumnIndex(board, columnId);
        if (columnIndex < 0) return workspace;

        var column = board.Columns[columnIndex];
        if (column.Title == clean) return workspace;

        var columns = board.Columns.ToArray();
        columns[columnIndex] = column with { Title = clean };
        return ReplaceBoard(workspace, boardIndex, board with { Columns = columns });
    }

    public static Workspace DeleteColumn(Workspace workspace, Guid boardId, Guid columnId)
    {
        var boardIndex = FindBoardIndex(workspace, boardId);
        if (boardIndex < 0) return workspace;

        var board = workspace.Boards[boardIndex];
        var columnIndex = FindColumnIndex(board, columnId);
        if (columnIndex < 0) return workspace;

        var columns = new BoardColumn[board.Columns.Count - 1];
        for (int i = 0, j = 0; i < board.Columns.Count; i++)
        {
            if (i == columnIndex) continue;
            columns[j++] = board.Columns[i];
        }
        return ReplaceBoard(workspace, boardIndex, board with { Columns = columns });
    }

    public static Workspace AddCard(
        Workspace workspace, Guid boardId, Guid columnId, Guid cardId, string title, string? notes = null)
    {
        var clean = CleanTitle(title);
        var boardIndex = FindBoardIndex(workspace, boardId);
        if (clean.Length == 0 || boardIndex < 0 || FindCard(workspace, cardId) != null) return workspace;

        var board = workspace.Boards[boardIndex];
        var columnIndex = FindColumnIndex(board, columnId);
        if (columnIndex < 0) return workspace;

        var column = board.Columns[columnIndex];
        var cards = new BoardCard[column.Cards.Count + 1];
        for (var i = 0; i < column.Cards.Count; i++) cards[i] = column.Cards[i];
        cards[column.Cards.Count] = new BoardCard(cardId, clean, notes ?? "");

        var columns = board.Columns.ToArray();
        columns[columnIndex] = column with { Cards = cards };
        return ReplaceBoard(workspace, boardIndex, board with { Columns = columns });
    }

    public static Workspace UpdateCard(
        Workspace workspace, Guid boardId, Guid cardId, string title, string? notes)
    {
        var clean = CleanTitle(title);
        var boardIndex = FindBoardIndex(workspace, boardId);
        if (clean.Length == 0 || boardIndex < 0) return workspace;

        var board = workspace.Boards[boardIndex];
        var nextNotes = notes ?? "";
        for (var columnIndex = 0; columnIndex < board.Columns.Count; columnIndex++)
        {
            var column = board.Columns[columnIndex];
            var cardIndex = FindCardIndex(column, cardId);
            if (cardIndex < 0) continue;

            var card = column.Cards[cardIndex];
            if (card.Title == clean && card.Notes == nextNotes) return workspace;

            var cards = column.Cards.ToArray();
            cards[cardIndex] = card with { Title = clean, Notes = nextNotes };
            var columns = board.Columns.ToArray();
            columns[columnIndex] = column with { Cards = cards };
            return ReplaceBoard(workspace, boardIndex, board with { Columns = columns });
        }
        return workspace;
    }

    public static Workspace DeleteCard(Workspace workspace, Guid boardId, Guid columnId, Guid cardId)
    {
        var boardIndex = FindBoardIndex(workspace, boardId);
        if (boardIndex < 0) return workspace;

        var board = workspace.Boards[boardIndex];
        var columnIndex = FindColumnIndex(board, columnId);
        if (columnIndex < 0) return workspace;

        var column = board.Columns[columnIndex];
        var cardIndex = FindCardIndex(column, cardId);
        if (cardIndex < 0) return workspace;

        var cards = new BoardCard[column.Cards.Count - 1];
        for (int i = 0, j = 0; i < column.Cards.Count; i++)
        {
            if (i == cardIndex) continue;
            cards[j++] = column.Cards[i];
        }

        var columns = board.Columns.ToArray();
        columns[columnIndex] = column with { Cards = cards };
        return ReplaceBoard(workspace, boardIndex, board with { Columns = columns });
    }

    /// <summary>
    /// Moves a card so that it ends up before the card that is at <paramref name="insertionIndex"/> in the target
    /// column after the moved card itself has been removed. An index past the end appends.
    /// </summary>
    public static Workspace MoveCard(
        Workspace workspace, Guid boardId, Guid cardId, Guid targetColumnId, int insertionIndex)
    {
        var boardIndex = FindBoardIndex(workspace, boardId);
        if (boardIndex < 0) return workspace;

        var board = workspace.Boards[boardIndex];
        var sourceColumnIndex = -1;
        var sourceCardIndex = -1;
        for (var i = 0; i < board.Columns.Count && sourceColumnIndex < 0; i++)
        {
            var cardIndex = FindCardIndex(board.Columns[i], cardId);
            if (cardIndex < 0) continue;
            sourceColumnIndex = i;
            sourceCardIndex = cardIndex;
        }
        if (sourceColumnIndex < 0) return workspace;

        var targetColumnIndex = FindColumnIndex(board, targetColumnId);
        if (targetColumnIndex < 0) return workspace;

        var sourceColumn = board.Columns[sourceColumnIndex];
        var targetColumn = board.Columns[targetColumnIndex];
        var card = sourceColumn.Cards[sourceCardIndex];
        var remaining = RemoveAt(sourceColumn.Cards, sourceCardIndex);

        var columns = board.Columns.ToArray();
        if (sourceColumnIndex == targetColumnIndex)
        {
            var index = Math.Clamp(insertionIndex, 0, remaining.Count);
            if (index == sourceCardIndex) return workspace;
            columns[sourceColumnIndex] = sourceColumn with { Cards = InsertAt(remaining, index, card) };
        }
        else
        {
            var index = Math.Clamp(insertionIndex, 0, targetColumn.Cards.Count);
            columns[sourceColumnIndex] = sourceColumn with { Cards = remaining };
            columns[targetColumnIndex] = targetColumn with { Cards = InsertAt(targetColumn.Cards, index, card) };
        }

        return ReplaceBoard(workspace, boardIndex, board with { Columns = columns });
    }

    /// <summary>One keyboard nudge: up/down inside the column, left/right to the same place in the neighbour.</summary>
    public static Workspace MoveCardInDirection(
        Workspace workspace, Guid boardId, Guid cardId, MoveDirection direction)
    {
        var boardIndex = FindBoardIndex(workspace, boardId);
        if (boardIndex < 0) return workspace;

        var board = workspace.Boards[boardIndex];
        for (var columnIndex = 0; columnIndex < board.Columns.Count; columnIndex++)
        {
            var column = board.Columns[columnIndex];
            var cardIndex = FindCardIndex(column, cardId);
            if (cardIndex < 0) continue;

            switch (direction)
            {
                case MoveDirection.Up:
                    if (cardIndex == 0) return workspace;
                    return MoveCard(workspace, boardId, cardId, column.Id, cardIndex - 1);
                case MoveDirection.Down:
                    if (cardIndex == column.Cards.Count - 1) return workspace;
                    return MoveCard(workspace, boardId, cardId, column.Id, cardIndex + 1);
                case MoveDirection.Left:
                    if (columnIndex == 0) return workspace;
                    return MoveCard(workspace, boardId, cardId, board.Columns[columnIndex - 1].Id, cardIndex);
                case MoveDirection.Right:
                    if (columnIndex == board.Columns.Count - 1) return workspace;
                    return MoveCard(workspace, boardId, cardId, board.Columns[columnIndex + 1].Id, cardIndex);
                default:
                    return workspace;
            }
        }
        return workspace;
    }

    public static Board? FindBoard(Workspace workspace, Guid boardId)
        => FindBoardIndex(workspace, boardId) is var index && index >= 0 ? workspace.Boards[index] : null;

    public static BoardColumn? FindColumn(Board board, Guid columnId)
    {
        var index = FindColumnIndex(board, columnId);
        return index < 0 ? null : board.Columns[index];
    }

    public static BoardCard? FindCard(Workspace workspace, Guid cardId)
    {
        foreach (var board in workspace.Boards)
        foreach (var column in board.Columns)
        foreach (var card in column.Cards)
            if (card.Id == cardId) return card;
        return null;
    }

    private static BoardColumn[] CreateDefaultColumns()
    {
        return new[]
        {
            new BoardColumn(Guid.NewGuid(), "待办", Array.Empty<BoardCard>()),
            new BoardColumn(Guid.NewGuid(), "进行中", Array.Empty<BoardCard>()),
            new BoardColumn(Guid.NewGuid(), "完成", Array.Empty<BoardCard>()),
        };
    }

    private static string CleanTitle(string? title) => title?.Trim() ?? "";

    private static int FindBoardIndex(Workspace workspace, Guid boardId)
    {
        for (var i = 0; i < workspace.Boards.Count; i++)
            if (workspace.Boards[i].Id == boardId) return i;
        return -1;
    }

    private static int FindColumnIndex(Board board, Guid columnId)
    {
        for (var i = 0; i < board.Columns.Count; i++)
            if (board.Columns[i].Id == columnId) return i;
        return -1;
    }

    private static int FindCardIndex(BoardColumn column, Guid cardId)
    {
        for (var i = 0; i < column.Cards.Count; i++)
            if (column.Cards[i].Id == cardId) return i;
        return -1;
    }

    private static Workspace ReplaceBoard(Workspace workspace, int boardIndex, Board board)
    {
        var boards = workspace.Boards.ToArray();
        boards[boardIndex] = board;
        return new Workspace(boards);
    }

    private static IReadOnlyList<BoardCard> RemoveAt(IReadOnlyList<BoardCard> cards, int index)
    {
        if (cards.Count == 1) return Array.Empty<BoardCard>();
        var next = new BoardCard[cards.Count - 1];
        for (int i = 0, j = 0; i < cards.Count; i++)
        {
            if (i == index) continue;
            next[j++] = cards[i];
        }
        return next;
    }

    private static IReadOnlyList<BoardCard> InsertAt(IReadOnlyList<BoardCard> cards, int index, BoardCard card)
    {
        var next = new BoardCard[cards.Count + 1];
        for (int i = 0; i < index; i++) next[i] = cards[i];
        next[index] = card;
        for (int i = index; i < cards.Count; i++) next[i + 1] = cards[i];
        return next;
    }
}
