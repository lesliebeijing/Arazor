using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace Branch;

public sealed class App : Application
{
    public override void Initialize()
    {
    }

    public override void OnFrameworkInitializationCompleted()
    {
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = ThemeVariant.Light;

        Styles.Add(new Style(selector => selector.OfType<Button>().Class("primary"))
        {
            Setters =
            {
                new Setter(Button.BackgroundProperty, new SolidColorBrush(Color.Parse("#0F766E"))),
                new Setter(Button.ForegroundProperty, Brushes.White),
                new Setter(Button.BorderThicknessProperty, new Thickness(0)),
                new Setter(Button.PaddingProperty, new Thickness(14, 6)),
            },
        });
        Styles.Add(new Style(selector => selector.OfType<Button>().Class("ghost"))
        {
            Setters =
            {
                new Setter(Button.BackgroundProperty, Brushes.Transparent),
                new Setter(Button.BorderThicknessProperty, new Thickness(0)),
                new Setter(Button.ForegroundProperty, new SolidColorBrush(Color.Parse("#374151"))),
                new Setter(Button.PaddingProperty, new Thickness(9, 5)),
            },
        });
        Styles.Add(new Style(selector => selector.OfType<Button>().Class("toolbar"))
        {
            Setters =
            {
                new Setter(Button.BackgroundProperty, Brushes.Transparent),
                new Setter(Button.BorderThicknessProperty, new Thickness(0)),
                new Setter(Button.ForegroundProperty, new SolidColorBrush(Color.Parse("#374151"))),
                new Setter(Button.PaddingProperty, new Thickness(8, 4)),
                new Setter(Button.FontSizeProperty, 12.0),
            },
        });
        Styles.Add(new Style(selector => selector.OfType<Button>().Class("danger"))
        {
            Setters =
            {
                new Setter(Button.BackgroundProperty, new SolidColorBrush(Color.Parse("#B42318"))),
                new Setter(Button.ForegroundProperty, Brushes.White),
                new Setter(Button.BorderThicknessProperty, new Thickness(0)),
                new Setter(Button.PaddingProperty, new Thickness(14, 6)),
            },
        });
        Styles.Add(new Style(selector => selector.OfType<Border>().Class("node-row"))
        {
            Setters =
            {
                new Setter(Border.CornerRadiusProperty, new CornerRadius(6)),
            },
        });
        Styles.Add(new Style(selector => selector.OfType<Border>().Class("node-row").Class("selected"))
        {
            Setters =
            {
                new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.Parse("#DDEFE9"))),
            },
        });
        Styles.Add(new Style(selector => selector.OfType<Button>().Class("node-toggle"))
        {
            Setters =
            {
                new Setter(Button.BackgroundProperty, Brushes.Transparent),
                new Setter(Button.BorderThicknessProperty, new Thickness(0)),
                new Setter(Button.PaddingProperty, new Thickness(0)),
                new Setter(Button.WidthProperty, 24.0),
                new Setter(Button.HeightProperty, 28.0),
                new Setter(Button.HorizontalContentAlignmentProperty, Avalonia.Layout.HorizontalAlignment.Center),
                new Setter(Button.VerticalContentAlignmentProperty, Avalonia.Layout.VerticalAlignment.Center),
                new Setter(Button.ForegroundProperty, new SolidColorBrush(Color.Parse("#7C7468"))),
                new Setter(Button.FontSizeProperty, 13.0),
            },
        });
        Styles.Add(new Style(selector => selector.OfType<TextBlock>().Class("node-bullet"))
        {
            Setters =
            {
                new Setter(TextBlock.WidthProperty, 24.0),
                new Setter(TextBlock.TextAlignmentProperty, Avalonia.Media.TextAlignment.Center),
                new Setter(TextBlock.ForegroundProperty, new SolidColorBrush(Color.Parse("#B4A999"))),
                new Setter(TextBlock.FontSizeProperty, 13.0),
                new Setter(TextBlock.VerticalAlignmentProperty, Avalonia.Layout.VerticalAlignment.Center),
            },
        });
        Styles.Add(new Style(selector => selector.OfType<TextBox>().Class("node-title"))
        {
            Setters =
            {
                new Setter(TextBox.BackgroundProperty, Brushes.Transparent),
                new Setter(TextBox.BorderThicknessProperty, new Thickness(0)),
                new Setter(TextBox.PaddingProperty, new Thickness(4, 2)),
                new Setter(TextBox.MinHeightProperty, 28.0),
                new Setter(TextBox.FontSizeProperty, 15.0),
                new Setter(TextBox.ForegroundProperty, new SolidColorBrush(Color.Parse("#1F2933"))),
                new Setter(Control.FocusAdornerProperty, null),
            },
        });
        Styles.Add(new Style(selector => selector.OfType<TextBox>().Class("node-title").Class(":focus"))
        {
            Setters =
            {
                new Setter(TextBox.BackgroundProperty, Brushes.Transparent),
                new Setter(TextBox.BorderBrushProperty, Brushes.Transparent),
                new Setter(TextBox.BorderThicknessProperty, new Thickness(0)),
            },
        });
        Styles.Add(new Style(selector => selector
            .OfType<TextBox>()
            .Class("node-title")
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
        Styles.Add(new Style(selector => selector.OfType<Border>().Class("node-children"))
        {
            Setters =
            {
                new Setter(Border.MarginProperty, new Thickness(12, 0, 0, 0)),
                new Setter(Border.PaddingProperty, new Thickness(14, 0, 0, 0)),
                new Setter(Border.BorderBrushProperty, new SolidColorBrush(Color.Parse("#E5DDCF"))),
                new Setter(Border.BorderThicknessProperty, new Thickness(1, 0, 0, 0)),
            },
        });

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow();

        base.OnFrameworkInitializationCompleted();
    }
}
