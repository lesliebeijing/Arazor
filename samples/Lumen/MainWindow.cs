using Avalonia.Controls;
using Avalonia.Input;

namespace Lumen;

public sealed class MainWindow : Window
{
    public MainWindow()
    {
        Title = "Lumen";
        Width = 1280;
        Height = 800;
        MinWidth = 1040;
        MinHeight = 680;

        var view = new MainView();
        Content = view;
        Closing += (_, _) => view.StopForClose();
        KeyDown += (_, e) => view.HandleWindowKey(e);
    }
}
