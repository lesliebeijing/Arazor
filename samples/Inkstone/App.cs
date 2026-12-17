using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace Inkstone;

public sealed class App : Application
{
    public override void Initialize()
    {
    }

    public override void OnFrameworkInitializationCompleted()
    {
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = ThemeVariant.Light;

        var ink = new SolidColorBrush(Color.Parse("#29241E"));
        var accent = new SolidColorBrush(Color.Parse("#8A3F2B"));

        Styles.Add(new Style(selector => selector.OfType<Button>().Class("ink"))
        {
            Setters =
            {
                new Setter(Button.BackgroundProperty, accent),
                new Setter(Button.ForegroundProperty, new SolidColorBrush(Color.Parse("#FFF9EF"))),
                new Setter(Button.BorderThicknessProperty, new Thickness(0)),
                new Setter(Button.PaddingProperty, new Thickness(13, 6)),
                new Setter(Button.CornerRadiusProperty, new CornerRadius(7)),
            },
        });
        Styles.Add(new Style(selector => selector.OfType<Button>().Class("ghost"))
        {
            Setters =
            {
                new Setter(Button.BackgroundProperty, Brushes.Transparent),
                new Setter(Button.BorderThicknessProperty, new Thickness(0)),
                new Setter(Button.ForegroundProperty, new SolidColorBrush(Color.Parse("#4D4032"))),
                new Setter(Button.PaddingProperty, new Thickness(10, 6)),
                new Setter(Button.CornerRadiusProperty, new CornerRadius(6)),
            },
        });
        Styles.Add(new Style(selector => selector.OfType<Button>().Class("format"))
        {
            Setters =
            {
                new Setter(Button.BackgroundProperty, Brushes.Transparent),
                new Setter(Button.BorderThicknessProperty, new Thickness(0)),
                new Setter(Button.ForegroundProperty, new SolidColorBrush(Color.Parse("#75634C"))),
                new Setter(Button.PaddingProperty, new Thickness(9, 3)),
                new Setter(Button.FontSizeProperty, 12.0),
                new Setter(Button.CornerRadiusProperty, new CornerRadius(4)),
            },
        });
        Styles.Add(new Style(selector => selector.OfType<TextBox>().Class("editor"))
        {
            Setters =
            {
                new Setter(TextBox.BackgroundProperty, Brushes.Transparent),
                new Setter(TextBox.ForegroundProperty, ink),
                new Setter(TextBox.BorderThicknessProperty, new Thickness(0)),
                new Setter(TextBox.PaddingProperty, new Thickness(20, 16)),
                new Setter(TextBox.FontFamilyProperty, new FontFamily("Menlo")),
                new Setter(TextBox.FontSizeProperty, 14.0),
                new Setter(TextBox.CaretBrushProperty, accent),
                new Setter(TextBox.SelectionBrushProperty, new SolidColorBrush(Color.Parse("#D9B49C"))),
                new Setter(TextBox.SelectionForegroundBrushProperty, ink),
                new Setter(TextBox.CornerRadiusProperty, new CornerRadius(0)),
                new Setter(Control.FocusAdornerProperty, null),
            },
        });
        Styles.Add(new Style(selector => selector
            .OfType<TextBox>()
            .Class("editor")
            .Template()
            .OfType<Border>()
            .Name("PART_BorderElement"))
        {
            Setters =
            {
                new Setter(Border.BackgroundProperty, Brushes.Transparent),
                new Setter(Border.BorderBrushProperty, Brushes.Transparent),
                new Setter(Border.BorderThicknessProperty, new Thickness(0)),
            },
        });

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow();

        base.OnFrameworkInitializationCompleted();
    }
}
