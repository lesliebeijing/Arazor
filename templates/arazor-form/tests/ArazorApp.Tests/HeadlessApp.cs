using Avalonia;
using Avalonia.Headless;

// What runs the tests on the headless platform: the application of the project being tested, started without a window.
[assembly: AvaloniaTestApplication(typeof(ArazorApp.Tests.HeadlessApp))]

namespace ArazorApp.Tests;

internal static class HeadlessApp
{
    // The application on the platform without a window, drawing with real Skia.
    public static AppBuilder BuildAvaloniaApp() => TestApp.Build<App>();
}
