using Avalonia;
using Avalonia.Headless;
using Avalonia.Skia;
using Xunit;

[assembly: AvaloniaTestApplication(typeof(Forge.Tests.HeadlessApp))]
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Forge.Tests;

public static class HeadlessApp
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<Forge.App>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .UseSkia();
}
