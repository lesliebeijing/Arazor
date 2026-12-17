using System.Text.Json;
using FlowDeck.Services;
using Xunit;

namespace FlowDeck.Tests;

public sealed class FlowDeckStoreTests
{
    [Fact]
    public async Task Missing_file_loads_the_default_workspace_without_an_error()
    {
        var store = new FlowDeckStore(Path.Combine(TestData.NewDirectory(), "workspace.json"));

        var result = await store.LoadAsync(TestContext.Current.CancellationToken);

        Assert.Null(result.Error);
        Assert.Equal(3, result.Workspace.Boards[0].Columns.Count);
        Assert.Equal(result.Workspace.Boards[0].Id, result.ActiveBoardId);
    }

    [Fact]
    public async Task Save_and_load_round_trip_keeps_structure_and_active_board()
    {
        var directory = TestData.NewDirectory();
        var path = Path.Combine(directory, "workspace.json");
        var store = new FlowDeckStore(path);
        var workspace = BoardOps.CreateDefaultWorkspace();
        var board = workspace.Boards[0];
        var cardId = Guid.NewGuid();
        workspace = BoardOps.AddCard(workspace, board.Id, board.Columns[0].Id, cardId, "标题", "备注");
        var secondBoardId = Guid.NewGuid();
        workspace = BoardOps.AddBoard(workspace, secondBoardId, "第二块");

        await store.SaveAsync(workspace, secondBoardId, TestContext.Current.CancellationToken);

        Assert.Empty(Directory.GetFiles(directory, "*.tmp"));
        using (var document = JsonDocument.Parse(await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken)))
        {
            var root = document.RootElement;
            Assert.Equal(1, root.GetProperty("version").GetInt32());
            Assert.Equal(secondBoardId, root.GetProperty("activeBoardId").GetGuid());
            Assert.Equal(2, root.GetProperty("boards").GetArrayLength());
        }

        var loaded = await new FlowDeckStore(path).LoadAsync(TestContext.Current.CancellationToken);

        Assert.Null(loaded.Error);
        Assert.Equal(secondBoardId, loaded.ActiveBoardId);
        var loadedBoard = Assert.Single(loaded.Workspace.Boards, item => item.Id == board.Id);
        var loadedColumn = Assert.Single(loadedBoard.Columns, item => item.Id == board.Columns[0].Id);
        var loadedCard = Assert.Single(loadedColumn.Cards);
        Assert.Equal(cardId, loadedCard.Id);
        Assert.Equal("标题", loadedCard.Title);
        Assert.Equal("备注", loadedCard.Notes);
        Assert.Equal("第二块", Assert.Single(loaded.Workspace.Boards, item => item.Id == secondBoardId).Title);

        store.Save(workspace, board.Id);
        var syncLoad = await new FlowDeckStore(path).LoadAsync(TestContext.Current.CancellationToken);
        Assert.Equal(board.Id, syncLoad.ActiveBoardId);
    }

    [Fact]
    public async Task A_corrupt_file_is_backed_up_and_the_default_workspace_is_used()
    {
        var directory = TestData.NewDirectory();
        var path = Path.Combine(directory, "workspace.json");
        await File.WriteAllTextAsync(path, "{ this is not json", TestContext.Current.CancellationToken);
        var store = new FlowDeckStore(path);

        var result = await store.LoadAsync(TestContext.Current.CancellationToken);

        Assert.NotNull(result.Error);
        Assert.Contains("备份", result.Error);
        Assert.Equal(3, result.Workspace.Boards[0].Columns.Count);
        Assert.Single(Directory.GetFiles(directory, "workspace.corrupt-*.json"));
        Assert.Contains("{ this is not json",
            await File.ReadAllTextAsync(Path.Combine(directory, "workspace.json"), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task An_unknown_version_is_rejected_with_a_backup()
    {
        var directory = TestData.NewDirectory();
        var path = Path.Combine(directory, "workspace.json");
        await File.WriteAllTextAsync(path, "{\"version\":2,\"boards\":[]}", TestContext.Current.CancellationToken);
        var store = new FlowDeckStore(path);

        var result = await store.LoadAsync(TestContext.Current.CancellationToken);

        Assert.NotNull(result.Error);
        Assert.Contains("版本", result.Error);
        Assert.Single(Directory.GetFiles(directory, "workspace.corrupt-*.json"));
    }

    [Fact]
    public async Task Concurrent_saves_are_serialized_so_the_later_call_wins()
    {
        var path = Path.Combine(TestData.NewDirectory(), "workspace.json");
        var store = new FlowDeckStore(path);
        var workspace = BoardOps.CreateDefaultWorkspace();
        var board = workspace.Boards[0];
        var first = BoardOps.RenameBoard(workspace, board.Id, "One");
        var second = BoardOps.RenameBoard(first, board.Id, "Two");

        var one = store.SaveAsync(first, board.Id, TestContext.Current.CancellationToken);
        var two = store.SaveAsync(second, board.Id, TestContext.Current.CancellationToken);
        await Task.WhenAll(one, two);

        var loaded = await new FlowDeckStore(path).LoadAsync(TestContext.Current.CancellationToken);
        Assert.Equal("Two", loaded.Workspace.Boards[0].Title);
    }
}
