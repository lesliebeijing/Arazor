using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace LogLens;

public sealed class App : Application
{
    public override void Initialize()
    {
    }

    public override void OnFrameworkInitializationCompleted()
    {
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = ThemeVariant.Dark;

        Styles.Add(new Style(selector => selector.OfType<TextBlock>().Class("logline"))
        {
            Setters =
            {
                new Setter(TextBlock.FontFamilyProperty, new FontFamily("Menlo, Consolas, Courier New")),
                new Setter(TextBlock.FontSizeProperty, 12.0),
                new Setter(TextBlock.ForegroundProperty, new SolidColorBrush(Color.Parse("#CBD5E1"))),
            },
        });
        Styles.Add(new Style(selector => selector.OfType<Button>().Class("ghost"))
        {
            Setters =
            {
                new Setter(Button.BackgroundProperty, Brushes.Transparent),
                new Setter(Button.BorderThicknessProperty, new Thickness(0)),
                new Setter(Button.ForegroundProperty, new SolidColorBrush(Color.Parse("#CBD5E1"))),
                new Setter(Button.PaddingProperty, new Thickness(9, 5)),
            },
        });
        Styles.Add(new Style(selector => selector.OfType<Button>().Class("primary"))
        {
            Setters =
            {
                new Setter(Button.BackgroundProperty, new SolidColorBrush(Color.Parse("#38BDF8"))),
                new Setter(Button.ForegroundProperty, new SolidColorBrush(Color.Parse("#0B1220"))),
                new Setter(Button.BorderThicknessProperty, new Thickness(0)),
                new Setter(Button.PaddingProperty, new Thickness(14, 6)),
            },
        });
        Styles.Add(new Style(selector => selector.OfType<Button>().Class("small"))
        {
            Setters =
            {
                new Setter(Button.PaddingProperty, new Thickness(7, 2)),
                new Setter(Button.FontSizeProperty, 11.0),
            },
        });
        Styles.Add(new Style(selector => selector.OfType<Border>().Class("log-tab"))
        {
            Setters =
            {
                new Setter(Border.BackgroundProperty, Brushes.Transparent),
                new Setter(Border.CornerRadiusProperty, new CornerRadius(6)),
            },
        });
        Styles.Add(new Style(selector => selector.OfType<Border>().Class("log-tab").Class("active"))
        {
            Setters =
            {
                new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.Parse("#1E293B"))),
            },
        });
        Styles.Add(new Style(selector => selector.OfType<Button>().Class("log-tab-title"))
        {
            Setters =
            {
                new Setter(Button.BackgroundProperty, Brushes.Transparent),
                new Setter(Button.BorderThicknessProperty, new Thickness(0)),
                new Setter(Button.ForegroundProperty, new SolidColorBrush(Color.Parse("#94A3B8"))),
                new Setter(Button.PaddingProperty, new Thickness(10, 5)),
            },
        });
        Styles.Add(new Style(selector => selector.OfType<Button>().Class("log-tab-title").Class("active"))
        {
            Setters =
            {
                new Setter(Button.ForegroundProperty, new SolidColorBrush(Color.Parse("#F8FAFC"))),
            },
        });
        Styles.Add(new Style(selector => selector.OfType<Button>().Class("log-tab-close"))
        {
            Setters =
            {
                new Setter(Button.BackgroundProperty, Brushes.Transparent),
                new Setter(Button.BorderThicknessProperty, new Thickness(0)),
                new Setter(Button.ForegroundProperty, new SolidColorBrush(Color.Parse("#64748B"))),
                new Setter(Button.PaddingProperty, new Thickness(6, 2)),
                new Setter(Button.FontSizeProperty, 12.0),
            },
        });

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow();

        base.OnFrameworkInitializationCompleted();
    }
}
