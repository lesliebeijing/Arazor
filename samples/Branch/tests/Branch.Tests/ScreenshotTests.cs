using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Branch.Components;
using Xunit;

namespace Branch.Tests;

public sealed class ScreenshotTests
{
    [AvaloniaFact]
    public void Saves_the_sample_screenshot_when_requested()
    {
        var output = Environment.GetEnvironmentVariable("BRANCH_SCREENSHOT_PATH");
        if (string.IsNullOrWhiteSpace(output)) return;

        var (window, view) = BranchUi.OpenFreshApp();
        var target = view.SessionForTests.AllNodes().First(node => node.Title.StartsWith("键盘操作", StringComparison.Ordinal));
        TestUi.Find<OutlineNodeView>(window, node => ReferenceEquals(node.Node, target)).TitleBox!.Focus();
        TestUi.Settle(window);

        var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        frame.Save(output, PngBitmapEncoderOptions.Default);
        Assert.True(File.Exists(output));
        window.Close();
    }
}
