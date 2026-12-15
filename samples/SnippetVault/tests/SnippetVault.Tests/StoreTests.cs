using System.Text.Json;
using SnippetVault.Models;
using SnippetVault.Services;
using Xunit;

namespace SnippetVault.Tests;

public sealed class StoreTests
{
    [Fact]
    public void Export_and_import_round_trip_with_fresh_ids()
    {
        var store = new SnippetStore(Path.Combine(TestData.NewDirectory(), "snippets.json"));
        var exportDirectory = TestData.NewDirectory();
        var exportPath = Path.Combine(exportDirectory, "export.json");
        var original = new Snippet
        {
            Id = Guid.NewGuid(),
            Title = "Exported",
            Language = "SQL",
            Tags = new[] { "db", "query" },
            Content = "select 1;",
            IsFavorite = true,
            CreatedAtUtc = DateTimeOffset.UtcNow.AddDays(-1),
            UpdatedAtUtc = DateTimeOffset.UtcNow,
        };

        store.Write(exportPath, new[] { original });

        using (var document = JsonDocument.Parse(File.ReadAllText(exportPath)))
        {
            var root = document.RootElement;
            Assert.Equal(1, root.GetProperty("version").GetInt32());
            var entry = Assert.Single(root.GetProperty("snippets").EnumerateArray());
            Assert.Equal("Exported", entry.GetProperty("title").GetString());
            Assert.True(entry.GetProperty("isFavorite").GetBoolean());
        }
        Assert.Empty(Directory.GetFiles(exportDirectory, "*.tmp"));

        var read = Assert.Single(store.Read(exportPath));
        Assert.Equal(original.Id, read.Id);
        Assert.Equal("Exported", read.Title);
        Assert.Equal(new[] { "db", "query" }, read.Tags);
        Assert.True(read.IsFavorite);

        using var stream = File.OpenRead(exportPath);
        var imported = Assert.Single(store.Import(stream));
        Assert.NotEqual(original.Id, imported.Id);
        Assert.Equal("Exported", imported.Title);
        Assert.Equal("select 1;", imported.Content);
        Assert.Equal(new[] { "db", "query" }, imported.Tags);
        Assert.True(imported.IsFavorite);
    }

    [Fact]
    public void Missing_file_loads_as_an_empty_library()
    {
        var store = new SnippetStore(Path.Combine(TestData.NewDirectory(), "missing.json"));

        var result = store.Load();

        Assert.Empty(result.Snippets);
        Assert.Null(result.Error);
    }

    [Fact]
    public void Unsupported_version_is_rejected()
    {
        var path = Path.Combine(TestData.NewDirectory(), "snippets.json");
        File.WriteAllText(path, "{\"version\":2,\"snippets\":[]}");
        var store = new SnippetStore(path);

        Assert.Throws<InvalidDataException>(() => store.Read(path));
    }
}
