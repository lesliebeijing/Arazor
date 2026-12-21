using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using FlowDeck.Models;
using FlowDeck.Services;
using Xunit;

namespace FlowDeck.Tests;

public sealed class ScreenshotTests
{
    [AvaloniaFact]
    public void Saves_the_sample_screenshot_when_requested()
    {
        var path = Environment.GetEnvironmentVariable("FLOWDECK_SCREENSHOT_PATH");
        if (string.IsNullOrWhiteSpace(path)) return;

        var workspace = BuildSampleWorkspace();
        var (window, view) = DeckUi.OpenFreshApp();
        view.ShowWorkspaceForTests(workspace);
        TestUi.Settle(window);

        var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        frame.Save(path, PngBitmapEncoderOptions.Default);
        Assert.True(File.Exists(path));
    }

    private static Workspace BuildSampleWorkspace()
    {
        var workspace = BoardOps.CreateDefaultWorkspace();
        var board = workspace.Boards[0];
        workspace = BoardOps.RenameBoard(workspace, board.Id, "我的看板");
        workspace = BoardOps.AddCard(workspace, board.Id, board.Columns[0].Id, Guid.NewGuid(),
            "设计 FlowDeck 图标", "深色底、青蓝色强调色");
        workspace = BoardOps.AddCard(workspace, board.Id, board.Columns[0].Id, Guid.NewGuid(),
            "整理产品路线图", "先把 M3 的拖拽和 M4 的撤销做扎实");
        workspace = BoardOps.AddCard(workspace, board.Id, board.Columns[1].Id, Guid.NewGuid(),
            "实现拖拽排序", "列内重排 + 跨列移动");
        workspace = BoardOps.AddCard(workspace, board.Id, board.Columns[2].Id, Guid.NewGuid(),
            "搭建 Arazor 示例工程", "");
        workspace = BoardOps.AddBoard(workspace, Guid.NewGuid(), "个人");
        return workspace;
    }
}
