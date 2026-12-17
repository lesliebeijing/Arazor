using Avalonia.Headless.XUnit;
using Xunit;

namespace Inkstone.Tests;

public sealed class SmokeTests
{
    [AvaloniaFact]
    public void App_opens_without_a_file()
    {
        TestData.ClearFile();
        var (window, view) = TestUi.OpenApp();
        Assert.Same(view, window.Content);
        window.Close();
    }
}
