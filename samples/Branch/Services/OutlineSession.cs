using Arazor.Runtime;
using Branch.Models;

namespace Branch.Services;

/// <summary>Owns one editable outline and every structural operation on it.</summary>
public sealed class OutlineSession
{
    public const string NewNodeTitle = "新条目";

    public OutlineSession(string documentPath, IEnumerable<OutlineNode>? roots = null)
    {
        DocumentPath = documentPath;
        Roots = new ReactiveList<OutlineNode>();
        if (roots != null)
        {
            foreach (var root in roots) Roots.Add(root);
        }
        foreach (var root in Roots) Attach(root, null);

        if (Roots.Count > 0)
        {
            Select(Roots[0]);
            RequestFocus(Roots[0], selectAll: false);
        }
    }

    public string DocumentPath { get; set; }

    public ReactiveList<OutlineNode> Roots { get; }

    public Signal<OutlineNode?> Selected { get; } = new(null);

    public Signal<bool> Dirty { get; } = new(false);

    public Signal<int> Revision { get; } = new(0);

    public Signal<NodeFocusRequest?> FocusRequested { get; } = new(null);

    /// <summary>How many OutlineNodeView components currently exist for this session (diagnostic for tests).</summary>
    public int LiveNodeViews { get; private set; }

    public int NodeViewsMounted { get; private set; }

    public int NodeViewsUnmounted { get; private set; }

    public void NodeViewMounted()
    {
        LiveNodeViews++;
        NodeViewsMounted++;
    }

    public void NodeViewUnmounted()
    {
        LiveNodeViews--;
        NodeViewsUnmounted++;
    }

    public void MarkChanged()
    {
        Dirty.Value = true;
        Revision.Value = Revision.Value + 1;
    }

    public void MarkSaved() => Dirty.Value = false;

    public void Select(OutlineNode? node)
    {
        if (node != null && !IsInTree(node)) return;
        var previous = Selected.Value;
        if (ReferenceEquals(previous, node)) return;
        if (previous != null) previous.IsSelected = false;
        if (node != null) node.IsSelected = true;
        Selected.Value = node;
    }

    public void RequestFocus(OutlineNode? node, bool selectAll = false)
        => FocusRequested.Value = node == null ? null : new NodeFocusRequest(node, selectAll);

    public void ConsumeFocusRequest(NodeFocusRequest request)
    {
        if (ReferenceEquals(FocusRequested.Value, request)) FocusRequested.Value = null;
    }

    public OutlineNode AddSiblingAfter(OutlineNode node)
    {
        var siblings = SiblingsOf(node);
        if (siblings == null) return node;
        var index = siblings.IndexOf(node);
        if (index < 0) return node;

        var added = NewNode(node.Parent);
        Attach(added, node.Parent);
        siblings.Insert(index + 1, added);
        MarkChanged();
        Select(added);
        RequestFocus(added, selectAll: true);
        return added;
    }

    public OutlineNode AddChild(OutlineNode node)
    {
        if (!IsInTree(node)) return node;
        var added = NewNode(node);
        Attach(added, node);
        node.Children.Add(added);
        if (!node.Expanded) node.Expanded = true;
        MarkChanged();
        Select(added);
        RequestFocus(added, selectAll: true);
        return added;
    }

    public OutlineNode AddTopLevel()
    {
        var added = NewNode(null);
        Attach(added, null);
        Roots.Add(added);
        MarkChanged();
        Select(added);
        RequestFocus(added, selectAll: true);
        return added;
    }

    public bool CanIndent(OutlineNode? node)
    {
        if (node == null) return false;
        var siblings = SiblingsOf(node);
        if (siblings == null) return false;
        return siblings.IndexOf(node) > 0;
    }

    public bool Indent(OutlineNode node)
    {
        if (!CanIndent(node)) return false;
        var siblings = SiblingsOf(node)!;
        var index = siblings.IndexOf(node);
        var newParent = siblings[index - 1];

        siblings.RemoveAt(index);
        node.Parent = newParent;
        newParent.Children.Add(node);
        if (!newParent.Expanded) newParent.Expanded = true;
        MarkChanged();
        Select(node);
        RequestFocus(node);
        return true;
    }

    public bool CanOutdent(OutlineNode? node) => node?.Parent != null;

    public bool Outdent(OutlineNode node)
    {
        if (node.Parent is not { } parent) return false;
        var grandParent = parent.Parent;
        var siblings = SiblingsOf(parent);
        if (siblings == null) return false;
        var parentIndex = siblings.IndexOf(parent);
        if (parentIndex < 0) return false;

        parent.Children.Remove(node);
        node.Parent = grandParent;
        siblings.Insert(parentIndex + 1, node);
        MarkChanged();
        Select(node);
        RequestFocus(node);
        return true;
    }

    public bool CanMoveUp(OutlineNode? node) => IndexInSiblings(node) > 0;

    public bool CanMoveDown(OutlineNode? node)
    {
        if (node == null) return false;
        var siblings = SiblingsOf(node);
        if (siblings == null) return false;
        var index = siblings.IndexOf(node);
        return index >= 0 && index < siblings.Count - 1;
    }

    public bool MoveUp(OutlineNode node) => MoveBy(node, -1);

    public bool MoveDown(OutlineNode node) => MoveBy(node, 1);

    public bool CanDelete(OutlineNode? node) => node != null && IsInTree(node);

    public bool Delete(OutlineNode node)
    {
        var siblings = SiblingsOf(node);
        if (siblings == null) return false;
        var index = siblings.IndexOf(node);
        if (index < 0) return false;

        var parent = node.Parent;
        var selected = Selected.Value;
        var selectionInside = selected != null && (ReferenceEquals(selected, node) || IsDescendant(selected, node));

        Detach(node);
        siblings.RemoveAt(index);
        node.Parent = null;
        MarkChanged();

        if (selectionInside)
        {
            OutlineNode? next = null;
            if (siblings.Count > 0)
            {
                if (index < siblings.Count) next = siblings[index];
                else if (index - 1 >= 0) next = siblings[index - 1];
            }
            next ??= parent;
            Select(next);
            RequestFocus(next);
        }
        return true;
    }

    public void ToggleExpanded(OutlineNode node)
    {
        if (!IsInTree(node) || node.Children.Count == 0) return;
        var collapsing = node.Expanded;
        node.Expanded = !collapsing;
        if (collapsing && Selected.Value is { } selected && IsDescendant(selected, node))
            Select(node);
    }

    public void ExpandAll()
    {
        foreach (var node in AllNodes())
        {
            if (node.Children.Count > 0 && !node.Expanded) node.Expanded = true;
        }
    }

    public void CollapseAll()
    {
        foreach (var node in AllNodes())
        {
            if (node.Children.Count > 0 && node.Expanded) node.Expanded = false;
        }
        if (Selected.Value is { } selected && selected.Parent != null)
        {
            var root = selected;
            while (root.Parent != null) root = root.Parent;
            Select(root);
        }
    }

    public int CountNodes()
    {
        var count = 0;
        foreach (var _ in AllNodes()) count++;
        return count;
    }

    public int CountSubtree(OutlineNode node)
    {
        if (!IsInTree(node)) return 0;
        var count = 0;
        foreach (var _ in SelfAndDescendants(node)) count++;
        return count;
    }

    public string PathOf(OutlineNode node)
    {
        var parts = new List<string>();
        for (var current = node; current != null; current = current.Parent) parts.Add(current.Title);
        parts.Reverse();
        return string.Join(" / ", parts);
    }

    public bool IsDescendant(OutlineNode candidate, OutlineNode ancestor)
    {
        for (var current = candidate; current != null; current = current.Parent)
        {
            if (ReferenceEquals(current, ancestor)) return true;
        }
        return false;
    }

    public IEnumerable<OutlineNode> AllNodes()
    {
        foreach (var root in Roots)
        {
            foreach (var node in SelfAndDescendants(root)) yield return node;
        }
    }

    private static IEnumerable<OutlineNode> SelfAndDescendants(OutlineNode node)
    {
        yield return node;
        foreach (var child in node.Children)
        {
            foreach (var descendant in SelfAndDescendants(child)) yield return descendant;
        }
    }

    private bool MoveBy(OutlineNode node, int delta)
    {
        var siblings = SiblingsOf(node);
        if (siblings == null) return false;
        var index = siblings.IndexOf(node);
        var target = index + delta;
        if (index < 0 || target < 0 || target >= siblings.Count) return false;
        siblings.Move(index, target);
        MarkChanged();
        Select(node);
        RequestFocus(node);
        return true;
    }

    private int IndexInSiblings(OutlineNode? node)
    {
        if (node == null) return -1;
        var siblings = SiblingsOf(node);
        return siblings == null ? -1 : siblings.IndexOf(node);
    }

    private ReactiveList<OutlineNode>? SiblingsOf(OutlineNode node)
    {
        if (node.Parent != null) return node.Parent.Children;
        return Roots.Contains(node) ? Roots : null;
    }

    private bool IsInTree(OutlineNode node)
    {
        var root = node;
        while (root.Parent != null) root = root.Parent;
        return Roots.Contains(root);
    }

    private static OutlineNode NewNode(OutlineNode? parent)
        => new(title: NewNodeTitle, expanded: true) { Parent = parent };

    private void Attach(OutlineNode node, OutlineNode? parent)
    {
        node.Parent = parent;
        node.SetChangeCallback(MarkChanged);
        foreach (var child in node.Children) Attach(child, node);
    }

    private static void Detach(OutlineNode node)
    {
        node.SetChangeCallback(null);
        node.IsSelected = false;
        foreach (var child in node.Children) Detach(child);
    }

    public static OutlineSession CreateStarter(string documentPath)
    {
        static OutlineNode N(string title, params OutlineNode[] children)
            => new(title: title, children: children);

        var guide = N("欢迎使用 Branch",
            N("点击任意文字，就能直接编辑大纲"),
            N("键盘操作，不改思路",
                N("Enter 添加同级，Ctrl/Cmd+Enter 添加子项"),
                N("Tab 缩进，Shift+Tab 反缩进"),
                N("Alt+↑/↓ 调整同一层里的顺序")),
            N("折叠不丢内容，展开马上回来"));
        var thisWeek = N("本周的三件事",
            N("完成 Branch 的第一个真实大纲"),
            N("试试删除一个节点——会先确认"),
            N("确认自动保存，然后关掉窗口"));
        var about = N("关于 Branch",
            N("一个用 Arazor 递归组件写成的本地大纲",
                N("每个节点是一个 OutlineNodeView，视图里再次实例化自己")),
            N("数据保存在本地 JSON 文件中"));
        about.Expanded = false;

        return new OutlineSession(documentPath, new[] { guide, thisWeek, about });
    }
}
