using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Xunit;

namespace Lumen.Tests;

public sealed class SmokeTests
{
    [AvaloniaFact]
    public void Main_window_shows_the_lumen_heading()
    {
        var (window, view) = LumenUi.OpenEmptyApp();

        Assert.Equal("Lumen", window.Title);
        Assert.IsType<MainView>(window.Content);
        Assert.Contains(TestUi.FindAll<TextBlock>(view), block => block.Text == "Lumen");
        Assert.Contains(TestUi.FindAll<TextBlock>(view), block => block.Text == "本地图片浏览器");
        window.Close();
    }
}
