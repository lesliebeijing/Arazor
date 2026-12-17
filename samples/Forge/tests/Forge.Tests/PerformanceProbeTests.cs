using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using AvaloniaEdit;
using Xunit;

namespace Forge.Tests;

public sealed class PerformanceProbeTests
{
    private readonly ITestOutputHelper _output;

    public PerformanceProbeTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public void Repo_file_enumeration_baseline()
    {
        var root = LspProbeClient.RepoRoot();
        var watch = Stopwatch.StartNew();
        var files = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                        && !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                        && !path.Contains($"{Path.DirectorySeparatorChar}.git{Path.DirectorySeparatorChar}"))
            .ToList();
        watch.Stop();
        _output.WriteLine($"repository files (minus bin/obj/.git): {files.Count}; enumeration={watch.ElapsedMilliseconds} ms");
        Assert.NotEmpty(files);
    }

    [AvaloniaFact]
    public void AvaloniaEdit_loads_a_five_megabyte_document()
    {
        var view = new Forge.Probes.ProbeView();
        var window = new Window { Width = 1100, Height = 760, Content = view };
        window.Show();
        TestUi.Settle(window);
        var editor = TestUi.Find<TextEditor>(view);
        editor.ApplyTemplate();
        TestUi.Settle(window);
        var line = "    public sealed class PerfRow { public int Id { get; set; } } // xxxxxxxxxxxxxxxxxxxx\n";
        var builder = new System.Text.StringBuilder(5_300_000);
        for (var i = 0; i < 60_000; i++) builder.Append(line);
        var text = builder.ToString();
        _output.WriteLine($"large document chars={text.Length:N0}; lines=60,000");

        var watch = Stopwatch.StartNew();
        editor.Text = text;
        TestUi.Settle(window);
        watch.Stop();
        _output.WriteLine($"set text + layout/render tick: {watch.ElapsedMilliseconds} ms; document lines={editor.Document.LineCount}");
        Assert.Equal(60_001, editor.Document.LineCount); // trailing newline makes the empty last line
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), $"5MB document took too long: {watch.Elapsed}");
        editor.Document.Insert(0, "// edited\n");
        TestUi.Settle(window);
        Assert.StartsWith("// edited\n", editor.Text);
        window.Close();
    }
}
