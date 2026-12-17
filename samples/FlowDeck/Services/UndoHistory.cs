using FlowDeck.Models;

namespace FlowDeck.Services;

/// <summary>Snapshots of the workspace, newest last. New work clears the redo stack.</summary>
public sealed class UndoHistory
{
    public const int Capacity = 100;

    private readonly List<Workspace> _undo = new();
    private readonly List<Workspace> _redo = new();

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

    public int UndoCount => _undo.Count;

    public int RedoCount => _redo.Count;

    public void Record(Workspace before)
    {
        _redo.Clear();
        _undo.Add(before);
        if (_undo.Count > Capacity) _undo.RemoveAt(0);
    }

    public Workspace? Undo(Workspace current)
    {
        if (_undo.Count == 0) return null;
        var previous = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        _redo.Add(current);
        return previous;
    }

    public Workspace? Redo(Workspace current)
    {
        if (_redo.Count == 0) return null;
        var next = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        _undo.Add(current);
        return next;
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
    }
}
