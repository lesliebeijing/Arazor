using Avalonia;
using Avalonia.Headless;
using Avalonia.Skia;
using SnippetVault;

[assembly: AvaloniaTestApplication(typeof(SnippetVault.Tests.HeadlessApp))]

namespace SnippetVault.Tests;

public static class HeadlessApp
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .UseSkia();
}
