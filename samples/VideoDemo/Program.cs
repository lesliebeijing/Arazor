using Avalonia;
using TKCode.Arc;

namespace VideoDemo;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args) => BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .UseArc(arc => arc
                .UseArcControls()
                .UseArcVideoNative()
                .WithTheme(t => t.Appearance(ArcAppearance.System).Accent(ArcAccentPreset.Blue)))
            .LogToTrace();
}
