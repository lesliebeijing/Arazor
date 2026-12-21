using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using SnippetVault.Models;
using SnippetVault.Services;
using Xunit;

namespace SnippetVault.Tests;

public sealed class ImportExportTests
{
    [AvaloniaFact]
    public void Import_appends_with_new_ids_clears_filters_and_export_round_trips()
    {
        var (window, view) = VaultUi.OpenFreshApp();
        VaultUi.CreateSnippet(window, "Existing", "C#", "existing", "existing body");
        TestUi.SetText(window, "搜索标题、语言、标签或正文", "does not match");

        var importPath = Path.Combine(TestData.NewDirectory(), "import.json");
        var sourceStore = new SnippetStore(importPath);
        var source = new Snippet
        {
            Id = Guid.NewGuid(),
            Title = "Imported",
            Language = "SQL",
            Tags = new[] { "new" },
            Content = "imported body",
            IsFavorite = true,
        };
        sourceStore.Write(importPath, new[] { source });

        using (var stream = File.OpenRead(importPath))
            view.ImportSnippetsFromStream(stream);

        Assert.Equal(2, view.Snippets.Count);
        var imported = Assert.Single(view.Snippets, snippet => snippet.Title == "Imported");
        Assert.NotEqual(source.Id, imported.Id);
        Assert.True(imported.IsFavorite);
        Assert.Equal(new[] { "new" }, imported.Tags);
        Assert.Equal("", TestUi.Find<TextBox>(window, box => box.PlaceholderText == "搜索标题、语言、标签或正文").Text);
        Assert.Equal(2, view.VisibleSnippets.Count);
        Assert.Contains(TestUi.FindAll<TextBlock>(window), text => text.Text == "已导入 1 个片段。");

        using var export = new MemoryStream();
        view.ExportSnippetsToStream(export);
        export.Position = 0;
        var roundTrip = new SnippetStore(Path.Combine(TestData.NewDirectory(), "unused.json")).Read(export);

        Assert.Equal(2, roundTrip.Count);
        Assert.Contains(roundTrip, snippet => snippet.Title == "Existing");
        Assert.Contains(roundTrip, snippet => snippet.Title == "Imported");
        Assert.Contains(TestUi.FindAll<TextBlock>(window), text => text.Text == "已导出 2 个片段。");
    }
}
