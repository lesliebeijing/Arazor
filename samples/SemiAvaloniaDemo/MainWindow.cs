using Avalonia.Controls;

namespace SemiAvaloniaDemo;

/// <summary>The window of the application. What it shows is a component, written in MainView.arazor.</summary>
public sealed class MainWindow : Window
{
    public MainWindow()
    {
        Title = "Arazor + Semi.Avalonia";
        Width = 1180;
        Height = 860;
        MinWidth = 900;
        MinHeight = 600;
        Content = new MainView();
    }
}
