using Avalonia;
using Avalonia.Headless;

[assembly: AvaloniaTestApplication(typeof(Branch.Tests.HeadlessApp))]

namespace Branch.Tests;

internal static class HeadlessApp
{
    // The application on the platform without a window, drawing with real Skia.
    public static AppBuilder BuildAvaloniaApp() => TestApp.Build<App>();
}
