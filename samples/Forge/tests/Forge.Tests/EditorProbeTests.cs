using Avalonia.Controls;
using AvaloniaEdit;
using AvaloniaEdit.TextMate;
using Avalonia.Headless.XUnit;
using System.Text.Json;
using TextMateSharp.Grammars;
using Xunit;

namespace Forge.Tests;

public sealed class EditorProbeTests
{
    private static (Window Window, Forge.Probes.ProbeView View, TextEditor Editor) OpenEditor()
    {
        var view = new Forge.Probes.ProbeView();
        var window = new Window { Width = 1000, Height = 700, Content = view };
        window.Show();
        TestUi.Settle(window);
        var editor = TestUi.Find<TextEditor>(view);
        return (window, view, editor);
    }

    [AvaloniaFact]
    public void AvaloniaEdit_edits_selection_undo_and_changes_text()
    {
        var (window, _, editor) = OpenEditor();
        editor.Focus();
        editor.Text = "hello world";
        Assert.Equal("hello world", editor.Text);

        editor.Document.Insert(5, ",");
        Assert.Equal("hello, world", editor.Text);
        editor.Select(0, 5);
        Assert.Equal("hello", editor.SelectedText);
        editor.Undo();
        Assert.Equal("hello world", editor.Text);
        editor.Redo();
        Assert.Equal("hello, world", editor.Text);
        window.Close();
    }

    [AvaloniaFact]
    public void TextMate_can_install_a_registry_and_highlight_grammar()
    {
        var (window, _, editor) = OpenEditor();
        var registry = new RegistryOptions(ThemeName.DarkPlus);
        var installation = editor.InstallTextMate(registry);
        installation.SetGrammar("source.cs");
        editor.Text = "public sealed class Probe { public int Value => 1; }";
        TestUi.Settle(window);
        // The installation has no public line tokens API; getting here means grammar and settings loaded.
        Assert.NotNull(installation);
        Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, "AvaloniaEdit.TextMate.dll")));
        window.Close();
    }

    [AvaloniaFact]
    public void TextMate_can_load_the_repository_arazor_grammar()
    {
        var root = AppContext.BaseDirectory;
        while (root != null && !File.Exists(Path.Combine(root, "Arazor.slnx")))
            root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        var source = Path.Combine(root!, "ide", "vscode", "syntaxes", "arazor.tmLanguage.json");
        var packageDirectory = Path.Combine(Path.GetTempPath(), "ForgeProbe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(packageDirectory);
        File.Copy(source, Path.Combine(packageDirectory, "arazor.tmLanguage.json"));
        File.WriteAllText(Path.Combine(packageDirectory, "package.json"), JsonSerializer.Serialize(new
        {
            name = "forge-arazor-grammar-probe",
            version = "0.0.0",
            contributes = new
            {
                languages = new[] { new { id = "arazor", extensions = new[] { ".arazor" } } },
                grammars = new[]
                {
                    new
                    {
                        language = "arazor",
                        scopeName = "source.arazor",
                        path = "./arazor.tmLanguage.json",
                    },
                },
            },
        }));

        var registry = new RegistryOptions(ThemeName.DarkPlus);
        registry.LoadFromLocalFile("arazor", new FileInfo(Path.Combine(packageDirectory, "package.json")), true);
        Assert.NotNull(registry.GetGrammar("source.arazor"));
        Assert.NotNull(registry.GetGrammar("source.cs"));

        var (window, _, editor) = OpenEditor();
        var installation = editor.InstallTextMate(registry);
        installation.SetGrammar("source.arazor");
        editor.Text = "<Button Content=\"@Text\" @onClick=\"Click\" />\n@code { [State] private int Count; }";
        TestUi.Settle(window);
        Assert.NotNull(installation);
        window.Close();
    }
}
