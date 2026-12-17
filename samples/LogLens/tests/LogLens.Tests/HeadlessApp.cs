using Avalonia;
using Avalonia.Headless;
using Avalonia.Skia;
using LogLens;

[assembly: AvaloniaTestApplication(typeof(LogLens.Tests.HeadlessApp))]

namespace LogLens.Tests;

public static class HeadlessApp
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .UseSkia();
}
