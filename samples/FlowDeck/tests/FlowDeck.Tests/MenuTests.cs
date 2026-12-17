using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using FlowDeck.Components;
using FlowDeck.Services;
using Xunit;

namespace FlowDeck.Tests;

public sealed class MenuTests
{
    [AvaloniaFact]
    public void A_card_context_menu_edits_and_deletes_the_card()
    {
        var workspace = BoardOps.CreateDefaultWorkspace();
        var board = workspace.Boards[0];
        workspace = BoardOps.AddCard(workspace, board.Id, board.Columns[0].Id, Guid.NewGuid(), "A");
        var (window, view) = TestUi.OpenFreshApp();
        view.ShowWorkspaceForTests(workspace);
        TestUi.Settle(window);

        var menu = Assert.IsType<ContextMenu>(TestUi.Card(view, "A").ContextMenu);
        var items = menu.Items.OfType<MenuItem>().ToArray();
        Assert.Equal(new[] { "编辑", "删除" }, items.Select(item => item.Header as string).ToArray());

        items[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        TestUi.Settle(window);
        Assert.NotNull(TestUi.Find<CardEditorDialog>(window));
        TestUi.Key(window, PhysicalKey.Escape);

        menu = Assert.IsType<ContextMenu>(TestUi.Card(view, "A").ContextMenu);
        menu.Items.OfType<MenuItem>().ElementAt(1).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        TestUi.Settle(window);
        Assert.NotNull(TestUi.Find<ConfirmDialog>(window));
    }
}
