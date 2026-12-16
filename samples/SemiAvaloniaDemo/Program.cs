using Avalonia;

namespace SemiAvaloniaDemo;

internal static class Program
{
    // Avalonia wants a single-threaded apartment on Windows.
    [STAThread]
    public static void Main(string[] args) => BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    // The application is started the Avalonia way, in C#: there is no XAML anywhere in this project.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace();
}
