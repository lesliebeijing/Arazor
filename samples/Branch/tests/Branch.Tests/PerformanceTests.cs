using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Branch.Components;
using Branch.Models;
using Branch.Services;
using Xunit;

namespace Branch.Tests;

public sealed class PerformanceTests
{
    private readonly ITestOutputHelper _output;

    public PerformanceTests(ITestOutputHelper output) => _output = output;

    [AvaloniaFact]
    public void A_hundred_level_chain_renders_and_collapses()
    {
        var path = Path.Combine(TestData.NewDirectory(), "deep.branch.json");
        var depth = 100;
        Assert.Null(OutlineDocumentStore.Save(path, new OutlineSession(path, new[] { Chain(depth) })));
        TestData.SetDocument(path);
        var watch = Stopwatch.StartNew();
        var (window, view) = BranchUi.OpenApp();
        watch.Stop();
        var session = view.SessionForTests;
        var controlCount = TestUi.Descendants(window).OfType<Control>().Count();
        _output.WriteLine($"depth {depth}: open {watch.ElapsedMilliseconds} ms, " +
                          $"live views {session.LiveNodeViews}, controls {controlCount}");
        Assert.Equal(depth, session.LiveNodeViews);

        var root = session.Roots[0];
        watch.Restart();
        session.ToggleExpanded(root);
        TestUi.Settle(window);
        watch.Stop();
        _output.WriteLine($"depth {depth}: collapse {watch.ElapsedMilliseconds} ms, live views {session.LiveNodeViews}");
        Assert.Equal(1, session.LiveNodeViews);

        watch.Restart();
        session.ToggleExpanded(root);
        TestUi.Settle(window);
        watch.Stop();
        _output.WriteLine($"depth {depth}: expand {watch.ElapsedMilliseconds} ms, live views {session.LiveNodeViews}");
        Assert.Equal(depth, session.LiveNodeViews);
        window.Close();
    }

    [AvaloniaFact]
    public void Five_hundred_and_one_thousand_node_outlines_are_measured()
    {
        MeasureForest(500, 20, 24);
        MeasureForest(1000, 40, 24);
    }

    [AvaloniaFact]
    public void A_title_change_reaches_disk_after_the_debounce()
    {
        var path = Path.Combine(TestData.NewDirectory(), "latency.branch.json");
        Assert.Null(OutlineDocumentStore.Save(path,
            new OutlineSession(path, new[] { new OutlineNode(title: "Before") })));
        TestData.SetDocument(path);
        var (window, view) = BranchUi.OpenApp();
        var root = view.SessionForTests.Roots[0];
        var box = TestUi.Find<OutlineNodeView>(window, item => ReferenceEquals(item.Node, root)).TitleBox!;
        var watch = Stopwatch.StartNew();
        box.Text = "After";
        TestUi.WaitUntil(window, () => ReadFirstTitle(path) == "After", 3000, 5);
        watch.Stop();
        _output.WriteLine($"title change to auto-save: {watch.ElapsedMilliseconds} ms (includes 600 ms debounce)");
        Assert.Equal("After", ReadFirstTitle(path));
        window.Close();
    }

    private void MeasureForest(int total, int rootCount, int childrenPerRoot)
    {
        var path = Path.Combine(TestData.NewDirectory(), $"forest-{total}.branch.json");
        var roots = new OutlineNode[rootCount];
        for (var i = 0; i < rootCount; i++)
        {
            var children = new OutlineNode[childrenPerRoot];
            for (var j = 0; j < childrenPerRoot; j++)
                children[j] = new OutlineNode(title: $"item {i}.{j}");
            roots[i] = new OutlineNode(title: $"root {i}", children: children);
        }
        var saved = new OutlineSession(path, roots);
        Assert.Equal(total, saved.CountNodes());
        Assert.Null(OutlineDocumentStore.Save(path, saved));
        TestData.SetDocument(path);

        var watch = Stopwatch.StartNew();
        var (window, view) = BranchUi.OpenApp();
        watch.Stop();
        var session = view.SessionForTests;
        var controlCount = TestUi.Descendants(window).OfType<Control>().Count();
        _output.WriteLine($"{total} nodes: open {watch.ElapsedMilliseconds} ms, " +
                          $"live views {session.LiveNodeViews}, controls {controlCount}");
        Assert.Equal(total, session.LiveNodeViews);

        watch.Restart();
        session.CollapseAll();
        TestUi.Settle(window);
        watch.Stop();
        _output.WriteLine($"{total} nodes: collapse all {watch.ElapsedMilliseconds} ms, live views {session.LiveNodeViews}");
        window.Close();
    }

    private static OutlineNode Chain(int depth)
    {
        OutlineNode? node = null;
        for (var i = depth - 1; i >= 0; i--)
            node = new OutlineNode(title: $"level {i}", children: node == null ? null : new[] { node });
        return node!;
    }

    private static string? ReadFirstTitle(string path)
    {
        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
            return document.RootElement.GetProperty("roots")[0].GetProperty("title").GetString();
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException)
        {
            return null;
        }
    }
}
