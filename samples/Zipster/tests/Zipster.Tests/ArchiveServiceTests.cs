using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using Xunit;

namespace Zipster.Tests;

public sealed class ArchiveServiceTests
{
    private static async Task<string> CreatePayloadZipAsync(TempDirectory temp, string folderName = "payload")
    {
        temp.Write(folderName + "/hello.txt", "hello from Zipster\n");
        temp.Write(folderName + "/sub/nested.txt", "nested content\n");
        temp.Write(folderName + "/sub/中文 名字.txt", "中文内容\n");
        Directory.CreateDirectory(temp.PathOf(folderName + "/sub/empty"));

        var archive = temp.PathOf("bundle.zip");
        await ArchiveService.CreateAsync(archive, ArchiveKind.Zip, CompressionPreset.Normal,
            [temp.PathOf(folderName)]);
        return archive;
    }

    [Fact]
    public async Task Zip_create_list_extract_round_trip()
    {
        using var temp = new TempDirectory();
        var archive = await CreatePayloadZipAsync(temp);

        Assert.True(File.Exists(archive));
        var listing = await ArchiveService.OpenAsync(archive);
        Assert.Equal(ArchiveKind.Zip, listing.Kind);
        Assert.Equal(3, listing.FileCount);
        Assert.Contains(listing.Entries, entry => entry.Name == "payload" && entry.IsDirectory);
        Assert.Contains(listing.Entries, entry => entry.Name == "payload/sub" && entry.IsDirectory);
        Assert.Contains(listing.Entries, entry => entry.Name == "payload/sub/empty" && entry.IsDirectory);

        var hello = listing.Entries.Single(entry => entry.Name == "payload/hello.txt");
        Assert.False(hello.IsDirectory);
        Assert.Equal(Encoding.UTF8.GetByteCount("hello from Zipster\n"), hello.Size);
        Assert.True(hello.HasCrc);
        Assert.Equal(Crc32.Compute(Encoding.UTF8.GetBytes("hello from Zipster\n")), hello.Crc32);
        Assert.True(hello.CompressedSize >= 0);
        Assert.True(listing.HasCompressionInfo);
        Assert.True(listing.CanDelete);

        // The archive is a standard ZIP that any other reader can open.
        using (var zip = ZipFile.OpenRead(archive))
        {
            var entry = zip.GetEntry("payload/hello.txt");
            Assert.NotNull(entry);
            using var reader = new StreamReader(entry!.Open());
            Assert.Equal("hello from Zipster\n", await reader.ReadToEndAsync());
            var chinese = zip.GetEntry("payload/sub/中文 名字.txt");
            Assert.NotNull(chinese);
        }

        var destination = temp.PathOf("out");
        var result = await ArchiveService.ExtractAsync(archive, destination);
        Assert.Equal(3, result.FilesExtracted);
        Assert.Equal(0, result.SkippedUnsafe);
        Assert.Equal("hello from Zipster\n", File.ReadAllText(Path.Combine(destination, "payload", "hello.txt")));
        Assert.Equal("中文内容\n", File.ReadAllText(Path.Combine(destination, "payload", "sub", "中文 名字.txt")));
        Assert.True(Directory.Exists(Path.Combine(destination, "payload", "sub", "empty")));
        Assert.Equal(listing.TotalSize, result.BytesExtracted);
    }

    [Theory]
    [InlineData(ArchiveKind.Tar)]
    [InlineData(ArchiveKind.TarGz)]
    public async Task Tar_formats_round_trip(ArchiveKind kind)
    {
        using var temp = new TempDirectory();
        temp.Write("payload/hello.txt", "hello tar\n");
        temp.Write("payload/docs/readme.md", "# docs\n");
        Directory.CreateDirectory(temp.PathOf("payload/empty"));
        var archive = temp.PathOf(kind == ArchiveKind.Tar ? "bundle.tar" : "bundle.tar.gz");

        var created = await ArchiveService.CreateAsync(archive, kind, CompressionPreset.Normal,
            [temp.PathOf("payload")]);
        Assert.Equal(2, created.FilesAdded);
        Assert.True(created.DirectoriesAdded >= 2);

        var listing = await ArchiveService.OpenAsync(archive);
        Assert.Equal(kind, listing.Kind);
        Assert.Equal(2, listing.FileCount);
        Assert.Contains(listing.Entries, entry => entry.Name == "payload/hello.txt" && !entry.IsDirectory);
        Assert.Contains(listing.Entries, entry => entry.Name == "payload/empty" && entry.IsDirectory);
        Assert.False(listing.HasCompressionInfo);
        Assert.False(listing.CanDelete);

        // Independent reader: the archive really is TAR (inside gzip for TAR.GZ).
        await using (var file = File.OpenRead(archive))
        {
            Stream input = kind == ArchiveKind.TarGz ? new GZipStream(file, CompressionMode.Decompress) : file;
            try
            {
                using var reader = new TarReader(input, leaveOpen: true);
                TarEntry? entry;
                var names = new List<string>();
                while ((entry = await reader.GetNextEntryAsync(false, CancellationToken.None)) is not null)
                {
                    names.Add(entry.Name.TrimEnd('/'));
                }
                Assert.Contains("payload/hello.txt", names);
                Assert.Contains("payload/docs/readme.md", names);
            }
            finally
            {
                if (kind == ArchiveKind.TarGz) await input.DisposeAsync();
            }
        }

        var destination = temp.PathOf("out");
        var result = await ArchiveService.ExtractAsync(archive, destination);
        Assert.Equal(2, result.FilesExtracted);
        Assert.Equal("hello tar\n", File.ReadAllText(Path.Combine(destination, "payload", "hello.txt")));
        Assert.True(Directory.Exists(Path.Combine(destination, "payload", "empty")));
    }

    [Fact]
    public async Task Gzip_single_file_lists_and_extracts_under_its_original_name()
    {
        using var temp = new TempDirectory();
        var content = Encoding.UTF8.GetBytes("hello gzip\n");
        var gz = temp.PathOf("notes.txt.gz");
        await using (var file = File.Create(gz))
        await using (var gzip = new GZipStream(file, CompressionLevel.Optimal))
        {
            await gzip.WriteAsync(content);
        }

        var listing = await ArchiveService.OpenAsync(gz);
        Assert.Equal(ArchiveKind.GZip, listing.Kind);
        var entry = Assert.Single(listing.Entries);
        Assert.Equal("notes.txt", entry.Name);
        Assert.Equal(content.Length, entry.Size);
        Assert.True(entry.HasCrc);
        Assert.Equal(Crc32.Compute(content), entry.Crc32);

        var destination = temp.PathOf("out");
        var result = await ArchiveService.ExtractAsync(gz, destination);
        Assert.Equal(1, result.FilesExtracted);
        Assert.Equal("hello gzip\n", File.ReadAllText(Path.Combine(destination, "notes.txt")));
    }

    [Fact]
    public async Task Rar4_and_rar5_fixtures_list_and_extract()
    {
        using var temp = new TempDirectory();

        foreach (var (path, expectedDirectories) in new[]
                 {
                     (FixturePaths.Rar4, 2),
                     (FixturePaths.Rar5, 3),
                 })
        {
            var listing = await ArchiveService.OpenAsync(path);
            Assert.Equal(ArchiveKind.Rar, listing.Kind);
            Assert.Equal(expectedDirectories, listing.DirectoryCount);
            Assert.Contains(listing.Entries, entry => entry.Name == "exe/test.exe" && entry.Size == 45056);
            Assert.Contains(listing.Entries, entry => entry.Name == "jpg/test.jpg" && entry.Size == 40372);
            var text = listing.Entries.Single(entry => entry.Name == "тест.txt");
            Assert.Equal(15498, text.Size);
            Assert.True(text.HasCrc);

            var destination = temp.PathOf("rar-" + Path.GetFileNameWithoutExtension(path));
            var result = await ArchiveService.ExtractAsync(path, destination, ["тест.txt"]);
            Assert.Equal(1, result.FilesExtracted);
            var bytes = await File.ReadAllBytesAsync(Path.Combine(destination, "тест.txt"));
            Assert.Equal(text.Size, bytes.Length);
            Assert.Equal(text.Crc32, Crc32.Compute(bytes));
            Assert.False(File.Exists(Path.Combine(destination, "exe", "test.exe")));
        }
    }

    [Fact]
    public async Task Seven_zip_fixture_lists_and_extracts()
    {
        using var temp = new TempDirectory();
        var listing = await ArchiveService.OpenAsync(FixturePaths.SevenZip);
        Assert.Equal(ArchiveKind.SevenZip, listing.Kind);
        Assert.Contains(listing.Entries, entry => entry.Name == "hello.txt" && entry.Size == 16);
        Assert.Contains(listing.Entries, entry => entry.Name == "docs/guide.md" && entry.Size == 37);

        var destination = temp.PathOf("out");
        var result = await ArchiveService.ExtractAsync(FixturePaths.SevenZip, destination);
        Assert.Equal(2, result.FilesExtracted);
        Assert.Equal("hello from 7zip\n", File.ReadAllText(Path.Combine(destination, "hello.txt")));
        Assert.Equal("# Zipster 7z fixture\n\nNothing fancy.\n",
            File.ReadAllText(Path.Combine(destination, "docs", "guide.md")));

        var test = await ArchiveService.TestAsync(FixturePaths.SevenZip);
        Assert.True(test.Ok, test.Failure);
        Assert.Equal(2, test.FilesTested);
    }

    [Fact]
    public async Task Zip_slip_names_are_never_written_outside_the_destination()
    {
        using var temp = new TempDirectory();
        var archive = temp.PathOf("evil.zip");
        using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
        {
            WriteEntry(zip, "../evil.txt", "evil");
            WriteEntry(zip, "/abs.txt", "abs");
            WriteEntry(zip, "nested/../../evil2.txt", "evil2");
            WriteEntry(zip, "nested/ok.txt", "ok");
            WriteEntry(zip, "safe.txt", "safe");
        }

        var listing = await ArchiveService.OpenAsync(archive);
        Assert.Contains(listing.Entries, entry => entry.Name == "../evil.txt");
        Assert.Contains(listing.Entries, entry => entry.Name == "/abs.txt");

        var destination = temp.PathOf("out");
        var result = await ArchiveService.ExtractAsync(archive, destination);

        Assert.Equal(2, result.FilesExtracted);
        Assert.Equal(3, result.SkippedUnsafe);
        Assert.Equal("ok", File.ReadAllText(Path.Combine(destination, "nested", "ok.txt")));
        Assert.Equal("safe", File.ReadAllText(Path.Combine(destination, "safe.txt")));
        Assert.False(File.Exists(Path.Combine(temp.Root, "evil.txt")));
        Assert.False(File.Exists(Path.Combine(temp.Root, "evil2.txt")));
        Assert.False(File.Exists("/abs.txt"));
        Assert.False(File.Exists(Path.Combine(destination, "..", "evil.txt")));
    }

    private static void WriteEntry(ZipArchive zip, string name, string text)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open());
        writer.Write(text);
    }

    [Fact]
    public async Task Overwrite_is_opt_in_and_conflicts_are_listed()
    {
        using var temp = new TempDirectory();
        var source = temp.Write("hello.txt", "new value\n");
        var archive = temp.PathOf("one.zip");
        await ArchiveService.CreateAsync(archive, ArchiveKind.Zip, CompressionPreset.Normal, [source]);

        var destination = temp.PathOf("out");
        Directory.CreateDirectory(destination);
        File.WriteAllText(Path.Combine(destination, "hello.txt"), "old value\n");

        var listing = await ArchiveService.OpenAsync(archive);
        Assert.Equal(new[] { "hello.txt" }, ArchiveService.FindConflicts(listing, destination));

        var skipped = await ArchiveService.ExtractAsync(archive, destination, overwrite: false);
        Assert.Equal(0, skipped.FilesExtracted);
        Assert.Equal(1, skipped.SkippedExisting);
        Assert.Equal("old value\n", File.ReadAllText(Path.Combine(destination, "hello.txt")));

        var overwritten = await ArchiveService.ExtractAsync(archive, destination, overwrite: true);
        Assert.Equal(1, overwritten.FilesExtracted);
        Assert.Equal("new value\n", File.ReadAllText(Path.Combine(destination, "hello.txt")));
    }

    [Fact]
    public async Task Extract_selected_names_only_and_expand_directory_names()
    {
        using var temp = new TempDirectory();
        var archive = await CreatePayloadZipAsync(temp);
        var listing = await ArchiveService.OpenAsync(archive);
        var docsRow = BrowseService.BuildArchiveRows(listing, "").Single(row => row.Name == "payload");
        var page = BrowseService.BuildArchiveRows(listing, "payload").Single(row => row.Name == "sub");
        var names = BrowseService.ExpandEntryNames(listing, page);
        Assert.Contains("payload/sub/nested.txt", names);
        Assert.Contains("payload/sub", names);
        Assert.DoesNotContain("payload/hello.txt", names);

        var destination = temp.PathOf("only-sub");
        var result = await ArchiveService.ExtractAsync(archive, destination, names.ToList());
        Assert.Equal(2, result.FilesExtracted);
        Assert.True(File.Exists(Path.Combine(destination, "payload", "sub", "nested.txt")));
        Assert.True(File.Exists(Path.Combine(destination, "payload", "sub", "中文 名字.txt")));
        Assert.False(File.Exists(Path.Combine(destination, "payload", "hello.txt")));
        Assert.NotNull(docsRow);
    }

    [Fact]
    public async Task Delete_from_zip_removes_files_and_directory_subtrees()
    {
        using var temp = new TempDirectory();
        var archive = await CreatePayloadZipAsync(temp);

        var removed = await ArchiveService.DeleteFromZipAsync(archive, ["payload/sub"]);
        Assert.True(removed >= 2);
        var afterFolder = await ArchiveService.OpenAsync(archive);
        Assert.DoesNotContain(afterFolder.Entries, entry => entry.Name.StartsWith("payload/sub"));
        Assert.Contains(afterFolder.Entries, entry => entry.Name == "payload/hello.txt");

        var removedFile = await ArchiveService.DeleteFromZipAsync(archive, ["payload/hello.txt"]);
        Assert.Equal(1, removedFile);
        var afterFile = await ArchiveService.OpenAsync(archive);
        Assert.DoesNotContain(afterFile.Entries, entry => entry.Name == "payload/hello.txt");

        var noop = await ArchiveService.DeleteFromZipAsync(archive, ["payload/does-not-exist"]);
        Assert.Equal(0, noop);

        // Still a valid zip that a different reader accepts.
        using (var zip = ZipFile.OpenRead(archive))
        {
            Assert.Null(zip.GetEntry("payload/hello.txt"));
            Assert.Null(zip.GetEntry("payload/sub/nested.txt"));
        }
    }

    [Fact]
    public async Task Delete_from_non_zip_throws_archive_exception()
    {
        using var temp = new TempDirectory();
        temp.Write("payload/a.txt", "a");
        var tar = temp.PathOf("a.tar");
        await ArchiveService.CreateAsync(tar, ArchiveKind.Tar, CompressionPreset.Normal, [temp.PathOf("payload")]);
        await Assert.ThrowsAsync<ArchiveException>(() => ArchiveService.DeleteFromZipAsync(tar, ["payload/a.txt"]));
    }

    [Fact]
    public async Task Test_detects_a_corrupt_stored_zip_entry_by_crc()
    {
        using var temp = new TempDirectory();
        var source = temp.Write("data.txt", "hello crc test\n");
        var archive = temp.PathOf("stored.zip");
        await ArchiveService.CreateAsync(archive, ArchiveKind.Zip, CompressionPreset.Store, [source]);

        var good = await ArchiveService.TestAsync(archive);
        Assert.True(good.Ok, good.Failure);
        Assert.Equal(1, good.FilesTested);
        Assert.Equal((long)"hello crc test\n".Length, good.BytesTested);

        var bytes = await File.ReadAllBytesAsync(archive);
        var index = FindSequence(bytes, Encoding.ASCII.GetBytes("hello crc test"));
        Assert.True(index > 0);
        bytes[index] ^= 0x01;
        await File.WriteAllBytesAsync(archive, bytes);

        var bad = await ArchiveService.TestAsync(archive);
        Assert.False(bad.Ok);
        Assert.NotNull(bad.Failure);
        Assert.Contains("CRC", bad.Failure!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Test_reports_a_truncated_zip_as_failure_instead_of_throwing()
    {
        using var temp = new TempDirectory();
        var archive = await CreatePayloadZipAsync(temp);
        var bytes = await File.ReadAllBytesAsync(archive);
        await File.WriteAllBytesAsync(archive, bytes[..(bytes.Length - 12)]);

        var result = await ArchiveService.TestAsync(archive);
        Assert.False(result.Ok);
        Assert.NotNull(result.Failure);
    }

    private static int FindSequence(byte[] haystack, byte[] needle)
    {
        for (var i = 0; i <= haystack.Length - needle.Length; i++)
        {
            var found = true;
            for (var j = 0; j < needle.Length; j++)
                if (haystack[i + j] != needle[j]) { found = false; break; }
            if (found) return i;
        }
        return -1;
    }

    [Fact]
    public async Task Preview_decodes_text_truncates_and_flags_binary()
    {
        using var temp = new TempDirectory();
        temp.Write("docs/notes.txt", "hello preview");
        temp.WriteBytes("docs/data.bin", [0, 1, 2, 3, 0, 255, 42]);
        var archive = temp.PathOf("preview.zip");
        await ArchiveService.CreateAsync(archive, ArchiveKind.Zip, CompressionPreset.Normal, [temp.PathOf("docs")]);

        var listing = await ArchiveService.OpenAsync(archive);
        var text = listing.Entries.Single(entry => entry.Name == "docs/notes.txt");
        var preview = await ArchiveService.PreviewAsync(archive, text);
        Assert.True(preview.IsText);
        Assert.Equal("hello preview", preview.Text);
        Assert.False(preview.Truncated);

        var truncated = await ArchiveService.PreviewAsync(archive, text, maxBytes: 5);
        Assert.True(truncated.IsText);
        Assert.True(truncated.Truncated);
        Assert.Equal("hello", truncated.Text);

        var binary = listing.Entries.Single(entry => entry.Name == "docs/data.bin");
        var binaryPreview = await ArchiveService.PreviewAsync(archive, binary);
        Assert.False(binaryPreview.IsText);
        Assert.Equal("", binaryPreview.Text);

        var fromDisk = await ArchiveService.PreviewFileAsync(temp.PathOf("docs/notes.txt"));
        Assert.True(fromDisk.IsText);
        Assert.Equal("hello preview", fromDisk.Text);
    }

    [Fact]
    public async Task Create_from_a_file_uses_its_file_name_and_never_archives_the_target_itself()
    {
        using var temp = new TempDirectory();
        var source = temp.Write("payload/hello.txt", "self test\n");
        temp.Write("payload/other.txt", "other\n");

        // The target archive lives inside the selected source folder.
        var archive = temp.PathOf("payload/self.zip");
        File.WriteAllText(archive, "placeholder");
        var created = await ArchiveService.CreateAsync(archive, ArchiveKind.Zip, CompressionPreset.Normal,
            [temp.PathOf("payload")]);
        Assert.True(created.FilesAdded >= 2);

        var listing = await ArchiveService.OpenAsync(archive);
        Assert.DoesNotContain(listing.Entries, entry => entry.Name == "payload/self.zip");
        Assert.Contains(listing.Entries, entry => entry.Name == "payload/hello.txt");

        var singleArchive = temp.PathOf("single.zip");
        await ArchiveService.CreateAsync(singleArchive, ArchiveKind.Zip, CompressionPreset.Normal, [source]);
        var single = await ArchiveService.OpenAsync(singleArchive);
        Assert.Contains(single.Entries, entry => entry.Name == "hello.txt");
    }

    [Fact]
    public async Task Create_rejects_duplicate_top_level_names()
    {
        using var temp = new TempDirectory();
        temp.Write("one/same.txt", "one");
        temp.Write("two/same.txt", "two");
        var archive = temp.PathOf("dup.zip");
        var ex = await Assert.ThrowsAsync<ArchiveException>(() =>
            ArchiveService.CreateAsync(archive, ArchiveKind.Zip, CompressionPreset.Normal,
                [temp.PathOf("one/same.txt"), temp.PathOf("two/same.txt")]));
        Assert.Contains("同名", ex.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(archive));
    }

    [Fact]
    public async Task Cancelling_create_throws_and_leaves_no_temp_file()
    {
        using var temp = new TempDirectory();
        temp.Write("payload/a.txt", new string('a', 200_000));
        temp.Write("payload/b.txt", new string('b', 200_000));
        var archive = temp.PathOf("cancelled.zip");
        using var cts = new CancellationTokenSource();
        var progress = new InlineProgress<ArchiveProgress>(p =>
        {
            if (p.Completed == 1) cts.Cancel();
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ArchiveService.CreateAsync(archive, ArchiveKind.Zip, CompressionPreset.Store,
                [temp.PathOf("payload")], progress, cts.Token));

        Assert.False(File.Exists(archive));
        Assert.Empty(Directory.GetFiles(temp.Root, ".zipster-*.tmp"));
    }

    private sealed class InlineProgress<T> : IProgress<T>
    {
        private readonly Action<T> _handler;

        public InlineProgress(Action<T> handler) => _handler = handler;

        public void Report(T value) => _handler(value);
    }

    [Fact]
    public async Task Format_is_sniffed_from_content_not_extension()
    {
        using var temp = new TempDirectory();
        var archive = await CreatePayloadZipAsync(temp);
        var renamed = temp.PathOf("renamed.bin");
        File.Move(archive, renamed);
        var listing = await ArchiveService.OpenAsync(renamed);
        Assert.Equal(ArchiveKind.Zip, listing.Kind);

        var fake = temp.Write("fake.zip", "this is not a zip");
        await Assert.ThrowsAsync<ArchiveException>(() => ArchiveService.OpenAsync(fake));

        var empty = temp.Write("empty.zip", "");
        await Assert.ThrowsAsync<ArchiveException>(() => ArchiveService.OpenAsync(empty));
    }

    [Fact]
    public void Archive_kind_helpers_describe_extensions_and_creation_support()
    {
        Assert.Equal(ArchiveKind.TarGz, ArchiveKinds.FromExtension("a.tar.gz"));
        Assert.Equal(ArchiveKind.TarGz, ArchiveKinds.FromExtension("a.TGZ"));
        Assert.Equal(ArchiveKind.SevenZip, ArchiveKinds.FromExtension("a.7z"));
        Assert.Null(ArchiveKinds.FromExtension("a.txt"));
        Assert.True(ArchiveKinds.CanCreate(ArchiveKind.Zip));
        Assert.True(ArchiveKinds.CanCreate(ArchiveKind.TarGz));
        Assert.False(ArchiveKinds.CanCreate(ArchiveKind.Rar));
        Assert.False(ArchiveKinds.CanDelete(ArchiveKind.Tar));
    }

    [Fact]
    public void Crc32_matches_known_vectors()
    {
        Assert.Equal(0xCBF43926u, Crc32.Compute("123456789"u8));
        var bytes = Encoding.UTF8.GetBytes("hello streaming");
        var state = Crc32.Update(Crc32.Initial, bytes.AsSpan(0, 5));
        state = Crc32.Update(state, bytes.AsSpan(5));
        Assert.Equal(Crc32.Compute(bytes), Crc32.Complete(state));
    }
}
