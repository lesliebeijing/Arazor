using Avalonia.Controls;
using Avalonia.Input;

namespace SnippetVault;

/// <summary>The window of the application. What it shows is a component, written in MainView.arazor.</summary>
public sealed class MainWindow : Window
{
    public MainWindow()
    {
        Title = "Snippet Vault";
        Width = 1180;
        Height = 760;
        MinWidth = 980;
        MinHeight = 640;
        var view = new MainView();
        Content = view;
        KeyDown += (_, e) => view.HandleWindowKey(e);
    }
}
