using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace GitClient;

public sealed class App : Application
{
    public override void OnFrameworkInitializationCompleted()
    {
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = ThemeVariant.Dark;

        Styles.Add(new Style(selector => selector.OfType<Button>().Class("primary"))
        {
            Setters =
            {
                new Setter(Button.BackgroundProperty, new SolidColorBrush(Color.Parse("#2563EB"))),
                new Setter(Button.ForegroundProperty, new SolidColorBrush(Color.Parse("#F8FAFC"))),
                new Setter(Button.BorderThicknessProperty, new Thickness(0)),
                new Setter(Button.PaddingProperty, new Thickness(13, 6)),
            },
        });
        Styles.Add(new Style(selector => selector.OfType<Button>().Class("flat"))
        {
            Setters =
            {
                new Setter(Button.BackgroundProperty, Brushes.Transparent),
                new Setter(Button.BorderThicknessProperty, new Thickness(0)),
                new Setter(Button.ForegroundProperty, new SolidColorBrush(Color.Parse("#C9D5E3"))),
                new Setter(Button.PaddingProperty, new Thickness(8, 5)),
            },
        });
        Styles.Add(new Style(selector => selector.OfType<Button>().Class("row-action"))
        {
            Setters =
            {
                new Setter(Button.BackgroundProperty, new SolidColorBrush(Color.Parse("#172436"))),
                new Setter(Button.ForegroundProperty, new SolidColorBrush(Color.Parse("#A5C8F5"))),
                new Setter(Button.BorderThicknessProperty, new Thickness(0)),
                new Setter(Button.FontSizeProperty, 11.0),
                new Setter(Button.PaddingProperty, new Thickness(8, 3)),
            },
        });

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow();

        base.OnFrameworkInitializationCompleted();
    }
}
