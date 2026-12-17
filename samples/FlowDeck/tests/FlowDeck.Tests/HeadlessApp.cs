using Avalonia;
using Avalonia.Headless;
using Avalonia.Skia;
using FlowDeck;

[assembly: AvaloniaTestApplication(typeof(FlowDeck.Tests.HeadlessApp))]

namespace FlowDeck.Tests;

public static class HeadlessApp
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .UseSkia();
}
