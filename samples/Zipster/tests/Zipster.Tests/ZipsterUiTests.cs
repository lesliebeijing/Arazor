using Avalonia.Headless.XUnit;
using Xunit;

namespace Zipster.Tests;

public sealed class ZipsterUiTests
{
    private static async Task<string> CreateUiZipAsync(TempDirectory temp)
    {
        temp.Write("payload/hello.txt", "hello ui preview\n");
        temp.Write("payload/docs/guide.md", "# Guide\n");
        var archive = temp.PathOf("ui.zip");
        await ArchiveService.CreateAsync(archive, ArchiveKind.Zip, CompressionPreset.Normal, [temp.PathOf("payload")]);
        return archive;
    }

    [AvaloniaFact]
    public async Task Opening_a_zip_lists_children_previews_text_and_navigates()
    {
        using var temp = new TempDirectory();
        var archive = await CreateUiZipAsync(temp);
        var (window, view) = TestUi.Open();
        try
        {
            await view.OpenArchiveAsync(archive);
            TestUi.Settle(window);

            Assert.Equal(ViewKind.Archive, view.CurrentView);
            Assert.NotNull(view.CurrentListing);
            Assert.Equal(ArchiveKind.Zip, view.CurrentListing!.Kind);
            Assert.Equal(2, view.Rows.Count);
            Assert.Equal("..", view.Rows[0].Name);
            Assert.Equal(view.Rows.Count, view.FileList!.ItemCount);
            Assert.Contains("已打开", view.CurrentStatus);

            var payload = view.Rows.Single(row => row.Name == "payload");
            await view.EnterRowAsync(payload);
            TestUi.Settle(window);
            Assert.Equal("payload", view.CurrentArchiveFolder);
            Assert.Contains(view.Rows, row => row.Name == "hello.txt");
            Assert.Contains(view.Rows, row => row.Name == "docs");

            var hello = view.Rows.Single(row => row.Name == "hello.txt");
            await view.SelectRowAsync(hello);
            TestUi.Settle(window);
            Assert.Equal("hello.txt", view.PreviewTitle);
            Assert.Equal("hello ui preview\n", view.PreviewText);
            Assert.Equal(hello, view.CurrentSelection);

            var docs = view.Rows.Single(row => row.Name == "docs");
            await view.EnterRowAsync(docs);
            TestUi.Settle(window);
            Assert.Equal("payload/docs", view.CurrentArchiveFolder);
            Assert.Contains(view.Rows, row => row.Name == "guide.md");

            await view.GoUpAsync();
            Assert.Equal("payload", view.CurrentArchiveFolder);
            await view.GoUpAsync();
            Assert.Equal("", view.CurrentArchiveFolder);

            await view.GoUpAsync();
            TestUi.Settle(window);
            Assert.Equal(ViewKind.Directory, view.CurrentView);
            Assert.Contains(view.Rows, row => row.Name == "ui.zip");
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task A_directory_view_lists_archives_and_previews_text_files()
    {
        using var temp = new TempDirectory();
        await CreateUiZipAsync(temp);
        temp.Write("notes.txt", "hello from notes\n");

        var (window, view) = TestUi.Open();
        try
        {
            await view.OpenDirectoryAsync(temp.Root);
            TestUi.Settle(window);

            Assert.Equal(ViewKind.Directory, view.CurrentView);
            Assert.Equal("..", view.Rows[0].Name);
            var archiveRow = view.Rows.Single(row => row.Name == "ui.zip");
            Assert.Equal(BrowseItemKind.Archive, archiveRow.Kind);
            Assert.Equal(ArchiveKind.Zip, archiveRow.ArchiveKind);
            Assert.Equal("ZIP 压缩文件", archiveRow.TypeText);

            var notes = view.Rows.Single(row => row.Name == "notes.txt");
            await view.SelectRowAsync(notes);
            TestUi.Settle(window);
            Assert.Equal("hello from notes\n", view.PreviewText);

            await view.EnterRowAsync(archiveRow);
            TestUi.Settle(window);
            Assert.Equal(ViewKind.Archive, view.CurrentView);
            Assert.Equal(Path.GetFullPath(temp.PathOf("ui.zip")), view.CurrentArchive);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Extract_selected_and_all_work_and_conflicts_ask_for_confirmation()
    {
        using var temp = new TempDirectory();
        var archive = await CreateUiZipAsync(temp);
        var (window, view) = TestUi.Open();
        try
        {
            await view.OpenArchiveAsync(archive);
            await view.EnterRowAsync(view.Rows.Single(row => row.Name == "payload"));
            await view.SelectRowAsync(view.Rows.Single(row => row.Name == "hello.txt"));

            var selectedDestination = temp.PathOf("out-selected");
            await view.ExtractSelectedAsync(selectedDestination);
            TestUi.Settle(window);
            Assert.True(File.Exists(Path.Combine(selectedDestination, "payload", "hello.txt")));
            Assert.False(File.Exists(Path.Combine(selectedDestination, "payload", "docs", "guide.md")));
            Assert.Contains("已解压 1 个文件", view.CurrentStatus);

            var allDestination = temp.PathOf("out-all");
            await view.ExtractAllAsync(allDestination);
            Assert.True(File.Exists(Path.Combine(allDestination, "payload", "docs", "guide.md")));

            await view.BeginExtractToAsync(allDestination, selectedOnly: false);
            TestUi.Settle(window);
            Assert.True(view.HasModal);
            Assert.Equal("覆盖已有文件？", view.DialogHeading);
            Assert.Contains("同名文件", view.DialogMessage);

            await view.ConfirmModalAsync();
            TestUi.Settle(window);
            Assert.False(view.HasModal);
            Assert.Contains("已解压", view.CurrentStatus);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Add_dialog_defaults_to_a_zip_beside_the_selection_and_opens_the_created_archive()
    {
        using var temp = new TempDirectory();
        temp.Write("payload/hello.txt", "hello add\n");
        var (window, view) = TestUi.Open();
        try
        {
            await view.OpenDirectoryAsync(temp.Root);
            var payload = view.Rows.Single(row => row.Name == "payload");
            await view.SelectRowAsync(payload);
            TestUi.Settle(window);

            view.BeginAddArchive();
            TestUi.Settle(window);
            Assert.True(view.IsAddDialogOpen);
            Assert.Equal(Path.Combine(temp.Root, "payload.zip"), view.AddDialogDefaultPath);

            var target = temp.PathOf("created.zip");
            await view.SubmitAddDialogAsync(target, ArchiveKind.Zip, CompressionPreset.Fast);
            TestUi.Settle(window);

            Assert.False(view.IsAddDialogOpen);
            Assert.True(File.Exists(target));
            Assert.Equal(ViewKind.Archive, view.CurrentView);
            Assert.Equal(target, view.CurrentArchive);
            Assert.Contains(view.Rows, row => row.Name == "payload");
            Assert.Contains(view.CurrentListing!.Entries, entry => entry.Name == "payload/hello.txt");
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Delete_updates_the_listing_and_test_shows_a_result_dialog()
    {
        using var temp = new TempDirectory();
        var archive = await CreateUiZipAsync(temp);
        var (window, view) = TestUi.Open();
        try
        {
            await view.OpenArchiveAsync(archive);
            await view.EnterRowAsync(view.Rows.Single(row => row.Name == "payload"));
            await view.SelectRowAsync(view.Rows.Single(row => row.Name == "hello.txt"));

            await view.DeleteSelectedAsync();
            TestUi.Settle(window);
            Assert.DoesNotContain(view.CurrentListing!.Entries, entry => entry.Name == "payload/hello.txt");
            Assert.DoesNotContain(view.Rows, row => row.Name == "hello.txt");
            Assert.Contains("已删除", view.CurrentStatus);

            await view.TestArchiveAsync();
            TestUi.Settle(window);
            Assert.True(view.HasModal);
            Assert.Equal("测试结果", view.DialogHeading);
            Assert.Contains("通过", view.DialogMessage);

            view.DismissModal();
            Assert.False(view.HasModal);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task A_corrupt_archive_reports_an_error_and_keeps_the_previous_view()
    {
        using var temp = new TempDirectory();
        var archive = await CreateUiZipAsync(temp);
        var fake = temp.Write("notreally.zip", "this is not an archive");
        var (window, view) = TestUi.Open();
        try
        {
            await view.OpenArchiveAsync(archive);
            TestUi.Settle(window);
            var previousArchive = view.CurrentArchive;

            await view.OpenArchiveAsync(fake);
            TestUi.Settle(window);

            Assert.Equal(ViewKind.Archive, view.CurrentView);
            Assert.Equal(previousArchive, view.CurrentArchive);
            Assert.Contains("无法", view.CurrentStatus);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Sorting_reorders_the_rows_and_clears_the_selection()
    {
        using var temp = new TempDirectory();
        await CreateUiZipAsync(temp);
        temp.Write("alpha.txt", "a");
        temp.Write("zeta.txt", "z");
        var (window, view) = TestUi.Open();
        try
        {
            await view.OpenDirectoryAsync(temp.Root);
            var alpha = view.Rows.Single(row => row.Name == "alpha.txt");
            await view.SelectRowAsync(alpha);

            view.SortBy(SortColumn.Name);
            TestUi.Settle(window);
            Assert.Equal("..", view.Rows[0].Name);
            Assert.Equal("payload", view.Rows[1].Name);
            Assert.Equal("zeta.txt", view.Rows[2].Name);
            Assert.Equal("alpha.txt", view.Rows[^1].Name);
            Assert.Null(view.CurrentSelection);

            view.SortBy(SortColumn.Name);
            TestUi.Settle(window);
            Assert.Equal("payload", view.Rows[1].Name);
            Assert.Equal("alpha.txt", view.Rows[2].Name);
        }
        finally
        {
            window.Close();
        }
    }
}
