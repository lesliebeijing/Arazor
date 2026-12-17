using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace FlowDeck;

public sealed class App : Application
{
    public override void Initialize()
    {
    }

    public override void OnFrameworkInitializationCompleted()
    {
        // Themes and reusable styles are C# in an Arazor application: the markup has no <Style> blocks.
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = ThemeVariant.Dark;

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
        Styles.Add(new Style(selector => selector.OfType<Button>().Class("small"))
        {
            Setters =
            {
                new Setter(Button.PaddingProperty, new Thickness(7, 2)),
                new Setter(Button.FontSizeProperty, 11.0),
            },
        });
        Styles.Add(new Style(selector => selector.OfType<Button>().Class("primary"))
        {
            Setters =
            {
                new Setter(Button.BackgroundProperty, new SolidColorBrush(Color.Parse("#38BDF8"))),
                new Setter(Button.ForegroundProperty, new SolidColorBrush(Color.Parse("#0B1220"))),
                new Setter(Button.BorderThicknessProperty, new Thickness(0)),
                new Setter(Button.PaddingProperty, new Thickness(14, 7)),
            },
        });
        Styles.Add(new Style(selector => selector.OfType<Button>().Class("danger"))
        {
            Setters =
            {
                new Setter(Button.BackgroundProperty, new SolidColorBrush(Color.Parse("#F87171"))),
                new Setter(Button.ForegroundProperty, new SolidColorBrush(Color.Parse("#111827"))),
                new Setter(Button.BorderThicknessProperty, new Thickness(0)),
                new Setter(Button.PaddingProperty, new Thickness(14, 7)),
                new Setter(ContentControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Center),
            },
        });
        Styles.Add(new Style(selector => selector.OfType<Border>().Class("board-column"))
        {
            Setters =
            {
                new Setter(Border.BorderBrushProperty, new SolidColorBrush(Color.Parse("#1E293B"))),
                new Setter(Border.BorderThicknessProperty, new Thickness(1)),
            },
        });
        Styles.Add(new Style(selector => selector.OfType<Border>().Class("board-column").Class("drop-target"))
        {
            Setters =
            {
                new Setter(Border.BorderBrushProperty, new SolidColorBrush(Color.Parse("#38BDF8"))),
            },
        });
        Styles.Add(new Style(selector => selector.OfType<Button>().Class("board-tab"))
        {
            Setters =
            {
                new Setter(Button.BackgroundProperty, Brushes.Transparent),
                new Setter(Button.BorderThicknessProperty, new Thickness(0)),
                new Setter(Button.ForegroundProperty, new SolidColorBrush(Color.Parse("#94A3B8"))),
                new Setter(Button.PaddingProperty, new Thickness(12, 5)),
            },
        });
        Styles.Add(new Style(selector => selector.OfType<Button>().Class("board-tab").Class("active"))
        {
            Setters =
            {
                new Setter(Button.BackgroundProperty, new SolidColorBrush(Color.Parse("#1E293B"))),
                new Setter(Button.ForegroundProperty, new SolidColorBrush(Color.Parse("#F8FAFC"))),
            },
        });

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow();

        base.OnFrameworkInitializationCompleted();
    }
}
