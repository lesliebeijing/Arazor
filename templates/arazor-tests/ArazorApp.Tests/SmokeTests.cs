using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Xunit;

namespace ArazorApp.Tests;

/// <summary>
/// The window of the application, on the headless platform: laid out and drawn as it is for the user, and never
/// shown. Finding what is on it, clicking it, typing into it, waiting for it, is in TestUi (Arazor.Testing).
/// </summary>
public sealed class SmokeTests
{
    [AvaloniaFact]
    public void The_window_shows_the_view_and_it_counts()
    {
        var window = new MainWindow();
        window.Show();
        TestUi.Settle(window);

        Assert.Equal("ArazorApp", window.Title);
        Assert.Contains(TestUi.FindAll<TextBlock>(window), block => block.Text == "Hello from Arazor");

        // The buttons of the view, by what they say; the text that follows the state.
        TestUi.Click(window, TestUi.Button(window, "+1"));
        TestUi.Click(window, TestUi.Button(window, "+1"));
        Assert.Contains(TestUi.FindAll<TextBlock>(window), block => block.Text == "Count: 2");
        Assert.True(TestUi.Button(window, "Reset").IsEnabled);

        // The box with the placeholder, set as the user would type into it.
        TestUi.SetText(window, "What is your name?", "Ada");
        Assert.Contains(TestUi.FindAll<TextBlock>(window), block => block.Text == "Hello, Ada!");

        TestUi.Click(window, TestUi.Button(window, "Reset"));
        Assert.Contains(TestUi.FindAll<TextBlock>(window), block => block.Text == "Count: 0");
        Assert.False(TestUi.Button(window, "Reset").IsEnabled);
        window.Close();
    }
}
