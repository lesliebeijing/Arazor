using Avalonia.Headless.XUnit;
using Avalonia.Input;
using System.Diagnostics;
using Xunit;

namespace Forge.Tests;

public sealed class ForgeM2Tests
{
    private const string CardText =
        "<StackPanel>\n    <Counter Title=\"@Title\" Noisy=\"@nope\" />\n</StackPanel>\n\n@code {\n    [Param] public string Title { get; set; }\n}\n";

    [AvaloniaFact]
    public async Task Lsp_view_surfaces_diagnostics_hover_definition_references_and_highlights()
    {
        using var ui = await ForgeLspUi.OpenAsync(Path.Combine(LspProbeClient.RepoRoot(), "demo", "Arazor.Demo"));
        var view = ui.View;
        Assert.StartsWith("LSP: 就绪", view.LspStatus);
        Assert.NotNull(view.LanguageServer);

        var card = Path.Combine(ui.WorkspacePath, "Components", "Card.arazor");
        var counter = Path.Combine(ui.WorkspacePath, "Components", "Counter.arazor");
        await view.OpenFileAsync(card);
        TestUi.Settle(ui.Window);
        var editor = TestUi.Find<AvaloniaEdit.TextEditor>(ui.Window);
        editor.Document.Text = CardText;
        TestUi.Settle(ui.Window);
        TestUi.WaitUntil(() => view.DiagnosticCount > 0, 30000);
        Assert.Contains(view.Diagnostics, diagnostic => diagnostic.FilePath == card);

        await view.Commands.ExecuteAsync("view.problems");
        TestUi.Settle(ui.Window);
        Assert.True(view.ProblemsVisible);
        Assert.NotNull(view.ProblemsList);
        Assert.NotEmpty(view.Diagnostics);

        var counterAt = CardText.IndexOf("<Counter", StringComparison.Ordinal) + 2;
        editor.CaretOffset = counterAt;
        TestUi.Settle(ui.Window);
        await view.RequestHoverAtCaretAsync();
        TestUi.Settle(ui.Window);
        Assert.True(view.HoverVisible);
        Assert.Contains("Counter", view.HoverText, StringComparison.Ordinal);

        var titleAt = CardText.IndexOf("Title=", StringComparison.Ordinal);
        editor.CaretOffset = titleAt;
        TestUi.Settle(ui.Window);
        TestUi.WaitUntil(() => view.DocumentHighlightCount > 0, 10000);

        editor.CaretOffset = counterAt;
        TestUi.Settle(ui.Window);
        await view.GoToDefinitionAsync();
        TestUi.Settle(ui.Window);
        Assert.Equal(counter, view.ActiveTab!.FilePath);

        await view.OpenFileAsync(card);
        TestUi.Settle(ui.Window);
        editor = TestUi.Find<AvaloniaEdit.TextEditor>(ui.Window);
        editor.CaretOffset = titleAt;
        TestUi.Settle(ui.Window);
        await view.FindReferencesAsync();
        TestUi.Settle(ui.Window);
        Assert.True(view.PaletteVisible);
        Assert.Equal("引用", view.PaletteTitle);
        Assert.NotEmpty(view.PaletteItems);
        view.ClosePalette();
    }

    [AvaloniaFact]
    public async Task Lsp_view_completion_and_rename_edit_the_document()
    {
        using var ui = await ForgeLspUi.OpenAsync(
            Path.Combine(LspProbeClient.RepoRoot(), "samples", "Forge", "Probes", "Fixtures", "Forge.DebugFixture"));
        var view = ui.View;
        Assert.StartsWith("LSP: 就绪", view.LspStatus);
        var sourcePath = Path.Combine(ui.WorkspacePath, "ProbeComponent.arazor");
        var original = await File.ReadAllTextAsync(sourcePath);
        await view.OpenFileAsync(sourcePath);
        TestUi.Settle(ui.Window);
        var editor = TestUi.Find<AvaloniaEdit.TextEditor>(ui.Window);

        const string partial = "<StackPanel>\n    <TextBlock @\n</StackPanel>\n";
        editor.Document.Text = partial;
        TestUi.Settle(ui.Window);
        await Task.Delay(350);
        TestUi.Settle(ui.Window);
        editor.CaretOffset = partial.IndexOf("@", StringComparison.Ordinal) + 1;
        TestUi.Settle(ui.Window);
        await view.RequestCompletionAsync();
        TestUi.Settle(ui.Window);
        Assert.True(view.PaletteVisible);
        Assert.Equal("补全建议", view.PaletteTitle);
        var contentIndex = view.PaletteItems.ToList().FindIndex(item => item.Title == "@content");
        Assert.True(contentIndex >= 0);
        view.PaletteList!.SelectedIndex = contentIndex;
        TestUi.Key(ui.Window, PhysicalKey.Enter);
        TestUi.WaitUntil(() => view.ActiveTab!.Document.Text.Contains("@content", StringComparison.Ordinal));
        Assert.False(view.PaletteVisible);

        editor = TestUi.Find<AvaloniaEdit.TextEditor>(ui.Window);
        editor.Document.Text = original;
        TestUi.Settle(ui.Window);
        await Task.Delay(350);
        TestUi.Settle(ui.Window);
        var sumAt = original.IndexOf("var sum", StringComparison.Ordinal) + 4;
        editor.CaretOffset = sumAt;
        TestUi.Settle(ui.Window);
        await view.BeginRenameAsync();
        TestUi.Settle(ui.Window);
        Assert.True(view.RenameVisible);
        Assert.Equal("sum", view.RenameBox!.Text);
        view.RenameBox.Text = "total";
        TestUi.Key(ui.Window, PhysicalKey.Enter);
        TestUi.WaitUntil(() => !view.RenameVisible && view.ActiveTab!.Document.Text.Contains("var total", StringComparison.Ordinal), 15000);
        Assert.Contains("var doubled = total * 2;", view.ActiveTab!.Document.Text, StringComparison.Ordinal);
        // The rename is an unsaved in-memory WorkspaceEdit; M2 never writes on the user's behalf.
        Assert.Contains("var sum", await File.ReadAllTextAsync(sourcePath), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task Lsp_view_restarts_after_the_adapter_exits_and_exposes_its_log()
    {
        using var ui = await ForgeLspUi.OpenAsync(
            Path.Combine(LspProbeClient.RepoRoot(), "samples", "Forge", "Probes", "Fixtures", "Forge.DebugFixture"));
        var view = ui.View;
        Assert.StartsWith("LSP: 就绪", view.LspStatus);
        var first = view.LanguageServer;
        Assert.NotNull(first);
        Assert.NotNull(first!.LogPath);
        Assert.True(File.Exists(first.LogPath), "the language server log should be written at the configured path");

        using (var process = Process.GetProcessById(first.ProcessId))
        {
            process.Kill();
            await process.WaitForExitAsync();
        }
        TestUi.WaitUntil(() => view.LspStatus == "LSP: 已退出", 10000);
        Assert.Null(view.LanguageServer);
        await view.RestartLanguageServerAsync();
        TestUi.Settle(ui.Window);
        Assert.StartsWith("LSP: 就绪", view.LspStatus);
        Assert.NotNull(view.LanguageServer);
        Assert.NotSame(first, view.LanguageServer);

        await view.OpenLanguageServerLogAsync();
        TestUi.Settle(ui.Window);
        Assert.Equal(first.LogPath, view.ActiveTab!.FilePath);
    }
}
