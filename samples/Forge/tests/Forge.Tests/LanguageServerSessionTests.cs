using Forge.Lsp;
using Xunit;

namespace Forge.Tests;

public sealed class LanguageServerSessionTests
{
    [Fact]
    public async Task Production_lsp_session_serves_a_loaded_arazor_project()
    {
        var root = LspProbeClient.RepoRoot();
        var server = LanguageServerLocator.FindArazorServer();
        var dotnet = LanguageServerLocator.FindDotnet();
        Assert.NotNull(server);
        Assert.NotNull(dotnet);
        var workspace = Path.Combine(root, "demo", "Arazor.Demo");
        var card = Path.Combine(workspace, "Components", "Card.arazor");
        var counter = Path.Combine(workspace, "Components", "Counter.arazor");
        const string text = "<StackPanel>\n    <Counter Title=\"@Title\" Noisy=\"@nope\" />\n</StackPanel>\n\n@code {\n    [Param] public string Title { get; set; }\n}\n";
        var logPath = Path.Combine(Path.GetTempPath(), "forge-lsp-session-" + Guid.NewGuid().ToString("N") + ".log");

        await using var session = await LanguageServerSession.StartAsync(workspace, dotnet!, server!, logPath);
        Assert.Equal("arazor-language-server", session.ServerName);

        var firstDiagnostics = new TaskCompletionSource<IReadOnlyList<LspDiagnostic>>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.DiagnosticsPublished += (uri, version, diagnostics) =>
        {
            if (uri == LanguageServerSession.UriFromFilePath(card) && diagnostics.Count > 0)
                firstDiagnostics.TrySetResult(diagnostics);
        };
        await session.DidOpenAsync(card, text, 1);
        var diagnostics = await firstDiagnostics.Task.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.NotEmpty(diagnostics);
        Assert.Contains(diagnostics, diagnostic => diagnostic.Message.Length > 0);
        Assert.All(diagnostics, diagnostic =>
        {
            Assert.Equal(card, diagnostic.FilePath);
            Assert.NotEqual(default, diagnostic.Range);
        });

        static LspPosition PositionOf(string source, string needle, int offset = 0)
        {
            var index = source.IndexOf(needle, StringComparison.Ordinal) + offset;
            var line = source[..index].Count(character => character == '\n');
            var column = index - (source.LastIndexOf('\n', Math.Max(0, index - 1)) + 1);
            return new LspPosition(line, column);
        }

        var hover = await session.HoverAsync(card, PositionOf(text, "<Counter", 2));
        Assert.NotNull(hover);
        Assert.Contains("Counter", hover!.Text, StringComparison.Ordinal);
        var definition = await session.DefinitionAsync(card, PositionOf(text, "<Counter", 2));
        Assert.Contains(definition, location => location.FilePath == counter);
        var references = await session.ReferencesAsync(card, PositionOf(text, "Title="));
        Assert.NotEmpty(references);
        var highlights = await session.DocumentHighlightsAsync(card, PositionOf(text, "Title="));
        Assert.NotEmpty(highlights);
        var prepare = await session.PrepareRenameAsync(card, PositionOf(text, "<Counter", 2));
        Assert.NotNull(prepare);

        // Completion falls back to directive completion without depending on project symbols.
        const string partial = "<StackPanel>\n    <TextBlock @\n</StackPanel>\n";
        var secondDiagnostics = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.DiagnosticsPublished += (_, version, _) =>
        {
            if (version == 2) secondDiagnostics.TrySetResult(true);
        };
        await session.DidChangeAsync(card, partial, 2);
        await secondDiagnostics.Task.WaitAsync(TimeSpan.FromSeconds(30));
        var completion = await session.CompletionAsync(card, new LspPosition(1, 16));
        Assert.Contains(completion, item => item.Label == "@content");
    }
}
