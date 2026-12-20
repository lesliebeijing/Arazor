using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Arazor.Tests.Fixtures.Dialogs;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// What the kit adds to markup: a <c>&lt;ContextMenu&gt;</c> written as a child is the right-click menu of its parent
/// (<c>Fixtures/Dialogs/MenuHost.arazor</c>).
/// </summary>
public sealed class KitTests
{
    private static IEnumerable<ILogical> Descendants(ILogical root)
    {
        foreach (var child in root.LogicalChildren)
        {
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    private static T Find<T>(Control root, Func<T, bool>? predicate = null) where T : Control
        => Descendants(root).OfType<T>().First(control => predicate == null || predicate(control));

    private static Window Show(Control content)
    {
        var window = new Window { Width = 400, Height = 400, Content = content };
        window.Show();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
        return window;
    }

    private static void ClickMenuItem(MenuItem item) => item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

    [AvaloniaFact]
    public void A_context_menu_written_as_a_child_is_the_right_click_menu_of_its_parent()
    {
        var host = new MenuHost();
        var window = Show(host);

        // The button: its menu has the items written in it, in their order, and they call the code of the page.
        var target = Find<Button>(host, button => button.Name == "Target");
        var menu = Assert.IsType<ContextMenu>(target.ContextMenu);
        var items = menu.Items.OfType<Control>().ToArray();
        Assert.Equal(new string?[] { "one", null, "two" }, items.Select(item => (item as MenuItem)?.Header?.ToString() ?? (item is Separator ? null : "?")).ToArray());
        ClickMenuItem((MenuItem)items[0]!);
        ClickMenuItem((MenuItem)items[2]!);
        Assert.Equal(2, host.Picked); // "one" set it to 1, "two" to 2

        // A row of a loop: each menu closes over its own item.
        var row = Find<TextBlock>(host, text => text.Name == "b");
        ClickMenuItem((MenuItem)((ContextMenu)row.ContextMenu!).Items[0]!);
        Assert.Equal("b", host.PickedFrom);

        // A single-content parent: the menu takes no room there; the text block is its one child.
        var single = Find<Border>(host, border => border.Name == "Single");
        Assert.IsType<ContextMenu>(single.ContextMenu);
        Assert.Equal("the one child", ((TextBlock)single.Child!).Text);
    }
}
