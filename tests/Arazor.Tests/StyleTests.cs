using System;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Arazor.Runtime;
using Arazor.Tests.Fixtures;
using Arazor.Tests.Fixtures.Reload;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// Where style rules are shown: on the component whose file says them, and in a style sheet. First with rules made by
/// hand, the way the generator makes them — a <see cref="Style"/>, shown from inside an effect of the scope — then
/// with what the generator makes of a <c>@style</c> block (<c>Fixtures/Styled.arazor</c>, <c>Fixtures/AppStyles.arazor</c>).
/// </summary>
public sealed class StyleTests : IDisposable
{
    public StyleTests()
    {
        HotReload.ResetForTests();
        // What the tests change is put back: they run in no given order.
        Sheet.Opacity.Value = 0.1;
        Card.Quiet = 0.25;
    }

    // After a test, the rest of the tests run as an app does that is not under dotnet watch: nothing is kept track of.
    public void Dispose() => HotReload.TrackAlways = false;

    /// <summary>A border in a card, and a rule for a border with a class: what a file with an @style block is made into.</summary>
    private sealed class Card : ArazorComponent
    {
        /// <summary>What one rule of the card is made from.</summary>
        public readonly Signal<bool> Loud = new(false);

        /// <summary>What the rule says when the view is built again: a new version of the code says something else.</summary>
        public static double Quiet = 0.25;

        protected override Control Build()
        {
            var border = new Border { Classes = { CardClass } };
            Scope.Effect(() => __styles(Rule(Loud.Value ? 0.9 : Quiet)));
            return border;
        }
    }

    private const string CardClass = "arazor-style-tests-card";

    private static Style Rule(double opacity) => new(selector => Selectors.OfType<Border>(selector).Class(CardClass))
    {
        Setters = { new Setter(Border.OpacityProperty, opacity) },
    };

    /// <summary>The style sheet of these tests: a rule for the same class, made from a signal that is everybody's.</summary>
    private sealed class Sheet : StyleSheet
    {
        public static readonly Signal<double> Opacity = new(0.1);

        protected override void Fill() => Scope.Effect(() => __show(Rule(Opacity.Value)));
    }

    /// <summary>What a reload would make of <see cref="Sheet"/>: the same rules, with one value changed.</summary>
    [MetadataUpdateOriginalType(typeof(Sheet))]
    private sealed class Sheet2 : StyleSheet
    {
        public Sheet2()
        {
        }

        protected override void Fill() => Scope.Effect(() => __show(Rule(0.2)));
    }

    /// <summary>The version after that: back to what the signal says, so the sheet follows it again.</summary>
    [MetadataUpdateOriginalType(typeof(Sheet))]
    private sealed class Sheet3 : StyleSheet
    {
        public Sheet3()
        {
        }

        protected override void Fill() => Scope.Effect(() => __show(Rule(Sheet.Opacity.Value)));
    }

    private static IEnumerable<ILogical> Descendants(ILogical root)
    {
        foreach (var child in root.LogicalChildren)
        {
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    private static T Find<T>(Control root) where T : Control => Descendants(root).OfType<T>().First();

    private static void Settle(Window window) => AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);

    private static void RunQueued(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        Settle(window);
    }

    private static Window Show(Control content)
    {
        var window = new Window { Width = 200, Height = 200, Content = content };
        window.Show();
        Settle(window);
        return window;
    }

    private static Border CardBorder() => new() { Classes = { CardClass } };

    [AvaloniaFact]
    public void Rules_of_a_component_reach_its_view_and_nothing_outside_of_it()
    {
        var card = new Card();
        var outside = CardBorder();
        var panel = new StackPanel();
        panel.Children.Add(card);
        panel.Children.Add(outside);
        var window = Show(panel);

        Assert.Equal(0.25, Find<Border>(card).Opacity);
        Assert.Equal(1, outside.Opacity); // the same class, another view: not this component's to say
        Assert.Single(card.Styles);
        window.Close();
    }

    [AvaloniaFact]
    public void A_rule_made_from_state_is_shown_anew_when_that_changes()
    {
        var card = new Card();
        var window = Show(card);
        var border = Find<Border>(card);
        Assert.Equal(0.25, border.Opacity);

        card.Loud.Value = true;
        RunQueued(window);
        Assert.Equal(0.9, border.Opacity);
        Assert.Single(card.Styles); // the rule of the time before is gone

        card.Dispose();
        card.Loud.Value = false; // nothing of a component let go of shows anything any more
        Assert.Equal(0.9, border.Opacity);
        Assert.Single(card.Styles);
        window.Close();
    }

    [AvaloniaFact]
    public void A_view_built_again_shows_the_rules_of_the_code_that_is_current()
    {
        var card = new Card();
        var window = Show(card);
        try
        {
            Card.Quiet = 0.5;
            Assert.True(card.Reload());
            Assert.Equal(0.5, Find<Border>(card).Opacity);
            Assert.Single(card.Styles);
        }
        finally
        {
            Card.Quiet = 0.25;
            window.Close();
        }
    }

    [AvaloniaFact]
    public void A_style_sheet_shows_its_rules_where_it_is_added_and_anew_when_they_change()
    {
        var sheet = new Sheet();
        var border = CardBorder();
        var window = new Window { Width = 200, Height = 200, Content = border };
        window.Styles.Add(sheet);
        window.Show();
        Settle(window);
        Assert.Equal(0.1, border.Opacity);

        Sheet.Opacity.Value = 0.6;
        RunQueued(window);
        Assert.Equal(0.6, border.Opacity);
        Assert.Single(sheet); // the rule of the time before is gone
        window.Close();
        // Like any Styles, a style sheet belongs to one host: it leaves the window before it goes to the application.
        window.Styles.Remove(sheet);

        // Added to the application: it reaches every window.
        var other = CardBorder();
        var second = new Window { Width = 200, Height = 200, Content = other };
        Application.Current!.Styles.Add(sheet);
        try
        {
            second.Show();
            Settle(second);
            Assert.Equal(0.6, other.Opacity);
        }
        finally
        {
            second.Close();
            Application.Current.Styles.Remove(sheet);
        }
    }

    [AvaloniaFact]
    public void A_style_sheet_shows_what_the_new_version_of_its_class_says_and_stays_where_it_is()
    {
        var sheet = new Sheet();
        var border = CardBorder();
        var window = new Window { Width = 200, Height = 200, Content = border };
        window.Styles.Add(new Style(selector => Selectors.OfType<TextBlock>(selector))); // something before it: the sheet keeps its place
        window.Styles.Add(sheet);
        window.Show();
        Settle(window);
        Assert.Equal(0.1, border.Opacity);

        HotReload.Apply(new[] { typeof(Sheet2) });
        RunQueued(window);
        Assert.Same(sheet, window.Styles[1]); // the instance is not replaced
        Assert.Equal(0.2, border.Opacity);
        Assert.Single(sheet);
        Assert.Equal(1, HotReload.Sheets);
        Assert.Equal(typeof(Sheet2), sheet.FilledBy);

        // Named again by a reload — of something else, which brings it along: it is what fills the sheet already.
        HotReload.Apply(new[] { typeof(Sheet2) });
        RunQueued(window);
        Assert.Equal(0, HotReload.Sheets);
        Assert.Equal(0.2, border.Opacity);
        Assert.Single(sheet);

        // The sheet's own type is the version it was made of: the newest one is found from it all the same, twice over.
        HotReload.Apply(new[] { typeof(Sheet3) });
        RunQueued(window);
        Assert.Same(sheet, window.Styles[1]);
        Assert.Equal(0.1, border.Opacity);
        Assert.Single(sheet);

        Sheet.Opacity.Value = 0.8; // the new version's rules are the ones that follow the signal now
        RunQueued(window);
        Assert.Equal(0.8, border.Opacity);
        Assert.Single(sheet);
        window.Close();
    }

    [AvaloniaFact]
    public void Where_no_hot_reload_can_come_from_a_style_sheet_is_not_kept_of()
    {
        HotReload.TrackAlways = false;
        var sheet = new Sheet();
        var border = CardBorder();
        var window = new Window { Width = 200, Height = 200, Content = border };
        window.Styles.Add(sheet);
        window.Show();
        Settle(window);

        HotReload.Apply(new[] { typeof(Sheet2) });
        RunQueued(window);
        Assert.Equal(0.1, border.Opacity); // nothing was kept of the sheet: there is nothing to fill anew
        Assert.Equal(0, HotReload.Sheets);
        window.Close();
    }
    // --- what the generator makes of a @style block ---

    private static T[] All<T>(Control root, Func<T, bool> where) where T : Control => Descendants(root).OfType<T>().Where(where).ToArray();

    private static T Find<T>(Control root, Func<T, bool> where) where T : Control => Descendants(root).OfType<T>().First(where);

    private static T Find<T>(Control root, string content) where T : Control => Find<T>(root, control => control is ContentControl { Content: string text } && text == content);

    [AvaloniaFact]
    public void Rules_of_a_component_file_reach_its_view_by_its_class_and_by_nesting()
    {
        var styled = new Styled();
        var window = Show(styled);

        // <Border Classes="card" Background="#2563EB">: every border of that class in the view
        var cards = All<Border>(styled, border => border.Classes.Contains("card"));
        Assert.Equal(3, cards.Length);
        Assert.All(cards, card => Assert.Equal(Color.FromArgb(0xFF, 0x25, 0x63, 0xEB), Assert.IsType<SolidColorBrush>(card.Background).Color));

        // … and nested in it, <TextBlock Classes="title" FontWeight="Bold" />: one of that class below one of the card's
        Assert.Equal(FontWeight.Bold, Find<TextBlock>(styled, text => text.Classes.Contains("title")).FontWeight);
        Assert.Equal(FontWeight.Normal, Find<TextBlock>(styled, text => text.Text == "Plain").FontWeight);
        window.Close();
    }

    [AvaloniaFact]
    public void A_child_rule_selects_what_lies_right_in_what_the_rule_around_selects()
    {
        var styled = new Styled();
        var window = Show(styled);
        var inside = new Thickness(16, 6);

        // <Border Classes="card" @child><Button Classes="inner" Padding="16,6" />: a button of that class right in a card, and nowhere else
        Assert.Equal(inside, Find<Button>(styled, "Inner").Padding);
        Assert.NotEqual(inside, Find<Button>(styled, "Deeper").Padding); // in a border in a border
        Assert.NotEqual(inside, Find<Button>(styled, "Outside").Padding); // in a panel
        window.Close();
    }

    [AvaloniaFact]
    public void A_rule_of_a_component_file_made_from_state_follows_it()
    {
        var styled = new Styled();
        var window = Show(styled);
        var loud = Find<Button>(styled, "Loud");
        Assert.Equal(12, loud.FontSize); // FontSize="@(Loud ? 24 : 12)"

        styled.Loud = true;
        RunQueued(window);
        Assert.Equal(24, loud.FontSize);
        Assert.Equal(6, styled.Styles.Count); // as many as the block says: those of the time before are gone
        window.Close();
    }

    [AvaloniaFact]
    public void A_pseudo_class_rule_applies_while_the_control_is_in_that_state()
    {
        var styled = new Styled();
        var window = Show(styled);
        var quiet = Find<Button>(styled, "Quiet"); // Classes="quiet", IsEnabled="False"

        Assert.Equal(0.4, quiet.Opacity); // <Button Classes="quiet :disabled" Opacity="0.4" />
        quiet.IsEnabled = true;
        RunQueued(window);
        Assert.Equal(1, quiet.Opacity);
        window.Close();
    }

    [AvaloniaFact]
    public void A_template_rule_selects_a_part_of_the_control_template()
    {
        var styled = new Styled();
        var window = Show(styled);
        var boxed = Find<TextBox>(styled, box => box.Classes.Contains("boxed"));

        // <TextBox Classes="boxed" @template><Border Name="PART_BorderElement" Background="#F59E0B" />: the border of the
        // control's own template, by its name — not a control of the view.
        var part = Assert.Single(boxed.GetVisualDescendants().OfType<Border>(), border => border.Name == "PART_BorderElement");
        Assert.Equal(Color.FromArgb(0xFF, 0xF5, 0x9E, 0x0B), Assert.IsType<SolidColorBrush>(part.Background).Color);
        window.Close();
    }

    [AvaloniaFact]
    public void A_style_sheet_file_shows_its_rules_where_it_is_added()
    {
        var border = new Border { Classes = { "sheet-card" } };
        var button = new Button { Classes = { "sheet-button" }, Content = "x" };
        var panel = new StackPanel();
        panel.Children.Add(border);
        panel.Children.Add(button);
        var window = new Window { Width = 200, Height = 200, Content = panel };
        window.Styles.Add(new AppStyles());
        window.Show();
        Settle(window);

        Assert.Equal(0.5, border.Opacity);
        Assert.Equal(new Thickness(1, 2), button.Padding);
        window.Close();
    }

    [AvaloniaFact]
    public void A_rule_can_select_a_property_value_and_combine_conditions()
    {
        var view = new SelectorWhen();
        var window = Show(view);
        Border Named(string name) => Assert.Single(view.GetVisualDescendants().OfType<Border>(), border => border.Name == name);
        Color? Of(string name) => (Named(name).Background as ISolidColorBrush)?.Color;

        Assert.Equal(Color.Parse("#FF112233"), Of("off"));
        Assert.NotEqual(Color.Parse("#FF112233"), Of("on"));
        // One of two branches: either property value fits.
        Assert.Equal(Color.Parse("#FFAA0000"), Of("either1"));
        Assert.Equal(Color.Parse("#FFAA0000"), Of("either2"));
        Assert.NotEqual(Color.Parse("#FFAA0000"), Of("either3"));
        // NOT: the enabled row, not the disabled one.
        Assert.Equal(Color.Parse("#FF00AA00"), Of("liteOn"));
        Assert.NotEqual(Color.Parse("#FF00AA00"), Of("liteOff"));
        // Two @when attributes: both have to hold.
        Assert.Equal(Color.Parse("#FF0000AA"), Of("both"));
        Assert.NotEqual(Color.Parse("#FF0000AA"), Of("onlyOne"));
        window.Close();
    }

    [AvaloniaFact]
    public void A_rule_for_a_type_reaches_controls_of_a_type_derived_from_it()
    {
        var view = new SubclassStyled();
        var window = Show(view);
        var rows = Assert.Single(view.GetVisualDescendants().OfType<Arazor.Controls.RowList>());
        Assert.Equal(Color.FromArgb(0xFF, 0x11, 0x22, 0x33), Assert.IsType<SolidColorBrush>(rows.Background).Color);
        window.Close();
    }

    [AvaloniaFact]
    public void A_new_version_of_a_component_shows_the_rules_of_its_new_code()
    {
        var old = new Ruled();
        var window = Show(old);
        Assert.Equal(0.2, Find<Border>(old).Opacity);

        HotReload.Apply(new[] { typeof(Ruled2) });
        RunQueued(window);

        var fresh = Assert.IsType<Ruled2>(window.Content);
        Assert.Equal(0.7, Find<Border>(fresh).Opacity);
        Assert.Single(fresh.Styles);
        window.Close();
    }
}
