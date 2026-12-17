using FlowDeck.Services;
using Xunit;

namespace FlowDeck.Tests;

public sealed class UndoHistoryTests
{
    [Fact]
    public void Undo_and_redo_walk_snapshots_and_new_work_clears_redo()
    {
        var first = BoardOps.CreateDefaultWorkspace();
        var second = BoardOps.AddBoard(first, Guid.NewGuid(), "Second");
        var third = BoardOps.AddBoard(second, Guid.NewGuid(), "Third");
        var history = new UndoHistory();

        history.Record(first);
        history.Record(second);
        Assert.True(history.CanUndo);
        Assert.False(history.CanRedo);

        Assert.Same(second, history.Undo(third));
        Assert.True(history.CanRedo);
        Assert.Same(third, history.Redo(second));
        Assert.Same(second, history.Undo(third));

        history.Record(third);
        Assert.False(history.CanRedo);
        Assert.Same(third, history.Undo(second));
    }

    [Fact]
    public void The_oldest_snapshots_are_dropped_at_capacity()
    {
        var history = new UndoHistory();
        var workspace = BoardOps.CreateDefaultWorkspace();
        for (var i = 0; i < UndoHistory.Capacity + 5; i++)
        {
            history.Record(workspace);
            workspace = BoardOps.AddBoard(workspace, Guid.NewGuid(), $"Board {i}");
        }

        Assert.Equal(UndoHistory.Capacity, history.UndoCount);
        var current = workspace;
        while (history.CanUndo) current = history.Undo(current)!;
        Assert.NotNull(current);
        Assert.Equal(6, current.Boards.Count);
        Assert.Null(history.Undo(current));
    }
}
