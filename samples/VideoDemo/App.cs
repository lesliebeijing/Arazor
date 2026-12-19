using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;

namespace VideoDemo;

public sealed class App : Application
{
    // Arc registers its controls, themes and video backend on the AppBuilder in Program.cs.
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow();

        base.OnFrameworkInitializationCompleted();
    }
}
