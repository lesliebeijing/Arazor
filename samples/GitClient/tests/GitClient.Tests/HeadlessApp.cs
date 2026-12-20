using Avalonia;
using Avalonia.Headless;
using Avalonia.Skia;
using GitClient;

[assembly: AvaloniaTestApplication(typeof(GitClient.Tests.HeadlessApp))]

namespace GitClient.Tests;

public static class HeadlessApp
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .UseSkia();
}
