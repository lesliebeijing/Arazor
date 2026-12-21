using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Xunit;

namespace FlowDeck.Tests;

public sealed class SmokeTests
{
    [AvaloniaFact]
    public void The_main_window_opens_with_the_FlowDeck_view()
    {
        var (window, view) = DeckUi.OpenFreshApp();

        Assert.Equal("FlowDeck", window.Title);
        Assert.IsType<MainView>(view);
        Assert.Contains(TestUi.FindAll<TextBlock>(view), text => text.Text == "FlowDeck");
    }
}
