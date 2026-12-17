using Avalonia.Controls;
using Forge.Services;

namespace Forge.Tests;

/// <summary>A real Forge window over a real Arazor workspace, with its language server enabled.</summary>
internal sealed class ForgeLspUi : IDisposable
{
    private ForgeLspUi(string root, string workspacePath, MainView view, Window window)
    {
        Root = root;
        WorkspacePath = workspacePath;
        View = view;
        Window = window;
    }

    public string Root { get; }

    public string WorkspacePath { get; }

    public MainView View { get; }

    public Window Window { get; }

    public static async Task<ForgeLspUi> OpenAsync(string workspacePath, bool enableLanguageServer = true)
    {
        var root = Path.Combine(Path.GetTempPath(), "ForgeM2-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var view = new MainView
        {
            Store = new ForgeStateStore(Path.Combine(root, "state.json")),
            RestoreSavedState = false,
            EnableLanguageServer = enableLanguageServer,
            LanguageServerLogDirectory = Path.Combine(root, "logs"),
        };
        var window = new Window { Width = 1300, Height = 820, Content = view };
        window.Show();
        TestUi.Settle(window);
        await view.OpenWorkspaceAsync(workspacePath);
        TestUi.Settle(window);
        return new ForgeLspUi(root, workspacePath, view, window);
    }

    public void Dispose()
    {
        View.Shutdown();
        Window.Close();
        TestUi.Settle(Window);
        try { Directory.Delete(Root, recursive: true); } catch (IOException) { }
    }
}
