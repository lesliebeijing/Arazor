using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using FlowDeck.Models;
using FlowDeck.Services;
using Xunit;

namespace FlowDeck.Tests;

public sealed class PerformanceTests
{
    private readonly ITestOutputHelper _output;

    public PerformanceTests(ITestOutputHelper output) => _output = output;

    [AvaloniaFact]
    public void Two_hundred_and_forty_cards_render_filter_and_move()
    {
        var workspace = BuildWorkspace();
        var (window, view) = TestUi.OpenFreshApp();
        var watch = Stopwatch.StartNew();
        view.ShowWorkspaceForTests(workspace);
        TestUi.Settle(window);
        watch.Stop();
        var cardControls = TestUi.FindAll<Border>(view).Count(border => border.Classes.Contains("card"));
        _output.WriteLine($"load 240 cards: {watch.ElapsedMilliseconds} ms, {cardControls} card controls, " +
                          $"{TestUi.FindAll<Border>(view).Count(border => border.Classes.Contains("board-column"))} columns");
        Assert.Equal(240, cardControls);

        watch.Restart();
        TestUi.SetText(window, "搜索卡片…", "Card 150");
        watch.Stop();
        var visible = TestUi.FindAll<Border>(view).Count(border => border.Classes.Contains("card"));
        _output.WriteLine($"filter to 1 card: {watch.ElapsedMilliseconds} ms, {visible} visible card controls");
        Assert.Equal(1, visible);

        TestUi.SetText(window, "搜索卡片…", "");
        var card = TestUi.Card(view, "Card 5");
        card.Focus();
        TestUi.Settle(window);
        watch.Restart();
        TestUi.Key(window, PhysicalKey.ArrowDown, RawInputModifiers.Control);
        watch.Stop();
        var moved = view.WorkspaceForTests.Boards[0].Columns[0].Cards.Select(item => item.Title).Take(8).ToArray();
        _output.WriteLine($"move one card in an 80-card column: {watch.ElapsedMilliseconds} ms; first cards: {string.Join(", ", moved)}");
        Assert.Equal("Card 6", moved[5]);
        Assert.Equal("Card 5", moved[6]);
        TestUi.WaitForSaved(window, view);
    }

    private static Workspace BuildWorkspace()
    {
        var workspace = BoardOps.CreateDefaultWorkspace();
        var board = workspace.Boards[0];
        for (var i = 0; i < 240; i++)
        {
            workspace = BoardOps.AddCard(
                workspace, board.Id, board.Columns[i / 80].Id, Guid.NewGuid(), $"Card {i}", $"Note {i}");
        }
        return workspace;
    }
}
