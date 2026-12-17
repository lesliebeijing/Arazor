namespace FlowDeck.Models;

/// <summary>One card of a column. Immutable: every edit produces a new record.</summary>
public sealed record BoardCard(Guid Id, string Title, string Notes);

/// <summary>One column of a board. Its cards keep their order.</summary>
public sealed record BoardColumn(Guid Id, string Title, IReadOnlyList<BoardCard> Cards);

/// <summary>One board. Its columns keep their order.</summary>
public sealed record Board(Guid Id, string Title, IReadOnlyList<BoardColumn> Columns);

/// <summary>
/// Everything read from and written to the data file. The active board id is page state, not part of the
/// document snapshots kept by undo, so it is deliberately not a member here.
/// </summary>
public sealed record Workspace(IReadOnlyList<Board> Boards);
