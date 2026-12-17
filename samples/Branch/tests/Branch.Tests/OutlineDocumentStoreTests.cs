using Branch.Models;
using Branch.Services;
using Xunit;

namespace Branch.Tests;

public sealed class OutlineDocumentStoreTests
{
    [Fact]
    public void Save_and_load_round_trip_the_hierarchy_titles_and_expanded_state()
    {
        var path = Path.Combine(TestData.NewDirectory(), "nested.branch.json");
        var deep = new OutlineNode(title: "深层的孩子");
        var child = new OutlineNode(title: "折叠的子项", expanded: false, children: new[] { deep });
        var root = new OutlineNode(title: "根", children: new[] { child });
        var expected = new OutlineSession(path, new[] { root });

        Assert.Null(OutlineDocumentStore.Save(path, expected));

        var loaded = OutlineDocumentStore.Load(path).Session;
        Assert.NotNull(loaded);
        Assert.Single(loaded!.Roots);
        Assert.Equal("根", loaded.Roots[0].Title);
        Assert.False(loaded.Roots[0].Children[0].Expanded);
        Assert.Equal("深层的孩子", loaded.Roots[0].Children[0].Children[0].Title);
        Assert.Same(loaded.Roots[0], loaded.Roots[0].Children[0].Parent);
    }

    [Fact]
    public void Missing_and_duplicate_ids_are_repaired_on_load()
    {
        var path = Path.Combine(TestData.NewDirectory(), "ids.branch.json");
        File.WriteAllText(path, """
            {
              "version": 1,
              "roots": [
                { "title": "no id", "children": [ { "title": "also no id" } ] },
                { "id": "11111111-1111-1111-1111-111111111111", "title": "one" },
                { "id": "11111111-1111-1111-1111-111111111111", "title": "duplicate", "expanded": false }
              ]
            }
            """);

        var session = OutlineDocumentStore.Load(path).Session;
        Assert.NotNull(session);
        var nodes = session!.AllNodes().ToArray();
        Assert.Equal(4, nodes.Length);
        Assert.All(nodes, node => Assert.NotEqual(Guid.Empty, node.Id));
        Assert.Equal(nodes.Length, nodes.Select(node => node.Id).Distinct().Count());
        Assert.Equal("no id", nodes[0].Title);
        Assert.False(nodes[^1].Expanded);
    }

    [Fact]
    public void Unsupported_versions_and_broken_json_are_reported()
    {
        var directory = TestData.NewDirectory();
        var path = Path.Combine(directory, "broken.branch.json");
        File.WriteAllText(path, "{ nope");
        Assert.NotNull(OutlineDocumentStore.Load(path).Error);

        File.WriteAllText(path, "{\"version\":2,\"roots\":[]}");
        Assert.Contains("版本", OutlineDocumentStore.Load(path).Error);
    }

    [Fact]
    public void Missing_version_is_rejected_and_missing_fields_get_defaults()
    {
        var path = Path.Combine(TestData.NewDirectory(), "versionless.branch.json");
        File.WriteAllText(path, "{\"roots\":[{\"title\":\"no title value\"}]}");
        var result = OutlineDocumentStore.Load(path);
        Assert.NotNull(result.Error);
        Assert.Contains("缺失", result.Error);

        File.WriteAllText(path, "{\"version\":1,\"roots\":[{\"title\":\"only title\"}]}");
        var session = OutlineDocumentStore.Load(path).Session;
        Assert.NotNull(session);
        Assert.True(session!.Roots[0].Expanded);
        Assert.Empty(session.Roots[0].Children);
    }
}
