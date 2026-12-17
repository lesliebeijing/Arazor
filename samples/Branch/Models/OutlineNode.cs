using Arazor.Runtime;

namespace Branch.Models;

/// <summary>A node in the outline. Title/Expanded are signals so a recursive view follows edits;
/// Children is a ReactiveList so structure changes rerender only the affected subtree.</summary>
public sealed class OutlineNode
{
    private readonly Signal<string> _title;
    private readonly Signal<bool> _expanded;
    private readonly Signal<bool> _isSelected;
    private Action? _onChanged;

    public OutlineNode(
        Guid? id = null,
        string title = "",
        bool expanded = true,
        IEnumerable<OutlineNode>? children = null)
    {
        Id = id ?? Guid.NewGuid();
        _title = new(title);
        _expanded = new(expanded);
        _isSelected = new(false);
        Children = new ReactiveList<OutlineNode>();
        if (children == null) return;
        foreach (var child in children)
        {
            child.Parent = this;
            Children.Add(child);
        }
    }

    public Guid Id { get; }

    public string Title
    {
        get => _title.Value;
        set
        {
            if (_title.Value == value) return;
            _title.Value = value;
            _onChanged?.Invoke();
        }
    }

    public bool Expanded
    {
        get => _expanded.Value;
        set
        {
            if (_expanded.Value == value) return;
            _expanded.Value = value;
            _onChanged?.Invoke();
        }
    }

    public bool IsSelected
    {
        get => _isSelected.Value;
        internal set => _isSelected.Value = value;
    }

    public ReactiveList<OutlineNode> Children { get; }

    public OutlineNode? Parent { get; internal set; }

    internal void SetChangeCallback(Action? callback) => _onChanged = callback;
}
