using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace SnippetVault;

public sealed class App : Application
{
    public override void Initialize()
    {
    }

    public override void OnFrameworkInitializationCompleted()
    {
        // The theme is added the way every style is added in an Arazor application: in C#.
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = ThemeVariant.Dark;

        Styles.Add(new Style(selector => selector.OfType<Button>().Class("snippet"))
        {
            Setters =
            {
                new Setter(Button.BackgroundProperty, Brushes.Transparent),
                new Setter(Button.BorderThicknessProperty, new Thickness(0)),
                new Setter(Button.PaddingProperty, new Thickness(12, 10)),
            },
        });
        Styles.Add(new Style(selector => selector.OfType<Button>().Class("snippet").Class("selected"))
        {
            Setters =
            {
                new Setter(Button.BackgroundProperty, new SolidColorBrush(Color.Parse("#1E293B"))),
                new Setter(Button.BorderBrushProperty, new SolidColorBrush(Color.Parse("#334155"))),
                new Setter(Button.BorderThicknessProperty, new Thickness(1)),
            },
        });
        Styles.Add(new Style(selector => selector.OfType<Button>().Class("nav"))
        {
            Setters =
            {
                new Setter(Button.BackgroundProperty, Brushes.Transparent),
                new Setter(Button.BorderThicknessProperty, new Thickness(0)),
                new Setter(Button.PaddingProperty, new Thickness(10, 7)),
                new Setter(ContentControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Left),
            },
        });
        Styles.Add(new Style(selector => selector.OfType<Button>().Class("nav").Class("selected"))
        {
            Setters =
            {
                new Setter(Button.BackgroundProperty, new SolidColorBrush(Color.Parse("#1E293B"))),
            },
        });

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
