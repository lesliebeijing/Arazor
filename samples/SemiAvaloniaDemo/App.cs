using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Semi.Avalonia;
using System.Globalization;

namespace SemiAvaloniaDemo;

public sealed class App : Application
{
    public override void Initialize()
    {
        // SemiTheme is the whole setup: it replaces the Fluent theme and styles Avalonia's own controls. The
        // locale is only for the text built into those controls.
        RequestedThemeVariant = ThemeVariant.Light;
        Styles.Add(new SemiTheme { Locale = CultureInfo.GetCultureInfo("zh-CN") });
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
