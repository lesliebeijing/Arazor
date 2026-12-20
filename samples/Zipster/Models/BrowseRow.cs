using Avalonia.Media;

namespace Zipster;

public enum BrowseItemKind
{
    Parent,
    Directory,
    File,
    Archive,
}

public sealed record FileSystemItem(
    string Name,
    string FullPath,
    bool IsDirectory,
    long Size,
    DateTimeOffset Modified,
    ArchiveKind? ArchiveKind);

/// <summary>
/// One visible row of the list. Instances are immutable: navigation, sorting and refreshing rebuild the list.
/// Text/brush properties are computed once per read so the row template can bind to them directly.
/// </summary>
public sealed record BrowseRow(
    BrowseItemKind Kind,
    string Name,
    string FullName,
    long Size = -1,
    long CompressedSize = -1,
    DateTimeOffset Modified = default,
    ArchiveKind? ArchiveKind = null)
{
    private static readonly IBrush FolderBackground = MakeBrush("#FDE68A");
    private static readonly IBrush FolderForeground = MakeBrush("#92400E");
    private static readonly IBrush ArchiveBackground = MakeBrush("#DDD6FE");
    private static readonly IBrush ArchiveForeground = MakeBrush("#5B21B6");
    private static readonly IBrush TextBackground = MakeBrush("#DBEAFE");
    private static readonly IBrush TextForeground = MakeBrush("#1D4ED8");
    private static readonly IBrush CodeBackground = MakeBrush("#E0E7FF");
    private static readonly IBrush CodeForeground = MakeBrush("#3730A3");
    private static readonly IBrush ImageBackground = MakeBrush("#DCFCE7");
    private static readonly IBrush ImageForeground = MakeBrush("#166534");
    private static readonly IBrush OtherBackground = MakeBrush("#E5E7EB");
    private static readonly IBrush OtherForeground = MakeBrush("#475569");

    public bool IsParent => Kind == BrowseItemKind.Parent;

    public bool IsDirectory => Kind is BrowseItemKind.Directory or BrowseItemKind.Parent;

    public bool IsArchive => Kind == BrowseItemKind.Archive;

    public string SizeText => FormatText.Size(Size);

    public string CompressedText => FormatText.Size(CompressedSize);

    public string RatioText => FormatText.Percent(CompressedSize, Size);

    public string ModifiedText => FormatText.Date(Modified);

    public string TypeText
    {
        get
        {
            if (IsParent) return "上级目录";
            if (Kind == BrowseItemKind.Directory) return "文件夹";
            if (ArchiveKind is { } archive) return ArchiveKinds.DisplayName(archive);
            return FileTypeText(Name);
        }
    }

    public string IconText
    {
        get
        {
            if (IsParent) return "↑";
            if (Kind == BrowseItemKind.Directory) return "DIR";
            if (ArchiveKind is { } archive) return archive switch
            {
                global::Zipster.ArchiveKind.Zip => "ZIP",
                global::Zipster.ArchiveKind.Tar => "TAR",
                global::Zipster.ArchiveKind.TarGz => "TGZ",
                global::Zipster.ArchiveKind.GZip => "GZ",
                global::Zipster.ArchiveKind.SevenZip => "7Z",
                global::Zipster.ArchiveKind.Rar => "RAR",
                _ => "ARC",
            };

            var extension = Path.GetExtension(Name).TrimStart('.').ToUpperInvariant();
            if (extension.Length == 0) return "FILE";
            return extension.Length <= 4 ? extension : extension[..4];
        }
    }

    public IBrush IconBackground
    {
        get
        {
            if (IsDirectory) return IsParent ? Brushes.Transparent : FolderBackground;
            if (ArchiveKind is not null) return ArchiveBackground;

            return Category(Name) switch
            {
                "text" => TextBackground,
                "code" => CodeBackground,
                "image" => ImageBackground,
                _ => OtherBackground,
            };
        }
    }

    public IBrush IconForeground
    {
        get
        {
            if (IsDirectory) return IsParent ? OtherForeground : FolderForeground;
            if (ArchiveKind is not null) return ArchiveForeground;

            return Category(Name) switch
            {
                "text" => TextForeground,
                "code" => CodeForeground,
                "image" => ImageForeground,
                _ => OtherForeground,
            };
        }
    }

    public static BrowseRow Parent() => new(BrowseItemKind.Parent, "..", "", -1, -1);

    private static SolidColorBrush MakeBrush(string color) => new(Color.Parse(color));

    private static string Category(string fileName)
    {
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        return extension switch
        {
            ".txt" or ".md" or ".markdown" or ".log" or ".csv" or ".tsv" or ".json" or ".xml" or ".yaml" or ".yml"
                or ".toml" or ".ini" or ".cfg" or ".conf" => "text",
            ".cs" or ".fs" or ".vb" or ".razor" or ".arazor" or ".js" or ".ts" or ".tsx" or ".jsx" or ".css"
                or ".html" or ".htm" or ".sh" or ".bash" or ".zsh" or ".py" or ".rb" or ".go" or ".rs" or ".java"
                or ".kt" or ".swift" or ".c" or ".h" or ".cpp" or ".hpp" or ".sql" or ".ps1" => "code",
            ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".bmp" or ".ico" or ".svg" or ".heic" or ".tiff"
                or ".tif" => "image",
            _ => "other",
        };
    }

    private static string FileTypeText(string fileName)
    {
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        return extension switch
        {
            ".txt" => "文本文档",
            ".md" or ".markdown" => "Markdown 文档",
            ".json" => "JSON 文件",
            ".xml" => "XML 文件",
            ".csv" => "CSV 文件",
            ".log" => "日志文件",
            ".cs" => "C# 源文件",
            ".arazor" => "Arazor 组件",
            ".razor" => "Razor 文件",
            ".js" or ".ts" or ".tsx" or ".jsx" => "脚本文件",
            ".html" or ".htm" => "HTML 文件",
            ".css" => "样式表",
            ".png" => "PNG 图片",
            ".jpg" or ".jpeg" => "JPEG 图片",
            ".gif" => "GIF 图片",
            ".webp" => "WebP 图片",
            ".svg" => "SVG 图片",
            ".pdf" => "PDF 文档",
            ".sh" => "Shell 脚本",
            ".exe" => "应用程序",
            ".dll" => "动态链接库",
            "" => "文件",
            _ => extension[1..].ToUpperInvariant() + " 文件",
        };
    }
}
