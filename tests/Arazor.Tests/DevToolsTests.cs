using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Arazor.Runtime;
using Arazor.Runtime.Diagnostics;
using Arazor.Testing;
using Xunit;

namespace Arazor.Tests;

/// <summary>The development window: the recent effect runs, newest first, following what happens while it is open.</summary>
public sealed class DevToolsTests
{
    [AvaloniaFact]
    public async Task The_window_shows_what_an_effect_ran_because_of_and_follows_new_runs()
    {
        var owner = new Window { Width = 400, Height = 300, Content = new Button() };
        owner.Show();
        TestUi.Settle(owner);
        var window = DevTools.Show(owner);
        TestUi.Settle(window);

        using var scope = new ReactiveScope();
        var count = new Signal<int>(0, "count");
        scope.Effect(() => { _ = count.Value; }, "DevToolsTest");
        count.Value = 1;
        TestUi.Settle(window);
        var list = TestUi.Find<ListBox>(window);
        var lines = list.Items.Cast<object?>().Select(item => item?.ToString() ?? "").ToArray();
        Assert.Contains(lines, line => line.Contains("DevToolsTest") && line.Contains("because count"));

        window.Close();
        owner.Close();
    }
}
