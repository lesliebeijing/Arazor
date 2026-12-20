using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace Zipster;

public sealed class App : Application
{
    public override void OnFrameworkInitializationCompleted()
    {
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = ThemeVariant.Light;

        Styles.Add(new Style(selector => selector.OfType<Button>().Class("primary"))
        {
            Setters =
            {
                new Setter(Button.BackgroundProperty, new SolidColorBrush(Color.Parse("#5B21B6"))),
                new Setter(Button.ForegroundProperty, new SolidColorBrush(Color.Parse("#F8FAFC"))),
                new Setter(Button.BorderThicknessProperty, new Thickness(0)),
                new Setter(Button.PaddingProperty, new Thickness(14, 6)),
                new Setter(Button.CornerRadiusProperty, new CornerRadius(6)),
            },
        });
        Styles.Add(new Style(selector => selector.OfType<Button>().Class("ghost"))
        {
            Setters =
            {
                new Setter(Button.BackgroundProperty, Brushes.Transparent),
                new Setter(Button.BorderThicknessProperty, new Thickness(0)),
                new Setter(Button.ForegroundProperty, new SolidColorBrush(Color.Parse("#3B4252"))),
                new Setter(Button.PaddingProperty, new Thickness(10, 6)),
                new Setter(Button.CornerRadiusProperty, new CornerRadius(6)),
            },
        });
        Styles.Add(new Style(selector => selector.OfType<Button>().Class("tool"))
        {
            Setters =
            {
                new Setter(Button.BackgroundProperty, Brushes.Transparent),
                new Setter(Button.BorderThicknessProperty, new Thickness(0)),
                new Setter(Button.PaddingProperty, new Thickness(10, 6)),
                new Setter(Button.CornerRadiusProperty, new CornerRadius(7)),
            },
        });
        Styles.Add(new Style(selector => selector.OfType<Button>().Class("colhead"))
        {
            Setters =
            {
                new Setter(Button.BackgroundProperty, Brushes.Transparent),
                new Setter(Button.BorderThicknessProperty, new Thickness(0)),
                new Setter(Button.PaddingProperty, new Thickness(0)),
                new Setter(Button.MarginProperty, new Thickness(10, 0)),
                new Setter(Button.CornerRadiusProperty, new CornerRadius(0)),
                new Setter(Button.HorizontalContentAlignmentProperty, Avalonia.Layout.HorizontalAlignment.Left),
                new Setter(Button.FontSizeProperty, 11.5),
                new Setter(Button.FontWeightProperty, Avalonia.Media.FontWeight.SemiBold),
                new Setter(Button.ForegroundProperty, new SolidColorBrush(Color.Parse("#5B6478"))),
            },
        });

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow();

        base.OnFrameworkInitializationCompleted();
    }
}
