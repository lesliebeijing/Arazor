using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Xunit;

namespace Branch.Tests;

public sealed class SmokeTests
{
    [AvaloniaFact]
    public void Main_window_shows_the_branch_heading()
    {
        var (window, view) = BranchUi.OpenFreshApp();

        Assert.Equal("Branch", window.Title);
        Assert.IsType<MainView>(window.Content);
        Assert.Contains(TestUi.FindAll<TextBlock>(view), block => block.Text == "Branch");
        Assert.Contains(TestUi.FindAll<TextBlock>(view), block => block.Text == "层级大纲笔记");
        window.Close();
    }
}
