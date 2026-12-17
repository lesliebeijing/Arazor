using Avalonia.Controls;
using Avalonia.Input;

namespace Inkstone;

public sealed class MainWindow : Window
{
    public MainWindow()
    {
        Title = "Inkstone";
        Width = 1360;
        Height = 860;
        MinWidth = 1040;
        MinHeight = 680;

        var view = new MainView();
        Content = view;
        Closing += (_, _) => view.StopForClose();
        KeyDown += (_, e) => view.HandleWindowKey(e);
    }
}
