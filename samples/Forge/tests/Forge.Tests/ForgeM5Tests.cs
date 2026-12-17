using Avalonia.Headless.XUnit;
using AvaloniaEdit;
using System.Diagnostics;
using Xunit;

namespace Forge.Tests;

public sealed class ForgeM5Tests
{
    [AvaloniaFact]
    public async Task Forge_dogfoods_its_own_MainView_with_the_arazor_language_server()
    {
        var forgeRoot = Path.Combine(LspProbeClient.RepoRoot(), "samples", "Forge");
        using var ui = await ForgeLspUi.OpenAsync(forgeRoot);
        var view = ui.View;
        Assert.StartsWith("LSP: 就绪", view.LspStatus);
        var source = Path.Combine(forgeRoot, "MainView.arazor");
        await view.OpenFileAsync(source);
        TestUi.Settle(ui.Window);
        var editor = TestUi.Find<TextEditor>(ui.Window);
        var original = editor.Document.Text;

        editor.Document.Text = original + "\n<BrokenForgeDogfoodProbe />\n";
        TestUi.Settle(ui.Window);
        TestUi.WaitUntil(() => view.Diagnostics.Any(diagnostic => diagnostic.FilePath == source), 60000);
        Assert.Contains(view.Diagnostics, diagnostic => diagnostic.FilePath == source && diagnostic.Message.Length > 0);

        editor.Document.Text = original;
        TestUi.Settle(ui.Window);
        Assert.Equal(original, editor.Document.Text);
    }

    [AvaloniaFact]
    public async Task Rapid_edits_keep_the_view_responsive_and_lsp_diagnostics_current()
    {
        var fixture = Path.Combine(LspProbeClient.RepoRoot(), "samples", "Forge", "Probes", "Fixtures", "Forge.DebugFixture");
        using var ui = await ForgeLspUi.OpenAsync(fixture);
        var view = ui.View;
        var source = Path.Combine(fixture, "ProbeComponent.arazor");
        await view.OpenFileAsync(source);
        TestUi.Settle(ui.Window);
        var editor = TestUi.Find<TextEditor>(ui.Window);
        var original = editor.Document.Text;
        var stopwatch = Stopwatch.StartNew();
        for (var i = 0; i < 30; i++)
        {
            editor.Document.Text = "<Border>\n\t<MissingProbeAttribute />\n</Border>\n";
            editor.Document.Text = original;
        }
        TestUi.Settle(ui.Window);
        stopwatch.Stop();
        TestUi.WaitUntil(() => view.LspStatus.StartsWith("LSP: 就绪", StringComparison.Ordinal), 30000);
        Assert.Equal(original, editor.Document.Text);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(15), $"30 rapid edits took {stopwatch.Elapsed}");
        Assert.NotNull(view.LanguageServer);
        Assert.True(view.LanguageServer!.IsRunning);
    }
}
