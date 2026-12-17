using Avalonia.Controls;
using AvaloniaEdit;
using Forge.Services;

namespace Forge.Tests;

/// <summary>A headless Forge window with an isolated state file and a temporary workspace.</summary>
internal sealed class ForgeUi : IDisposable
{
    private ForgeUi(string root, MainView view, Window window, string stateFile)
    {
        Root = root;
        View = view;
        Window = window;
        StateFile = stateFile;
    }

    public string Root { get; }

    public string WorkspacePath => Path.Combine(Root, "workspace");

    public string StateFile { get; }

    public MainView View { get; }

    public Window Window { get; }

    public TextEditor Editor => TestUi.Find<TextEditor>(Window);

    public static ForgeUi Open(string? root = null, bool seed = true)
    {
        root ??= CreateTempRoot();
        var workspace = Path.Combine(root, "workspace");
        if (seed) SeedWorkspace(workspace);
        var stateFile = Path.Combine(root, "state.json");
        var view = new MainView
        {
            Store = new ForgeStateStore(stateFile),
            RestoreSavedState = false,
            EnableLanguageServer = false,
        };
        var window = new Window { Width = 1200, Height = 800, Content = view };
        window.Show();
        TestUi.Settle(window);
        return new ForgeUi(root, view, window, stateFile);
    }

    public static string CreateTempRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "ForgeM1-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    public static string CreateWorkspaceRoot(string root)
    {
        var workspace = Path.Combine(root, "workspace");
        SeedWorkspace(workspace);
        return workspace;
    }

    public static void SeedWorkspace(string workspace)
    {
        Directory.CreateDirectory(workspace);
        Directory.CreateDirectory(Path.Combine(workspace, "sub"));
        Directory.CreateDirectory(Path.Combine(workspace, "ignored", "bin"));
        Directory.CreateDirectory(Path.Combine(workspace, "ignored", "obj"));
        File.WriteAllText(Path.Combine(workspace, "hello.txt"), "hello\nworld\n");
        File.WriteAllText(Path.Combine(workspace, "notes.md"), "# Notes\n");
        File.WriteAllText(Path.Combine(workspace, "sub", "Component.arazor"),
            "<TextBlock Text=\"hello\" />\n");
        File.WriteAllText(Path.Combine(workspace, "sub", "Other.txt"), "other\n");
        File.WriteAllText(Path.Combine(workspace, "ignored", "bin", "skip.txt"), "skip\n");
        File.WriteAllText(Path.Combine(workspace, "ignored", "obj", "skip.txt"), "skip\n");
    }

    public void Dispose()
    {
        View.Shutdown();
        Window.Close();
        TestUi.Settle(Window);
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
