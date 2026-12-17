using Avalonia;

namespace Forge.Services;

public sealed class FileTreeNode
{
    public FileTreeNode(string name, string fullPath, bool isDirectory, bool isExpanded = false)
    {
        Name = name;
        FullPath = fullPath;
        IsDirectory = isDirectory;
        IsExpanded = isExpanded;
    }

    public string Name { get; }

    public string FullPath { get; }

    public bool IsDirectory { get; }

    public bool IsExpanded { get; set; }

    public List<FileTreeNode> Children { get; set; } = new();
}

public sealed record FileTreeRow(FileTreeNode Node, int Depth)
{
    public string Label => Node.IsDirectory
        ? (Node.IsExpanded ? "▾  " : "▸  ") + Node.Name
        : "    " + Node.Name;

    public Thickness Indent => new(10 + Depth * 14, 4, 10, 4);
}

/// <summary>An eagerly scanned workspace tree with the directories the explorer ignores.</summary>
public sealed class WorkspaceTree
{
    private static readonly HashSet<string> IgnoredDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", "bin", "obj",
    };

    public WorkspaceTree(string rootPath, IEnumerable<string>? expandedPaths = null)
    {
        RootPath = Path.GetFullPath(rootPath);
        var trimmed = RootPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        Name = Path.GetFileName(trimmed);
        if (string.IsNullOrEmpty(Name)) Name = RootPath;
        var expanded = new HashSet<string>(expandedPaths ?? Array.Empty<string>(), StringComparer.Ordinal);
        Roots = ReadDirectory(RootPath, expanded);
        AllFiles = new List<string>();
        CollectFiles(Roots, AllFiles);
        AllFiles.Sort(StringComparer.OrdinalIgnoreCase);
    }

    public string RootPath { get; }

    public string Name { get; }

    public List<FileTreeNode> Roots { get; }

    public List<string> AllFiles { get; }

    public IReadOnlyList<string> GetExpandedPaths()
    {
        var paths = new List<string>();
        Visit(Roots, node =>
        {
            if (node.IsDirectory && node.IsExpanded) paths.Add(node.FullPath);
        });
        return paths;
    }

    public void SetExpanded(IEnumerable<string> paths)
    {
        var set = new HashSet<string>(paths, StringComparer.Ordinal);
        Visit(Roots, node =>
        {
            if (node.IsDirectory) node.IsExpanded = set.Contains(node.FullPath);
        });
    }

    public IReadOnlyList<FileTreeRow> Rows()
    {
        var rows = new List<FileTreeRow>();
        foreach (var root in Roots) AddRow(root, 0, rows);
        return rows;
    }

    private static void AddRow(FileTreeNode node, int depth, List<FileTreeRow> rows)
    {
        rows.Add(new FileTreeRow(node, depth));
        if (!node.IsDirectory || !node.IsExpanded) return;
        foreach (var child in node.Children) AddRow(child, depth + 1, rows);
    }

    private static void CollectFiles(IEnumerable<FileTreeNode> nodes, List<string> files)
    {
        foreach (var node in nodes)
        {
            if (node.IsDirectory) CollectFiles(node.Children, files);
            else files.Add(node.FullPath);
        }
    }

    private static void Visit(IEnumerable<FileTreeNode> nodes, Action<FileTreeNode> visit)
    {
        foreach (var node in nodes)
        {
            visit(node);
            if (node.IsDirectory) Visit(node.Children, visit);
        }
    }

    private static List<FileTreeNode> ReadDirectory(string directory, HashSet<string> expanded)
    {
        var nodes = new List<FileTreeNode>();
        IEnumerable<string> entries;
        try
        {
            entries = Directory.EnumerateFileSystemEntries(directory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return nodes;
        }

        foreach (var entry in entries)
        {
            FileAttributes attributes;
            try
            {
                attributes = File.GetAttributes(entry);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            var name = Path.GetFileName(entry);
            if ((attributes & FileAttributes.Directory) != 0)
            {
                if (IgnoredDirectories.Contains(name)) continue;
                if ((attributes & FileAttributes.ReparsePoint) != 0) continue;
                var node = new FileTreeNode(name, entry, true, expanded.Contains(entry));
                node.Children = ReadDirectory(entry, expanded);
                nodes.Add(node);
            }
            else
            {
                nodes.Add(new FileTreeNode(name, entry, false));
            }
        }

        nodes.Sort(static (left, right) =>
        {
            var directory = right.IsDirectory.CompareTo(left.IsDirectory);
            return directory != 0 ? directory : string.Compare(left.Name, right.Name, StringComparison.OrdinalIgnoreCase);
        });
        return nodes;
    }
}
