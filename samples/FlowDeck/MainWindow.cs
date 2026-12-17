using Avalonia.Controls;
using Avalonia.Input;

namespace FlowDeck;

/// <summary>The window of the application. Its content is a component, written in MainView.arazor.</summary>
public sealed class MainWindow : Window
{
    public MainWindow()
    {
        Title = "FlowDeck";
        Width = 1280;
        Height = 800;
        MinWidth = 960;
        MinHeight = 620;
        var view = new MainView();
        Content = view;
        Closing += (_, _) => view.FlushBeforeClose();
        KeyDown += (_, e) => view.HandleWindowKey(e);
    }
}
