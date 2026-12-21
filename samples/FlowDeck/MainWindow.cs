using Avalonia.Controls;

namespace FlowDeck;

/// <summary>The window of the application. What it shows is a component, written in MainView.arazor.</summary>
public sealed class MainWindow : Window
{
    public MainWindow()
    {
        Title = "FlowDeck";
        Width = 1280;
        Height = 800;
        MinWidth = 960;
        MinHeight = 620;
        Content = new MainView();
    }
}
