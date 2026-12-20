using Xunit;

namespace Zipster.Tests;

public sealed class BrowseServiceTests
{
    private static readonly DateTimeOffset Stamp = new(2026, 12, 20, 10, 0, 0, TimeSpan.FromHours(8));

    private static ArchiveListing SampleListing() => new(
        "x.zip",
        ArchiveKind.Zip,
        4096,
        Stamp,
        [
            new ArchiveEntryInfo("docs", true, 0, 0, Stamp.AddDays(-1), 0, false, false),
            new ArchiveEntryInfo("docs/a.txt", false, 100, 20, Stamp, 1, true, false),
            new ArchiveEntryInfo("docs/sub", true, 0, 0, Stamp.AddDays(-2), 0, false, false),
            new ArchiveEntryInfo("docs/sub/b.txt", false, 50, 10, Stamp.AddMinutes(5), 2, true, false),
            new ArchiveEntryInfo("readme.md", false, 300, 80, Stamp, 3, true, false),
            new ArchiveEntryInfo("image.png", false, 1000, 900, Stamp.AddDays(2), 4, true, false),
            new ArchiveEntryInfo("../evil.txt", false, 99, 99, Stamp, 5, true, false),
            new ArchiveEntryInfo("/abs.txt", false, 99, 99, Stamp, 6, true, false),
        ]);

    [Fact]
    public void Archive_rows_aggregate_folders_skip_unsafe_names_and_put_parent_first()
    {
        var rows = BrowseService.BuildArchiveRows(SampleListing(), "");

        Assert.Equal("..", rows[0].Name);
        Assert.True(rows[0].IsParent);
        Assert.DoesNotContain(rows, row => row.Name.Contains("evil", StringComparison.Ordinal));
        Assert.DoesNotContain(rows, row => row.Name == "abs.txt" || row.Name == "/abs.txt");

        var docs = rows.Single(row => row.Name == "docs");
        Assert.True(docs.IsDirectory);
        Assert.Equal(150, docs.Size);
        Assert.Equal(30, docs.CompressedSize);
        Assert.Equal("150 B", docs.SizeText);
        Assert.Equal("20%", docs.RatioText);
        Assert.Equal("文件夹", docs.TypeText);
        Assert.Equal("DIR", docs.IconText);
        Assert.Equal(Stamp.AddDays(-1), docs.Modified);

        var readme = rows.Single(row => row.Name == "readme.md");
        Assert.Equal(BrowseItemKind.File, readme.Kind);
        Assert.Equal("Markdown 文档", readme.TypeText);
        Assert.Equal("MD", readme.IconText);
        Assert.Equal("readme.md", readme.FullName);
        Assert.Equal("300 B", readme.SizeText);
        Assert.Equal("80 B", readme.CompressedText);
        Assert.Equal("27%", readme.RatioText);
    }

    [Fact]
    public void Archive_rows_show_only_the_current_folder_and_expand_selected_directories()
    {
        var listing = SampleListing();
        var inside = BrowseService.BuildArchiveRows(listing, "docs");

        Assert.Equal("..", inside[0].Name);
        Assert.Equal(["sub", "a.txt"], inside.Skip(1).Select(row => row.Name).ToArray());
        Assert.Equal("docs/a.txt", inside.Single(row => row.Name == "a.txt").FullName);
        Assert.Equal(50, inside.Single(row => row.Name == "sub").Size);

        var docsRow = BrowseService.BuildArchiveRows(listing, "").Single(row => row.Name == "docs");
        var expanded = BrowseService.ExpandEntryNames(listing, docsRow);
        Assert.Contains("docs", expanded);
        Assert.Contains("docs/a.txt", expanded);
        Assert.Contains("docs/sub", expanded);
        Assert.Contains("docs/sub/b.txt", expanded);
        Assert.DoesNotContain("readme.md", expanded);
        var aRow = inside.Single(row => row.Name == "a.txt");
        Assert.Equal(new[] { "docs/a.txt" }, BrowseService.ExpandEntryNames(listing, aRow).ToArray());

        Assert.Equal("docs", BrowseService.ParentFolder("docs/sub"));
        Assert.Equal("", BrowseService.ParentFolder("docs"));
    }

    [Fact]
    public void Archive_rows_sort_directories_first_and_respect_direction()
    {
        var listing = SampleListing();

        var sizeAsc = BrowseService.BuildArchiveRows(listing, "", SortColumn.Size, false).Select(row => row.Name).ToArray();
        Assert.Equal(["..", "docs", "readme.md", "image.png"], sizeAsc);

        var sizeDesc = BrowseService.BuildArchiveRows(listing, "", SortColumn.Size, true).Select(row => row.Name).ToArray();
        Assert.Equal(["..", "docs", "image.png", "readme.md"], sizeDesc);

        var nameAsc = BrowseService.BuildArchiveRows(listing, "", SortColumn.Name, false).Select(row => row.Name).ToArray();
        Assert.Equal(["..", "docs", "image.png", "readme.md"], nameAsc);

        var nameDesc = BrowseService.BuildArchiveRows(listing, "", SortColumn.Name, true).Select(row => row.Name).ToArray();
        Assert.Equal(["..", "docs", "readme.md", "image.png"], nameDesc);

        var modifiedDesc = BrowseService.BuildArchiveRows(listing, "", SortColumn.Modified, true).Select(row => row.Name).ToArray();
        Assert.Equal(["..", "docs", "image.png", "readme.md"], modifiedDesc);
    }

    [Fact]
    public void Implicit_directories_are_derived_from_entry_paths()
    {
        var listing = new ArchiveListing("x.zip", ArchiveKind.Zip, 10, Stamp,
            [new ArchiveEntryInfo("implicit/only.txt", false, 12, -1, Stamp, 0, false, false)]);

        var rows = BrowseService.BuildArchiveRows(listing, "");
        var folder = rows.Single(row => row.Name == "implicit");
        Assert.True(folder.IsDirectory);
        Assert.Equal(12, folder.Size);
        Assert.Equal(-1, folder.CompressedSize);
        Assert.Equal("—", folder.CompressedText);
        Assert.Equal("—", folder.RatioText);
        Assert.Contains("implicit/only.txt", BrowseService.ExpandEntryNames(listing, folder));
    }

    [Fact]
    public void Directory_rows_recognize_archives_and_sort_folders_first()
    {
        using var temp = new TempDirectory();
        temp.Write("subdir/inner.txt", "inner");
        temp.Write("readme.md", "hello\n");
        temp.WriteBytes("archive.zip", [0x50, 0x4B, 0x05, 0x06, 0, 0]);
        temp.Write("notes.txt", "notes");

        var rows = BrowseService.BuildDirectoryRows(temp.Root);

        Assert.Equal("..", rows[0].Name);
        Assert.Equal("subdir", rows[1].Name);
        Assert.Equal(rows[0], rows.First());
        var archive = rows.Single(row => row.Name == "archive.zip");
        Assert.Equal(BrowseItemKind.Archive, archive.Kind);
        Assert.Equal(ArchiveKind.Zip, archive.ArchiveKind);
        Assert.Equal("ZIP 压缩文件", archive.TypeText);
        Assert.Equal("ZIP", archive.IconText);

        var readme = rows.Single(row => row.Name == "readme.md");
        Assert.Equal(BrowseItemKind.File, readme.Kind);
        Assert.Equal("Markdown 文档", readme.TypeText);
        Assert.Equal("6 B", readme.SizeText);
        Assert.Equal("—", readme.CompressedText);
        Assert.Equal("—", readme.RatioText);
        Assert.Equal(Path.Combine(temp.Root, "readme.md"), readme.FullName);

        Assert.Equal(["subdir", "archive.zip", "notes.txt", "readme.md"],
            BrowseService.BuildDirectoryRows(temp.Root, SortColumn.Name, false).Skip(1).Select(row => row.Name).ToArray());
        Assert.Equal(["subdir", "readme.md", "notes.txt", "archive.zip"],
            BrowseService.BuildDirectoryRows(temp.Root, SortColumn.Name, true).Skip(1).Select(row => row.Name).ToArray());
    }
}
