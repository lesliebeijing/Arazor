using Avalonia.Controls;
using Xunit;

namespace Branch.Tests;

/// <summary>
/// The windows of this application in a test. Finding what is on them, clicking it, typing into it, waiting for it:
/// <c>TestUi</c>, shared with the tests of every Arazor application (Arazor.Testing).
/// </summary>
internal static class BranchUi
{
    public static (Window Window, MainView View) OpenFreshApp()
    {
        TestData.UseFreshDocument();
        return OpenApp();
    }

    public static (Window Window, MainView View) OpenApp()
    {
        var window = new MainWindow();
        window.Show();
        TestUi.Settle(window);
        return (window, Assert.IsType<MainView>(window.Content));
    }
}
