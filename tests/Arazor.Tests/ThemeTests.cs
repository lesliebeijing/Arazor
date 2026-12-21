using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using Arazor.Runtime;
using System.Runtime.CompilerServices;
using Arazor.Testing;
using Arazor.Tests.Fixtures;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// The design variables of an application (<c>@theme</c> in a style sheet file, read with <c>var(…)</c> in a view:
/// <c>Fixtures/ThemedSheet.arazor</c>, <c>Fixtures/Themed.arazor</c>): what they are under the theme shown, and that
/// what reads them is given them again when the theme changes, without the view being built again.
/// </summary>
[Collection(RunsAlone.Name)] // the variables of the theme are the application's: no other test may read them while these say what they are
public sealed class ThemeTests
{
    private static Avalonia.Media.Color ColorOf(IBrush? brush) => Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;

    [AvaloniaFact]
    public void A_view_shows_the_variables_of_the_theme_shown_and_is_given_them_again_when_the_theme_changes()
    {
        ThemeVariables.Reset();
        try
        {
            var application = Application.Current!;
            var view = new Themed();
            var window = new Window { Width = 240, Height = 160, Content = view };
            window.Styles.Add(new ThemedSheet()); // says what the variables are, as the application's style sheet does
            application.RequestedThemeVariant = ThemeVariant.Light; // the demo's application asks for the dark one
            window.Show();
            TestUi.Settle(window);
            var card = TestUi.ByName<Border>(view, "card");
            var ink = TestUi.ByName<TextBlock>(view, "ink");

            // The light theme: a brush by the variable, a corner radius by another, text by a third; the rule's setter by the first.
            Assert.Equal(ThemeVariant.Light, ThemeVariables.Current);
            Assert.False(view.Night);
            Assert.Empty(TestUi.ByName<TextBlock>(view, "night").Classes);
            Assert.Equal(Avalonia.Media.Color.Parse("#FFFFFF"), ColorOf(card.Background));
            Assert.Equal(new CornerRadius(8), card.CornerRadius);
            Assert.Equal(Avalonia.Media.Color.Parse("#0F172A"), ColorOf(ink.Foreground));
            Assert.Equal("Hello", ink.Text);

            // The dark theme: the controls are the ones that were there.
            application.RequestedThemeVariant = ThemeVariant.Dark;
            TestUi.Settle(window);
            Assert.Equal(ThemeVariant.Dark, ThemeVariables.Current);
            Assert.Same(view, window.Content);
            Assert.Same(card, TestUi.ByName<Border>(view, "card"));
            Assert.Equal(Avalonia.Media.Color.Parse("#0B1120"), ColorOf(card.Background));
            Assert.Equal(Avalonia.Media.Color.Parse("#F1F5F9"), ColorOf(ink.Foreground));
            Assert.Equal("Hello in the dark", ink.Text);
            // The theme being shown is a read like any other: a derived value follows it.
            Assert.True(view.Night);
            Assert.Contains("at-night", TestUi.ByName<TextBlock>(view, "night").Classes);
            Assert.Equal(new CornerRadius(8), card.CornerRadius); // written for the light theme alone: what it is in both

            // And back.
            application.RequestedThemeVariant = ThemeVariant.Light;
            TestUi.Settle(window);
            Assert.Equal(Avalonia.Media.Color.Parse("#FFFFFF"), ColorOf(card.Background));
            Assert.Equal("Hello", ink.Text);
            window.Close();
        }
        finally
        {
            Application.Current!.RequestedThemeVariant = ThemeVariant.Default;
            ThemeVariables.Reset();
        }
    }

    [AvaloniaFact] // the sheets other tests made are told when the variables are said anew: on the thread that owns them
    public void What_the_theme_says_is_read_by_name_and_is_nothing_where_no_theme_says_it()
    {
        var application = Application.Current!;
        application.RequestedThemeVariant = ThemeVariant.Light; // the application the tests run in asks for the dark one, as the demo does
        ThemeVariables.Reset();
        Assert.Null(ThemeVariables.Text("Nowhere"));
        Assert.Null(ThemeVariables.Value("Nowhere", Literals.Brush));
        Assert.Equal(default(Thickness), ThemeVariables.Value("Nowhere", Literals.Thickness));

        ThemeVariables.Define(("Day", "#FFFFFF", "#0B1120"), ("Night", "8", null));
        Assert.Equal(ThemeVariant.Light, ThemeVariables.Current);
        Assert.Equal("#FFFFFF", ThemeVariables.Text("Day"));
        Assert.Equal("8", ThemeVariables.Text("Night"));
        Assert.Same(ThemeVariables.Value("Day", Literals.Brush), ThemeVariables.Value("Day", Literals.Brush)); // one brush for a color, shared
        Assert.Equal(Avalonia.Media.Color.Parse("#FFFFFF"), ColorOf(ThemeVariables.Value("Day", Literals.Brush)));

        // Under the dark theme: what it says where it says something, what the light theme says where it does not.
        application.RequestedThemeVariant = ThemeVariant.Dark;
        Assert.Equal(ThemeVariant.Dark, ThemeVariables.Current);
        Assert.Equal("#0B1120", ThemeVariables.Text("Day"));
        Assert.Equal("8", ThemeVariables.Text("Night"));
        Assert.Equal(Avalonia.Media.Color.Parse("#0B1120"), ColorOf(ThemeVariables.Value("Day", Literals.Brush)));
        application.RequestedThemeVariant = ThemeVariant.Light;
        Assert.Equal("#FFFFFF", ThemeVariables.Text("Day"));

        // Said anew: what the call says takes the place of what it said before.
        ThemeVariables.Define(("Day", "#F8FAFC", null));
        Assert.Equal("#F8FAFC", ThemeVariables.Text("Day"));
        Assert.Null(ThemeVariables.Text("Night"));
        ThemeVariables.Reset();
        Assert.Null(ThemeVariables.Text("Day"));
    }

    [AvaloniaFact]
    public void What_a_sheet_says_takes_the_place_of_what_it_said_before()
    {
        Application.Current!.RequestedThemeVariant = ThemeVariant.Light;
        ThemeVariables.Reset();
        var sheet = new ThemedSheet(); // its constructor says the variables of its @theme, as any sheet does
        Assert.Equal("#FFFFFF", ThemeVariables.Text("TestSurface"));

        // It says them anew, as the new version of its class does under hot reload: its names are the new ones alone.
        ThemeVariables.Say(sheet, ("TestInk", "#111111", null));
        Assert.Equal("#111111", ThemeVariables.Text("TestInk"));
        Assert.Null(ThemeVariables.Text("TestSurface"));

        // Two sheets: where both say a name, the one made last is what it is.
        var another = new ThemedSheet();
        Assert.Equal("#FFFFFF", ThemeVariables.Text("TestSurface"));
        Assert.Equal("#0F172A", ThemeVariables.Text("TestInk"));
        Assert.Equal("Hello", ThemeVariables.Text("TestTitle"));

        // Sheets that no window shows: their effects are let go of here, so that they observe nothing from now on.
        sheet.Release();
        another.Release();
    }

    /// <summary>What a reload makes of <see cref="ThemedSheet"/>: other values for the same variables, and no <c>TestInk</c> any more.</summary>
    [MetadataUpdateOriginalType(typeof(ThemedSheet))]
    private sealed class ThemedSheet2 : StyleSheet
    {
        protected override void Fill()
        {
            __theme(("TestSurface", "#EEEEEE", null));
            // The rule as the generator makes it: made in an effect, which reads the variable.
            Scope.Effect(() => __show(new Style(selector => Selectors.OfType<Border>(selector).Class("themed-card"))
            {
                Setters = { new Setter(Border.BackgroundProperty, ThemeVariables.Value("TestSurface", static text => Literals.Brush(text))) },
            }));
        }
    }

    /// <summary>The version after that: no <c>@theme</c> at all.</summary>
    [MetadataUpdateOriginalType(typeof(ThemedSheet))]
    private sealed class ThemedSheet3 : StyleSheet
    {
        protected override void Fill()
        {
        }
    }

    [AvaloniaFact]
    public void What_the_new_version_of_a_sheet_says_takes_the_place_of_what_it_said()
    {
        HotReload.ResetForTests(); // sheets are kept track of from now on, as they are under dotnet watch
        try
        {
            Application.Current!.RequestedThemeVariant = ThemeVariant.Light;
            ThemeVariables.Reset();
            var sheet = new ThemedSheet();
            var border = new Border { Classes = { "themed-card" } };
            var window = new Window { Width = 120, Height = 80, Content = border };
            window.Styles.Add(sheet);
            window.Show();
            TestUi.Settle(window);
            Assert.Equal(Avalonia.Media.Color.Parse("#FFFFFF"), ColorOf(border.Background));

            // The values of the new version, read again by everything that read the old ones; the sheet stays where it is.
            HotReload.Apply([typeof(ThemedSheet2)]);
            TestUi.Settle(window);
            Assert.Same(sheet, window.Styles[0]);
            Assert.Equal("#EEEEEE", ThemeVariables.Text("TestSurface"));
            Assert.Null(ThemeVariables.Text("TestInk"));
            Assert.Equal(Avalonia.Media.Color.Parse("#EEEEEE"), ColorOf(border.Background));

            // A version with no @theme and no rule: nothing of the theme is said any more, and the rule is gone.
            HotReload.Apply([typeof(ThemedSheet3)]);
            TestUi.Settle(window);
            Assert.Null(ThemeVariables.Text("TestSurface"));
            Assert.Null(border.Background);
            window.Close();
        }
        finally
        {
            HotReload.TrackAlways = false;
        }
    }

    [AvaloniaFact]
    public void A_sheet_of_a_window_that_closed_stops_following_the_theme()
    {
        ThemeVariables.Reset();
        var application = Application.Current!;
        var window = new Window { Width = 120, Height = 80, Content = new Themed() };
        var sheet = new ThemedSheet();
        window.Styles.Add(sheet);
        application.RequestedThemeVariant = ThemeVariant.Light;
        window.Show();
        TestUi.Settle(window);
        var rule = Assert.Single(sheet);

        // While the window is open, the rule is made again for the theme shown…
        application.RequestedThemeVariant = ThemeVariant.Dark;
        TestUi.Settle(window);
        Assert.Equal(ThemeVariant.Dark, ThemeVariables.Current);
        Assert.NotSame(rule, sheet[0]);

        // …and not after it closed: what the rule reads is no longer observed.
        window.Close();
        rule = sheet[0];
        application.RequestedThemeVariant = ThemeVariant.Light;
        TestUi.Settle(window);
        Assert.Same(rule, sheet[0]);
    }
}
