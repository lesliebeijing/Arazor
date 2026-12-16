using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;

namespace TKCodeArcDemo;

public sealed class App : Application
{
    // Arc registers itself on the AppBuilder (Program.cs); the Application class needs nothing from it.
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
