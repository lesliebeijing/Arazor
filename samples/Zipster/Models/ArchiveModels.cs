namespace Zipster;

public enum ArchiveKind
{
    Zip,
    Tar,
    TarGz,
    GZip,
    SevenZip,
    Rar,
}

public enum CompressionPreset
{
    Store,
    Fast,
    Normal,
    Smallest,
}

public enum ViewKind
{
    None,
    Directory,
    Archive,
}

public enum SortColumn
{
    Name,
    Size,
    Compressed,
    Modified,
    Type,
}

/// <summary>One item inside an archive. Name is a normalized relative path with '/' separators.</summary>
public sealed record ArchiveEntryInfo(
    string Name,
    bool IsDirectory,
    long Size,
    long CompressedSize,
    DateTimeOffset Modified,
    uint Crc32,
    bool HasCrc,
    bool IsEncrypted);

/// <summary>The result of listing an archive. Derived properties are cheap summaries used by the UI.</summary>
public sealed record ArchiveListing(
    string Path,
    ArchiveKind Kind,
    long ArchiveSize,
    DateTimeOffset Modified,
    IReadOnlyList<ArchiveEntryInfo> Entries,
    int SkippedEntryCount = 0)
{
    public int FileCount => Entries.Count(entry => !entry.IsDirectory);

    public int DirectoryCount => Entries.Count(entry => entry.IsDirectory);

    public long TotalSize => Entries.Where(entry => !entry.IsDirectory).Sum(entry => entry.Size);

    public long TotalCompressedSize
    {
        get
        {
            long total = 0;
            foreach (var entry in Entries)
            {
                if (entry.IsDirectory || entry.CompressedSize < 0) continue;
                total += entry.CompressedSize;
            }
            return total;
        }
    }

    public bool HasCompressionInfo => Entries.Any(entry => !entry.IsDirectory && entry.CompressedSize >= 0);

    public bool CanDelete => Kind == ArchiveKind.Zip;

    public string RatioText => FormatText.Percent(TotalCompressedSize, TotalSize);
}

public sealed record ArchiveProgress(int Completed, int Total, string Current);

public sealed record ArchiveExtractResult(
    int FilesExtracted,
    int DirectoriesCreated,
    int SkippedExisting,
    int SkippedUnsafe,
    int SkippedUnsupported,
    long BytesExtracted,
    IReadOnlyList<string> Warnings);

public sealed record ArchiveCreateResult(int FilesAdded, int DirectoriesAdded, long SourceBytes, long ArchiveBytes);

public sealed record ArchiveTestResult(bool Ok, int FilesTested, long BytesTested, string? Failure, TimeSpan Elapsed);

public sealed record ArchivePreview(bool IsText, string Text, bool Truncated, long Size);

public sealed class ArchiveException : Exception
{
    public ArchiveException(string message) : base(message)
    {
    }

    public ArchiveException(string message, Exception inner) : base(message, inner)
    {
    }
}

public static class ArchiveKinds
{
    public static string DisplayName(ArchiveKind kind) => kind switch
    {
        ArchiveKind.Zip => "ZIP 压缩文件",
        ArchiveKind.Tar => "TAR 归档",
        ArchiveKind.TarGz => "TAR.GZ 归档",
        ArchiveKind.GZip => "GZ 压缩文件",
        ArchiveKind.SevenZip => "7Z 压缩文件",
        ArchiveKind.Rar => "RAR 压缩文件",
        _ => "压缩文件",
    };

    public static string ShortName(ArchiveKind kind) => kind switch
    {
        ArchiveKind.Zip => "ZIP",
        ArchiveKind.Tar => "TAR",
        ArchiveKind.TarGz => "TAR.GZ",
        ArchiveKind.GZip => "GZ",
        ArchiveKind.SevenZip => "7Z",
        ArchiveKind.Rar => "RAR",
        _ => "?",
    };

    public static string Extension(ArchiveKind kind) => kind switch
    {
        ArchiveKind.Zip => ".zip",
        ArchiveKind.Tar => ".tar",
        ArchiveKind.TarGz => ".tar.gz",
        ArchiveKind.GZip => ".gz",
        ArchiveKind.SevenZip => ".7z",
        ArchiveKind.Rar => ".rar",
        _ => "",
    };

    public static bool CanCreate(ArchiveKind kind) => kind is ArchiveKind.Zip or ArchiveKind.Tar or ArchiveKind.TarGz;

    public static bool CanDelete(ArchiveKind kind) => kind == ArchiveKind.Zip;

    public static string DescribePreset(CompressionPreset preset) => preset switch
    {
        CompressionPreset.Store => "仅存储",
        CompressionPreset.Fast => "最快",
        CompressionPreset.Normal => "标准",
        CompressionPreset.Smallest => "最大",
        _ => "标准",
    };

    /// <summary>Extension based guess. The actual format is always sniffed from the bytes when opening.</summary>
    public static ArchiveKind? FromExtension(string pathOrName)
    {
        var name = pathOrName.ToLowerInvariant();
        if (name.EndsWith(".tar.gz", StringComparison.Ordinal) || name.EndsWith(".tgz", StringComparison.Ordinal))
            return ArchiveKind.TarGz;
        if (name.EndsWith(".zip", StringComparison.Ordinal)) return ArchiveKind.Zip;
        if (name.EndsWith(".tar", StringComparison.Ordinal)) return ArchiveKind.Tar;
        if (name.EndsWith(".gz", StringComparison.Ordinal)) return ArchiveKind.GZip;
        if (name.EndsWith(".7z", StringComparison.Ordinal)) return ArchiveKind.SevenZip;
        if (name.EndsWith(".rar", StringComparison.Ordinal)) return ArchiveKind.Rar;
        return null;
    }
}
