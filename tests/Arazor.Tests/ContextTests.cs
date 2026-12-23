using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Arazor.Runtime;
using Arazor.Tests.Fixtures.Context;
using Xunit;

namespace Arazor.Tests;

/// <summary>A plain object, offered by <c>Fixtures/Context/Provider.arazor</c>: what is offered need be neither a store nor state.</summary>
public sealed class Theme
{
    public string Name = "dark";
}

/// <summary>
/// What a component offers to everything inside it (<c>[Provide]</c>), and what a component takes from what lies
/// around it (<c>[Context]</c>): nothing is passed from one to the next by hand, and what was taken follows when
/// another instance is offered. The fixtures are in <c>Fixtures/Context</c>.
/// </summary>
public sealed class ContextTests
{
    private static IEnumerable<ILogical> Descendants(ILogical root)
    {
        foreach (var child in root.LogicalChildren)
        {
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    private static T Find<T>(Control root, Func<T, bool>? predicate = null) where T : Control
        => Descendants(root).OfType<T>().First(control => predicate == null || predicate(control));

    private static TextBlock User(Control of) => Find<TextBlock>(of, text => text.Name == "User");

    private static Window Show(Control content)
    {
        var window = new Window { Width = 300, Height = 300, Content = content };
        window.Show();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
        return window;
    }

    private static void Click(Window window, Control control)
    {
        var center = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window);
        Assert.True(center.HasValue, "the control must be laid out and visible before it can be clicked");
        window.MouseDown(center.Value, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(center.Value, MouseButton.Left, RawInputModifiers.None);
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
    }

    [AvaloniaFact]
    public void A_component_takes_from_the_nearest_one_above_what_it_offers()
    {
        var consumer = new Consumer();
        var provider = new Provider { ChildContent = () => consumer };
        var window = Show(provider);

        // The store is state on the provider, and the plain object a property of it: both reach the component inside.
        Assert.Equal("nobody", User(consumer).Text);
        Assert.Equal("nobody", User(provider).Text);
        Assert.Equal("dark", Find<TextBlock>(consumer, text => text.Name == "Theme").Text);

        // One store for both: what the inner one writes, the outer one shows.
        Click(window, Find<Button>(consumer, button => button.Name == "Rename"));
        Assert.Equal("alice", User(consumer).Text);
        Assert.Equal("alice", User(provider).Text);
    }

    [AvaloniaFact]
    public void Of_two_that_offer_it_the_nearest_one_is_taken_from()
    {
        var consumer = new Consumer();
        var inner = new Provider { ChildContent = () => consumer };
        var outer = new Provider { ChildContent = () => inner };
        var window = Show(outer);

        Click(window, Find<Button>(consumer, button => button.Name == "Rename"));

        Assert.Equal("alice", User(consumer).Text);
        Assert.Equal("alice", User(inner).Text);
        Assert.Equal("nobody", User(outer).Text);
    }

    [AvaloniaFact]
    public void An_optional_context_stays_null_where_nobody_offers_it()
    {
        var maybe = new MaybeTheme();
        Show(maybe);

        Assert.Equal("none", ((TextBlock)maybe.Content!).Text);
    }

    [AvaloniaFact]
    public void What_a_component_took_follows_when_the_one_offering_it_hands_down_another()
    {
        var taker = new SeatTaker();
        var host = new SeatHost { ChildContent = () => taker };
        var window = Show(host);

        // The one offered, at the start; and what is read of it.
        Assert.Same(host.Seat, taker.Taken);
        Assert.Equal("first", Find<TextBlock>(taker, text => text.Name == "Holder").Text);
        Assert.Equal("FIRST", Find<TextBlock>(taker, text => text.Name == "Upper").Text);

        // The one offering replaces it: the taker has the new one, and what it shows and reads of it follow.
        Click(window, Find<Button>(host, button => button.Name == "Replace"));
        Assert.Same(host.Seat, taker.Taken);
        Assert.Equal("second", Find<TextBlock>(taker, text => text.Name == "Holder").Text);
        Assert.Equal("SECOND", Find<TextBlock>(taker, text => text.Name == "Upper").Text);
    }

    [AvaloniaFact]
    public void What_the_taker_took_itself_is_kept_until_the_one_offering_it_hands_down_another()
    {
        var taker = new SeatTaker();
        var host = new SeatHost { ChildContent = () => taker };
        var window = Show(host);

        // Written by the taker: state as any other, kept while nothing is offered anew.
        Click(window, Find<Button>(taker, button => button.Name == "Own"));
        Assert.Equal("own", Find<TextBlock>(taker, text => text.Name == "Holder").Text);
        Assert.NotSame(host.Seat, taker.Taken);

        Click(window, Find<Button>(host, button => button.Name == "Replace"));
        Assert.Same(host.Seat, taker.Taken);
        Assert.Equal("second", Find<TextBlock>(taker, text => text.Name == "Holder").Text);
    }

    [AvaloniaFact]
    public void An_optional_context_follows_too_between_none_and_one()
    {
        var maybe = new MaybeTheme();
        var host = new ThemeHost { ChildContent = () => maybe };
        var window = Show(host);

        Assert.Equal("none", ((TextBlock)maybe.Content!).Text);
        Click(window, Find<Button>(host, button => button.Name == "Toggle"));
        Assert.Equal("light", ((TextBlock)maybe.Content!).Text);
        Click(window, Find<Button>(host, button => button.Name == "Toggle"));
        Assert.Equal("none", ((TextBlock)maybe.Content!).Text);
    }

    [AvaloniaFact]
    public void Where_nobody_offers_what_is_required_the_view_is_not_built_and_it_is_said()
    {
        Exception? said = null;
        var before = Rx.OnError;
        Rx.OnError = ex => said = ex;
        try
        {
            var needy = new Needy();
            Show(needy);

            var shown = Assert.IsType<TextBlock>(needy.Content);
            Assert.StartsWith("[Arazor] Needy could not be built:", shown.Text, StringComparison.Ordinal);
            Assert.Contains("offers a SessionStore", shown.Text, StringComparison.Ordinal);
            Assert.NotNull(said);
        }
        finally
        {
            Rx.OnError = before;
        }
    }
}
