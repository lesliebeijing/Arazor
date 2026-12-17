using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using AvaloniaEdit;
using Forge.Services;
using Xunit;

namespace Forge.Tests;

public sealed class ForgeM1Tests
{
    [AvaloniaFact]
    public async Task Workspace_tree_expands_and_editor_edits_then_saves_a_file()
    {
        using var ui = ForgeUi.Open();
        await ui.View.OpenWorkspaceAsync(ui.WorkspacePath);
        TestUi.Settle(ui.Window);

        Assert.True(ui.View.HasWorkspace);
        Assert.Equal(ui.WorkspacePath, ui.View.WorkspacePath);
        Assert.DoesNotContain(ui.View.FileRows, row => row.Node.Name == "skip.txt");
        var sub = Assert.Single(ui.View.FileRows, row => row.Node.Name == "sub");
        Assert.Equal(0, sub.Depth);

        ui.View.TreeList!.SelectedItem = sub;
        TestUi.Settle(ui.Window);
        Assert.Contains(ui.View.FileRows, row => row.Node.Name == "Component.arazor" && row.Depth == 1);

        var file = Path.Combine(ui.WorkspacePath, "hello.txt");
        await ui.View.OpenFileAsync(file);
        TestUi.Settle(ui.Window);
        Assert.NotNull(ui.View.ActiveTab);
        Assert.Equal(file, ui.View.ActiveTab!.FilePath);
        Assert.Same(ui.View.ActiveTab.Document, ui.Editor.Document);
        Assert.Equal("hello\nworld\n", ui.Editor.Text);

        ui.Editor.Document.Insert(0, "edited\n");
        TestUi.Settle(ui.Window);
        Assert.True(ui.View.ActiveTab.IsDirty.Value);
        Assert.Contains("●", ui.View.ActiveTab.TabLabel);

        await ui.View.CloseActiveTabAsync();
        Assert.Single(ui.View.Tabs); // unsaved work is not closed silently

        Assert.True(await ui.View.SaveActiveTabAsync());
        TestUi.Settle(ui.Window);
        Assert.False(ui.View.ActiveTab!.IsDirty.Value);
        Assert.Equal("edited\nhello\nworld\n", await File.ReadAllTextAsync(file));

        await ui.View.CloseActiveTabAsync();
        TestUi.Settle(ui.Window);
        Assert.Empty(ui.View.Tabs);
        Assert.Null(ui.View.ActiveTab);
    }

    [AvaloniaFact]
    public async Task Quick_open_and_command_palette_are_keyboard_operable()
    {
        using var ui = ForgeUi.Open();
        await ui.View.OpenWorkspaceAsync(ui.WorkspacePath);
        TestUi.Settle(ui.Window);
        await ui.View.OpenFileAsync(Path.Combine(ui.WorkspacePath, "hello.txt"));
        TestUi.Settle(ui.Window);

        ui.Editor.Focus();
        TestUi.Settle(ui.Window);
        TestUi.Key(ui.Window, PhysicalKey.P, RawInputModifiers.Control);
        TestUi.Settle(ui.Window);
        Assert.True(ui.View.PaletteVisible);
        Assert.Equal("快速打开文件", ui.View.PaletteTitle);
        Assert.True(ui.View.PaletteItems.Count > 0);

        ui.View.PaletteBox!.Text = "notes";
        TestUi.Settle(ui.Window);
        Assert.All(ui.View.PaletteItems, item => Assert.Contains("notes", item.Detail, StringComparison.OrdinalIgnoreCase));
        ui.View.PaletteList!.SelectedIndex = 0;
        TestUi.Key(ui.Window, PhysicalKey.Enter);
        TestUi.WaitUntil(() => ui.View.ActiveTab?.FileName == "notes.md");
        Assert.False(ui.View.PaletteVisible);
        Assert.Equal(Path.Combine(ui.WorkspacePath, "notes.md"), ui.View.ActiveTab!.FilePath);

        ui.Editor.Document.Insert(0, "changed\n");
        TestUi.Settle(ui.Window);
        TestUi.Key(ui.Window, PhysicalKey.P, RawInputModifiers.Control | RawInputModifiers.Shift);
        TestUi.Settle(ui.Window);
        Assert.Equal("命令面板", ui.View.PaletteTitle);
        ui.View.PaletteBox!.Text = "保存";
        TestUi.Settle(ui.Window);
        Assert.Contains(ui.View.PaletteItems, item => item.Title == "保存当前文件");
        ui.View.PaletteList!.SelectedIndex = 0;
        TestUi.Key(ui.Window, PhysicalKey.Enter);
        TestUi.WaitUntil(() => !ui.View.ActiveTab!.IsDirty.Value);
        Assert.StartsWith("changed\n# Notes", await File.ReadAllTextAsync(ui.View.ActiveTab!.FilePath));
    }

    [AvaloniaFact]
    public async Task State_restores_workspace_tabs_active_file_and_expanded_folder()
    {
        using var rootLease = new TemporaryDirectory();
        var workspace = ForgeUi.CreateWorkspaceRoot(rootLease.DirectoryPath);
        var stateFile = Path.Combine(rootLease.DirectoryPath, "state.json");

        var first = new MainView { Store = new ForgeStateStore(stateFile), RestoreSavedState = false, EnableLanguageServer = false };
        var firstWindow = new Window { Width = 1200, Height = 800, Content = first };
        firstWindow.Show();
        TestUi.Settle(firstWindow);
        await first.OpenWorkspaceAsync(workspace);
        TestUi.Settle(firstWindow);
        first.TreeList!.SelectedItem = first.FileRows.First(row => row.Node.Name == "sub");
        TestUi.Settle(firstWindow);
        await first.OpenFileAsync(Path.Combine(workspace, "hello.txt"));
        await first.OpenFileAsync(Path.Combine(workspace, "notes.md"));
        TestUi.Settle(firstWindow);
        first.Shutdown();
        firstWindow.Close();
        TestUi.Settle(firstWindow);

        var restored = new MainView { Store = new ForgeStateStore(stateFile), RestoreSavedState = false, EnableLanguageServer = false };
        var restoredWindow = new Window { Width = 1200, Height = 800, Content = restored };
        restoredWindow.Show();
        TestUi.Settle(restoredWindow);
        await restored.RestoreStateAsync();
        TestUi.Settle(restoredWindow);

        Assert.True(restored.HasWorkspace);
        Assert.Equal(workspace, restored.WorkspacePath);
        Assert.Equal(2, restored.Tabs.Count);
        Assert.Equal(Path.Combine(workspace, "notes.md"), restored.ActiveTab!.FilePath);
        Assert.Contains(restored.FileRows, row => row.Node.Name == "Component.arazor" && row.Depth == 1);
        Assert.All(restored.Tabs, tab => Assert.False(tab.IsDirty.Value));

        restored.Shutdown();
        restoredWindow.Close();
        TestUi.Settle(restoredWindow);
    }

    [AvaloniaFact]
    public async Task External_change_reloads_a_clean_file_and_preserves_dirty_text()
    {
        using var ui = ForgeUi.Open();
        await ui.View.OpenWorkspaceAsync(ui.WorkspacePath);
        var file = Path.Combine(ui.WorkspacePath, "hello.txt");
        await ui.View.OpenFileAsync(file);
        TestUi.Settle(ui.Window);
        var tab = ui.View.ActiveTab!;

        await File.WriteAllTextAsync(file, "from disk\n");
        TestUi.WaitUntil(() => tab.Document.Text == "from disk\n", 8000);
        Assert.False(tab.IsDirty.Value);

        ui.Editor.Document.Insert(0, "my edit\n");
        TestUi.Settle(ui.Window);
        await File.WriteAllTextAsync(file, "outside again\n");
        TestUi.WaitUntil(() => tab.HasExternalChange.Value, 8000);
        Assert.Contains("my edit", tab.Document.Text, StringComparison.Ordinal);
        Assert.True(ui.View.HasExternalConflict);

        await ui.View.ReloadActiveFromDiskAsync();
        TestUi.Settle(ui.Window);
        Assert.Equal("outside again\n", tab.Document.Text);
        Assert.False(tab.IsDirty.Value);
        Assert.False(tab.HasExternalChange.Value);
        Assert.False(ui.View.HasExternalConflict);
    }

    [AvaloniaFact]
    public void Command_registry_has_workspace_and_editor_commands()
    {
        var view = new MainView { RestoreSavedState = false };
        Assert.NotNull(view.Commands.Find("workspace.open"));
        Assert.NotNull(view.Commands.Find("file.save"));
        Assert.NotNull(view.Commands.Find("palette.quickOpen"));
        Assert.NotNull(view.Commands.Find("palette.commands"));
    }

    [AvaloniaFact]
    public async Task Open_arazor_file_switches_textmate_to_the_arazor_grammar()
    {
        using var ui = ForgeUi.Open();
        await ui.View.OpenWorkspaceAsync(ui.WorkspacePath);
        await ui.View.OpenFileAsync(Path.Combine(ui.WorkspacePath, "sub", "Component.arazor"));
        TestUi.Settle(ui.Window);
        Assert.Equal("source.arazor", ui.View.ActiveGrammarScope);
        Assert.Contains(ui.Editor.TextArea.TextView.LineTransformers,
            transformer => transformer.GetType().Name == "TextMateColoringTransformer");
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory()
        {
            DirectoryPath = Path.Combine(Path.GetTempPath(), "ForgeM1-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(DirectoryPath);
        }

        public string DirectoryPath { get; }

        public void Dispose()
        {
            try { Directory.Delete(DirectoryPath, recursive: true); } catch (IOException) { }
        }
    }
}
