using Avalonia.Controls;

namespace Zipster;

public sealed class MainWindow : Window
{
    public MainWindow()
    {
        Title = "Zipster · Arazor";
        Width = 1360;
        Height = 840;
        MinWidth = 1100;
        MinHeight = 700;

        var view = new MainView();
        Content = view;
        Closing += (_, _) => view.StopForClose();
    }
}
