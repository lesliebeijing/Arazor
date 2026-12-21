using Avalonia;
using Avalonia.Headless;
using Avalonia.Skia;

namespace Arazor.Testing;

/// <summary>
/// The headless application of a test project. The one line that names it stays in the test project, since it is the
/// application's own <c>App</c> class that is started:
/// <code>
/// [assembly: AvaloniaTestApplication(typeof(HeadlessApp))]
///
/// internal static class HeadlessApp
/// {
///     public static AppBuilder BuildAvaloniaApp() =&gt; TestApp.Build&lt;App&gt;();
/// }
/// </code>
/// </summary>
public static class TestApp
{
    /// <summary>
    /// The application on the platform without a window, drawing with real Skia: what a test reads off the controls is
    /// what is drawn, fonts and layout included.
    /// </summary>
    public static AppBuilder Build<TApp>() where TApp : Application, new()
        => AppBuilder.Configure<TApp>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .UseSkia();
}
