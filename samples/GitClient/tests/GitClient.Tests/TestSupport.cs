using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace GitClient.Tests;

internal static class TestUi
{
    public static (Window Window, MainView View) Open()
    {
        var window = new MainWindow();
        window.Show();
        Settle(window);
        return (window, Assert.IsType<MainView>(window.Content));
    }

    public static void Settle(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
        Dispatcher.UIThread.RunJobs();
    }

    public static IEnumerable<ILogical> Descendants(ILogical root)
    {
        foreach (var child in root.LogicalChildren)
        {
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }
}
