using Avalonia.Controls;
using Xunit;

namespace GitClient.Tests;

/// <summary>
/// The windows of this application in a test. Finding what is on them, clicking it, typing into it, waiting for it:
/// <c>TestUi</c>, shared with the tests of every Arazor application (Arazor.Testing).
/// </summary>
internal static class GitUi
{
    public static (Window Window, MainView View) Open()
    {
        var window = new MainWindow();
        window.Show();
        TestUi.Settle(window);
        return (window, Assert.IsType<MainView>(window.Content));
    }
}
