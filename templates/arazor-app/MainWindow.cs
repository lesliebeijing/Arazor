using Avalonia.Controls;

namespace ArazorApp;

/// <summary>The window of the application. What it shows is a component, written in MainView.arazor.</summary>
public sealed class MainWindow : Window
{
    public MainWindow()
    {
        Title = "ArazorApp";
        Width = 560;
        Height = 440;
        MinWidth = 400;
        MinHeight = 320;
        Content = new MainView();
    }
}
