using Avalonia.Controls;
using Avalonia.Input;

namespace Branch;

public sealed class MainWindow : Window
{
    public MainWindow()
    {
        Title = "Branch";
        Width = 1100;
        Height = 760;
        MinWidth = 820;
        MinHeight = 560;

        var view = new MainView();
        Content = view;
        Closing += (_, _) => view.StopForClose();
        KeyDown += (_, e) => view.HandleWindowKey(e);
    }
}
