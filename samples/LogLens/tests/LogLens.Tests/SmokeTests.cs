using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Xunit;

namespace LogLens.Tests;

public sealed class SmokeTests
{
    [AvaloniaFact]
    public void The_main_window_opens_with_the_LogLens_view()
    {
        var (window, view) = LensUi.OpenFreshApp();

        Assert.Equal("LogLens", window.Title);
        Assert.IsType<MainView>(view);
        Assert.Contains(TestUi.FindAll<TextBlock>(view), text => text.Text == "LogLens");
    }
}
