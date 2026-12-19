using Avalonia.Controls;

namespace VideoDemo;

public sealed class MainWindow : Window
{
    public MainWindow()
    {
        Title = "Arazor · VideoPlayer";
        Width = 1180;
        Height = 820;
        MinWidth = 860;
        MinHeight = 600;
        Content = new MainView();
    }
}
