using System.Diagnostics;
using System.Text.Json.Nodes;
using Xunit;

namespace Forge.Tests;

public sealed class LspProbeTests
{
    private readonly ITestOutputHelper _output;

    public LspProbeTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public async Task The_arazor_lsp_starts_as_a_stdio_subprocess_and_publishes_diagnostics()
    {
        var root = LspProbeClient.RepoRoot();
        var workspace = Path.Combine(root, "samples", "Inkstone");
        await using var client = await LspProbeClient.StartAsync(workspace);

        var initWatch = Stopwatch.StartNew();
        var initialized = await client.InitializeAsync(workspace);
        initWatch.Stop();
        Assert.NotNull(initialized);
        Assert.Equal("arazor-language-server", initialized!["serverInfo"]?["name"]?.GetValue<string>());

        var capabilities = initialized["capabilities"]!.AsObject();
        _output.WriteLine("capabilities: " + string.Join(", ", capabilities.Select(pair => pair.Key)));
        Assert.Equal(2, capabilities["textDocumentSync"]?["change"]?.GetValue<int>());
        Assert.NotNull(capabilities["hoverProvider"]);
        Assert.NotNull(capabilities["definitionProvider"]);
        Assert.NotNull(capabilities["referencesProvider"]);
        Assert.NotNull(capabilities["documentHighlightProvider"]);
        Assert.NotNull(capabilities["completionProvider"]);
        Assert.NotNull(capabilities["renameProvider"]);

        var looseDirectory = Path.Combine(Path.GetTempPath(), "ForgeLsp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(looseDirectory);
        var loose = Path.Combine(looseDirectory, "Loose.arazor");
        var uri = new Uri(loose).AbsoluteUri;
        const string broken = "<StackPanel>\n    <TextBlock Text=\"x\"\n</StackPanel>\n";
        var diagnosticsWatch = Stopwatch.StartNew();
        await client.NotifyAsync("textDocument/didOpen", new
        {
            textDocument = new { uri, languageId = "arazor", version = 1, text = broken },
        });
        var published = await client.WaitForNotificationAsync("textDocument/publishDiagnostics",
            parameters => parameters["uri"]?.GetValue<string>() == uri, 30000);
        diagnosticsWatch.Stop();
        var diagnostics = published["diagnostics"]!.AsArray();
        Assert.NotEmpty(diagnostics);
        Assert.Contains(diagnostics, diagnostic => diagnostic?["code"]?.GetValue<string>() == "ARZ0001");
        _output.WriteLine($"initialize: {initWatch.ElapsedMilliseconds} ms; first diagnostics: {diagnosticsWatch.ElapsedMilliseconds} ms; " +
                          $"code={diagnostics[0]?["code"]}; message={diagnostics[0]?["message"]}");

        await client.NotifyAsync("textDocument/didChange", new
        {
            textDocument = new { uri, version = 2 },
            contentChanges = new[] { new { text = "<StackPanel />\n" } },
        });
        var cleared = await client.WaitForNotificationAsync("textDocument/publishDiagnostics",
            parameters => parameters["uri"]?.GetValue<string>() == uri && parameters["version"]?.GetValue<int>() == 2);
        Assert.Empty(cleared["diagnostics"]!.AsArray());

        // Directive completion requires no project. It shows the client can send requests and read the answer.
        const string partial = "<StackPanel>\n    <TextBlock @\n</StackPanel>\n";
        await client.NotifyAsync("textDocument/didChange", new
        {
            textDocument = new { uri, version = 3 },
            contentChanges = new[] { new { text = partial } },
        });
        await client.WaitForNotificationAsync("textDocument/publishDiagnostics",
            parameters => parameters["uri"]?.GetValue<string>() == uri && parameters["version"]?.GetValue<int>() == 3);
        var completion = await client.RequestAsync("textDocument/completion", new
        {
            textDocument = new { uri },
            position = new { line = 1, character = 16 },
        });
        Assert.NotNull(completion);
        var items = completion is JsonArray array ? array : completion!["items"]?.AsArray();
        Assert.NotNull(items);
        Assert.Contains(items!, item => item?["label"]?.GetValue<string>() == "@content");
        _output.WriteLine($"completion items: {items!.Count}; first labels: " +
                          string.Join(", ", items!.Take(4).Select(item => item?["label"]?.GetValue<string>())));
    }

    [Fact]
    public async Task Lsp_navigation_requests_answer_for_a_loaded_arazor_project()
    {
        var root = LspProbeClient.RepoRoot();
        var workspace = Path.Combine(root, "demo", "Arazor.Demo");
        var card = Path.Combine(workspace, "Components", "Card.arazor");
        var counter = Path.Combine(workspace, "Components", "Counter.arazor");
        const string text = "<StackPanel>\n    <Counter Title=\"@Title\" Noisy=\"@nope\" />\n</StackPanel>\n\n@code {\n    [Param] public string Title { get; set; }\n}\n";
        var uri = new Uri(card).AbsoluteUri;

        await using var client = await LspProbeClient.StartAsync(workspace);
        var initialized = await client.InitializeAsync(workspace);
        Assert.NotNull(initialized);
        await client.NotifyAsync("textDocument/didOpen", new
        {
            textDocument = new { uri, languageId = "arazor", version = 1, text },
        });
        await client.WaitForNotificationAsync("textDocument/publishDiagnostics",
            parameters => parameters["uri"]?.GetValue<string>() == uri &&
                          parameters["diagnostics"]!.AsArray().Count > 0, 30000);

        object Cursor(string piece, int into = 0)
        {
            var index = text.IndexOf(piece, StringComparison.Ordinal) + into;
            var prefix = text[..index];
            var line = prefix.Count(c => c == '\n');
            var character = index - (prefix.LastIndexOf('\n') + 1);
            return new { line, character };
        }

        var watch = Stopwatch.StartNew();
        var hover = await client.RequestAsync("textDocument/hover", new { textDocument = new { uri }, position = Cursor("<Counter", 2) });
        Assert.NotNull(hover);
        Assert.True(hover!.ToJsonString().Contains("Counter", StringComparison.Ordinal), hover.ToJsonString());

        var definition = await client.RequestAsync("textDocument/definition", new { textDocument = new { uri }, position = Cursor("<Counter", 2) });
        Assert.NotNull(definition);
        Assert.Contains(new Uri(counter).AbsoluteUri, definition!.ToJsonString(), StringComparison.Ordinal);

        var references = await client.RequestAsync("textDocument/references", new
        {
            textDocument = new { uri },
            position = Cursor("Title=", 0),
            context = new { includeDeclaration = true },
        });
        Assert.NotNull(references);
        Assert.True(references!.AsArray().Count > 0);

        var highlights = await client.RequestAsync("textDocument/documentHighlight", new { textDocument = new { uri }, position = Cursor("Title=", 0) });
        Assert.NotNull(highlights);
        Assert.True(highlights!.AsArray().Count > 0);

        var prepare = await client.RequestAsync("textDocument/prepareRename", new { textDocument = new { uri }, position = Cursor("<Counter", 2) });
        Assert.NotNull(prepare);
        var rename = await client.RequestAsync("textDocument/rename", new
        {
            textDocument = new { uri },
            position = Cursor("<Counter", 2),
            newName = "CounterProbe",
        });
        Assert.NotNull(rename);
        Assert.Contains("CounterProbe", rename!.ToJsonString(), StringComparison.Ordinal);
        watch.Stop();
        _output.WriteLine($"hover/definition/references/highlight/prepareRename/rename: {watch.ElapsedMilliseconds} ms; " +
                          $"hover={hover.ToJsonString()[..Math.Min(180, hover.ToJsonString().Length)]}");
    }

    [Fact]
    public async Task Lsp_server_can_run_from_a_relocated_folder_with_spaces_and_non_ascii()
    {
        var root = LspProbeClient.RepoRoot();
        var source = Path.Combine(root, "src", "Arazor.LanguageServer", "bin", "Debug", "net10.0");
        var relocated = Path.Combine(Path.GetTempPath(), "Forge LSP 测试 " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(relocated);
        try
        {
            foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            {
                var target = Path.Combine(relocated, Path.GetRelativePath(source, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target);
            }
            var workspace = Path.Combine(root, "samples", "Inkstone");
            await using var client = await LspProbeClient.StartAsync(workspace, Path.Combine(relocated, "Arazor.LanguageServer.dll"));
            var initialized = await client.InitializeAsync(workspace);
            Assert.NotNull(initialized);
            Assert.Equal("arazor-language-server", initialized!["serverInfo"]?["name"]?.GetValue<string>());
            _output.WriteLine($"relocated server initialized; files={Directory.EnumerateFiles(relocated, "*", SearchOption.AllDirectories).Count()}");
        }
        finally
        {
            try { Directory.Delete(relocated, true); } catch { }
        }
    }
}
