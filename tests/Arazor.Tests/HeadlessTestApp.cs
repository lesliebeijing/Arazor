using Avalonia;
using Avalonia.Headless;
using Avalonia.Skia;
using Arazor.Demo;

[assembly: AvaloniaTestApplication(typeof(Arazor.Tests.HeadlessTestApp))]

namespace Arazor.Tests;

/// <summary>Headless platform with real Skia rendering so tests can interact and take screenshots.</summary>
public static class HeadlessTestApp
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .UseSkia();
}
