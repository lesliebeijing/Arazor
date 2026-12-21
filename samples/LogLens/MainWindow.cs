using Avalonia.Controls;

namespace LogLens;

/// <summary>The window of the application. What it shows is a component, written in MainView.arazor.</summary>
public sealed class MainWindow : Window
{
    public MainWindow()
    {
        Title = "LogLens";
        Width = 1280;
        Height = 800;
        MinWidth = 960;
        MinHeight = 600;
        Content = new MainView();
    }
}
