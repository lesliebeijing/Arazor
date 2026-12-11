using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Themes.Fluent;

[assembly: AvaloniaTestApplication(typeof(Arazor.Package.Tests.HeadlessApp))]

namespace Arazor.Package.Tests;

/// <summary>
/// The headless platform with nothing but the Fluent theme: no drawing backend and no font of a real machine, so
/// these tests run the same way on any OS. The layout, the control tree and the input are real.
/// </summary>
public sealed class HeadlessApp : Application
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<HeadlessApp>().UseHeadless(new AvaloniaHeadlessPlatformOptions());

    public override void Initialize()
    {
    }

    public override void OnFrameworkInitializationCompleted()
    {
        Styles.Add(new FluentTheme());
        base.OnFrameworkInitializationCompleted();
    }
}
