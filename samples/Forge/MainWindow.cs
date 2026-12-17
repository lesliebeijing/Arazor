using Avalonia.Controls;

namespace Forge;

public sealed class MainWindow : Window
{
    public MainWindow()
    {
        Title = "Forge";
        Width = 1360;
        Height = 860;
        MinWidth = 900;
        MinHeight = 560;
        View = new MainView();
        Content = View;
        Closed += (_, _) => View.Shutdown();
    }

    public MainView View { get; }
}
