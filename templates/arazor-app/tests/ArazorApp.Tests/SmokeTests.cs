using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Xunit;

namespace ArazorApp.Tests;

/// <summary>The shell, on the headless platform: the home page opens, and the sidebar switches to the settings page.</summary>
public sealed class SmokeTests
{
    [AvaloniaFact]
    public void The_shell_opens_and_switches_pages()
    {
        var window = new MainWindow();
        window.Show();
        TestUi.Settle(window);

        Assert.Contains(TestUi.FindAll<TextBlock>(window), block => block.Text == "Hello, Arazor!");

        TestUi.Click(window, TestUi.Button(window, "设置"));
        Assert.Contains(TestUi.FindAll<TextBlock>(window), block => block.Text == "外观");

        TestUi.Click(window, TestUi.Button(window, "概览"));
        Assert.Contains(TestUi.FindAll<TextBlock>(window), block => block.Text == "Hello, Arazor!");
        window.Close();
    }
}
