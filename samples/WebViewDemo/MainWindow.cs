using Avalonia.Controls;

namespace WebViewDemo;

public sealed class MainWindow : Window
{
    public MainWindow()
    {
        Title = "Arazor · NativeWebView";
        Width = 1200;
        Height = 820;
        MinWidth = 920;
        MinHeight = 600;
        Content = new MainView();
    }
}
