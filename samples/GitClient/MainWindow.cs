using Avalonia.Controls;

namespace GitClient;

public sealed class MainWindow : Window
{
    public MainWindow()
    {
        Title = "GitClient · Arazor";
        Width = 1360;
        Height = 840;
        MinWidth = 1080;
        MinHeight = 640;
        Content = new MainView();
    }
}
