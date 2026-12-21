using Avalonia.Controls;
using Xunit;

namespace Lumen.Tests;

/// <summary>
/// The windows of this application in a test, with a library or without one. Finding a control, clicking it, typing
/// into it, waiting for it: <c>TestUi</c>, shared with the tests of every Arazor application (Arazor.Testing).
/// </summary>
internal static class LumenUi
{
    public static (Window Window, MainView View) OpenApp()
    {
        var window = new MainWindow();
        window.Show();
        TestUi.Settle(window);
        return (window, Assert.IsType<MainView>(window.Content));
    }

    public static (Window Window, MainView View) OpenEmptyApp()
    {
        TestData.ClearFolder();
        return OpenApp();
    }

    public static (Window Window, MainView View) OpenFolderApp(string folder)
    {
        TestData.SetFolder(folder);
        var result = OpenApp();
        TestData.ClearFolder();
        TestUi.WaitUntil(result.Window, () => result.View.LibraryForTests is not null && !result.View.IsScanningForTests);
        return result;
    }
}
