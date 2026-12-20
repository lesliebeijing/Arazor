namespace Zipster;

/// <summary>Turns archive listings and file system folders into rows the list template can bind to.</summary>
public static class BrowseService
{
    public static IReadOnlyList<FileSystemItem> ListDirectory(string directory)
    {
        var result = new List<FileSystemItem>();
        try
        {
            var info = new DirectoryInfo(directory);
            if (!info.Exists) throw new ArchiveException("文件夹不存在：" + directory);

            foreach (var item in info.EnumerateFileSystemInfos())
            {
                try
                {
                    if ((item.Attributes & FileAttributes.Hidden) != 0) continue;

                    var isDirectory = item is DirectoryInfo;
                    long size = -1;
                    ArchiveKind? archiveKind = null;
                    if (!isDirectory)
                    {
                        size = ((FileInfo)item).Length;
                        archiveKind = ArchiveKinds.FromExtension(item.Name);
                    }

                    result.Add(new FileSystemItem(
                        item.Name,
                        item.FullName,
                        isDirectory,
                        size,
                        item.LastWriteTime,
                        archiveKind));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // One unreadable entry must not hide the rest of the folder.
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            throw new ArchiveException("无法读取文件夹：" + ex.Message, ex);
        }

        return result;
    }

    public static IReadOnlyList<BrowseRow> BuildDirectoryRows(
        string directory, SortColumn sort = SortColumn.Name, bool descending = false)
    {
        var rows = new List<BrowseRow>();
        foreach (var item in ListDirectory(directory))
        {
            var kind = item.IsDirectory
                ? BrowseItemKind.Directory
                : item.ArchiveKind is not null ? BrowseItemKind.Archive : BrowseItemKind.File;

            rows.Add(new BrowseRow(
                kind,
                item.Name,
                item.FullPath,
                item.IsDirectory ? -1 : item.Size,
                -1,
                item.Modified,
                item.IsDirectory ? null : item.ArchiveKind));
        }

        rows.Sort((a, b) => Compare(a, b, sort, descending));
        var result = new List<BrowseRow>(rows.Count + 1) { BrowseRow.Parent() };
        result.AddRange(rows);
        return result;
    }

    public static IReadOnlyList<BrowseRow> BuildArchiveRows(
        ArchiveListing listing, string folder, SortColumn sort = SortColumn.Name, bool descending = false)
    {
        var current = (folder ?? "").Replace('\\', '/').Trim('/');
        var prefix = current.Length == 0 ? "" : current + "/";

        var folders = new Dictionary<string, FolderStat>(StringComparer.Ordinal);
        var files = new List<BrowseRow>();

        foreach (var entry in listing.Entries)
        {
            if (!ArchiveService.IsSafeEntryName(entry.Name)) continue;
            if (prefix.Length > 0 && !entry.Name.StartsWith(prefix, StringComparison.Ordinal)) continue;

            var relative = entry.Name[prefix.Length..];
            if (relative.Length == 0) continue;

            var slash = relative.IndexOf('/');
            if (slash >= 0 || entry.IsDirectory)
            {
                var segment = slash >= 0 ? relative[..slash] : relative;
                if (segment.Length == 0) continue;

                var key = prefix + segment;
                if (!folders.TryGetValue(key, out var stat))
                {
                    stat = new FolderStat(segment, key);
                    folders[key] = stat;
                }

                if (slash < 0 && entry.IsDirectory)
                {
                    stat.Modified = entry.Modified;
                    stat.HasExplicitModified = true;
                }
                else
                {
                    stat.Size += entry.Size;
                    if (entry.CompressedSize >= 0) stat.CompressedSize += entry.CompressedSize;
                    stat.HasCompressed |= entry.CompressedSize >= 0;
                    if (!stat.HasExplicitModified && entry.Modified > stat.Modified) stat.Modified = entry.Modified;
                }
            }
            else
            {
                files.Add(new BrowseRow(
                    BrowseItemKind.File,
                    Path.GetFileName(entry.Name),
                    entry.Name,
                    entry.Size,
                    entry.CompressedSize,
                    entry.Modified,
                    ArchiveKinds.FromExtension(entry.Name)));
            }
        }

        var rows = new List<BrowseRow>(folders.Count + files.Count);
        foreach (var stat in folders.Values)
        {
            rows.Add(new BrowseRow(
                BrowseItemKind.Directory,
                stat.Name,
                stat.FullName,
                stat.Size,
                stat.HasCompressed ? stat.CompressedSize : -1,
                stat.Modified));
        }
        rows.AddRange(files);
        rows.Sort((a, b) => Compare(a, b, sort, descending));

        var result = new List<BrowseRow>(rows.Count + 1) { BrowseRow.Parent() };
        result.AddRange(rows);
        return result;
    }

    public static List<BrowseRow> SortRows(IEnumerable<BrowseRow> rows, SortColumn sort, bool descending)
    {
        var list = rows.ToList();
        list.Sort((a, b) => Compare(a, b, sort, descending));
        return list;
    }

    /// <summary>The entry names a row stands for. A directory row expands to every entry below its path.</summary>
    public static IReadOnlyCollection<string> ExpandEntryNames(ArchiveListing listing, BrowseRow row)
    {
        if (row.IsParent) return [];
        if (!row.IsDirectory) return [row.FullName];

        var prefix = row.FullName + "/";
        var names = new List<string>();
        foreach (var entry in listing.Entries)
        {
            if (entry.Name == row.FullName || entry.Name.StartsWith(prefix, StringComparison.Ordinal))
                names.Add(entry.Name);
        }
        return names;
    }

    public static string ParentFolder(string folder)
    {
        var current = (folder ?? "").Replace('\\', '/').Trim('/');
        var slash = current.LastIndexOf('/');
        return slash < 0 ? "" : current[..slash];
    }

    private static int Compare(BrowseRow a, BrowseRow b, SortColumn sort, bool descending)
    {
        if (a.IsDirectory != b.IsDirectory) return a.IsDirectory ? -1 : 1;

        if (sort is SortColumn.Size or SortColumn.Compressed)
        {
            var left = sort == SortColumn.Size ? a.Size : a.CompressedSize;
            var right = sort == SortColumn.Size ? b.Size : b.CompressedSize;
            var leftUnknown = left < 0;
            var rightUnknown = right < 0;
            if (leftUnknown || rightUnknown)
            {
                if (leftUnknown && rightUnknown) return StringComparer.Ordinal.Compare(a.Name, b.Name);
                // Unknown values stay at the end in both directions.
                return leftUnknown ? 1 : -1;
            }
        }

        int primary;
        switch (sort)
        {
            case SortColumn.Size:
                primary = a.Size.CompareTo(b.Size);
                break;
            case SortColumn.Compressed:
                primary = a.CompressedSize.CompareTo(b.CompressedSize);
                break;
            case SortColumn.Modified:
                primary = a.Modified.CompareTo(b.Modified);
                break;
            case SortColumn.Type:
                primary = StringComparer.OrdinalIgnoreCase.Compare(a.TypeText, b.TypeText);
                break;
            default:
                primary = StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name);
                if (primary == 0) primary = StringComparer.Ordinal.Compare(a.Name, b.Name);
                break;
        }

        if (descending) primary = -primary;
        if (primary != 0) return primary;
        return StringComparer.Ordinal.Compare(a.Name, b.Name);
    }

    private sealed class FolderStat
    {
        public FolderStat(string name, string fullName)
        {
            Name = name;
            FullName = fullName;
        }

        public string Name { get; }

        public string FullName { get; }

        public long Size { get; set; }

        public long CompressedSize { get; set; }

        public bool HasCompressed { get; set; }

        public DateTimeOffset Modified { get; set; }

        public bool HasExplicitModified { get; set; }
    }
}
