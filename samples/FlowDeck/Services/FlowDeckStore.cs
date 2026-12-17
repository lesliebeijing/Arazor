using System.Globalization;
using System.Text;
using System.Text.Json;
using FlowDeck.Models;

namespace FlowDeck.Services;

public sealed class WorkspaceFileDto
{
    public int Version { get; set; } = 1;
    public List<BoardDto> Boards { get; set; } = new();
    public Guid ActiveBoardId { get; set; }
}

public sealed class BoardDto
{
    public Guid Id { get; set; }
    public string Title { get; set; } = "";
    public List<ColumnDto> Columns { get; set; } = new();
}

public sealed class ColumnDto
{
    public Guid Id { get; set; }
    public string Title { get; set; } = "";
    public List<CardDto> Cards { get; set; } = new();
}

public sealed class CardDto
{
    public Guid Id { get; set; }
    public string Title { get; set; } = "";
    public string Notes { get; set; } = "";
}

/// <summary>The workspace read from the file, its active board id, and a message for the user when loading recovered.</summary>
public sealed record WorkspaceLoadResult(Workspace Workspace, Guid ActiveBoardId, string? Error);

public sealed class FlowDeckStore
{
    public const int CurrentVersion = 1;
    public const string DataPathEnvironmentVariable = "FLOWDECK_DATA";

    private readonly SemaphoreSlim _writeGate = new(1, 1);

    public FlowDeckStore(string? filePath = null)
    {
        FilePath = ResolvePath(filePath);
    }

    public string FilePath { get; }

    public async Task<WorkspaceLoadResult> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(FilePath))
            return DefaultResult();

        try
        {
            WorkspaceFileDto? document;
            await using (var stream = new FileStream(
                             FilePath, FileMode.Open, FileAccess.Read, FileShare.Read, 4096,
                             FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                document = await JsonSerializer.DeserializeAsync(
                    stream, FlowDeckJsonContext.Default.WorkspaceFileDto, cancellationToken).ConfigureAwait(false);
            }

            return ReadDocument(document);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException)
        {
            var backup = TryBackupCorruptFile();
            var message = backup == null
                ? $"数据文件损坏：{ex.Message}"
                : $"数据文件损坏（{ex.Message}）原文件已备份到 {backup}。";
            return DefaultResult(message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return DefaultResult($"读取数据文件失败：{ex.Message}");
        }
    }

    /// <summary>Async atomic save, used by the normal autosave path.</summary>
    public async Task SaveAsync(Workspace workspace, Guid activeBoardId, CancellationToken cancellationToken = default)
    {
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var json = Serialize(workspace, activeBoardId);
            await WriteAsync(json, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    /// <summary>
    /// Synchronous save used only when the window closes. It waits for an in-flight async write through the same
    /// gate, so an older snapshot can never be moved into place after the flush.
    /// </summary>
    public void Save(Workspace workspace, Guid activeBoardId)
    {
        _writeGate.Wait();
        try
        {
            Write(Serialize(workspace, activeBoardId));
        }
        finally
        {
            _writeGate.Release();
        }
    }

    /// <summary>Reads a stream, for tests and future importers.</summary>
    public async Task<WorkspaceLoadResult> ReadAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        var document = await JsonSerializer.DeserializeAsync(
            stream, FlowDeckJsonContext.Default.WorkspaceFileDto, cancellationToken).ConfigureAwait(false);
        return ReadDocument(document);
    }

    private static WorkspaceLoadResult ReadDocument(WorkspaceFileDto? document)
    {
        if (document == null) throw new InvalidDataException("数据文件为空。");
        if (document.Version != CurrentVersion)
            throw new InvalidDataException($"不支持的数据文件版本：{document.Version}。");
        if (document.Boards == null || document.Boards.Count == 0)
            throw new InvalidDataException("数据文件没有看板。");

        var boardIds = new HashSet<Guid>();
        var columnIds = new HashSet<Guid>();
        var cardIds = new HashSet<Guid>();
        var boards = new Board[document.Boards.Count];
        for (var boardIndex = 0; boardIndex < document.Boards.Count; boardIndex++)
        {
            var boardDto = document.Boards[boardIndex] ?? throw new InvalidDataException("看板数据为空。");
            if (boardDto.Id == Guid.Empty || !boardIds.Add(boardDto.Id))
                throw new InvalidDataException("看板 ID 为空或重复。");

            var columns = new BoardColumn[boardDto.Columns?.Count ?? 0];
            for (var columnIndex = 0; columnIndex < columns.Length; columnIndex++)
            {
                var columnDto = boardDto.Columns![columnIndex] ?? throw new InvalidDataException("列数据为空。");
                if (columnDto.Id == Guid.Empty || !columnIds.Add(columnDto.Id))
                    throw new InvalidDataException("列 ID 为空或重复。");

                var cards = new BoardCard[columnDto.Cards?.Count ?? 0];
                for (var cardIndex = 0; cardIndex < cards.Length; cardIndex++)
                {
                    var cardDto = columnDto.Cards![cardIndex] ?? throw new InvalidDataException("卡片数据为空。");
                    if (cardDto.Id == Guid.Empty || !cardIds.Add(cardDto.Id))
                        throw new InvalidDataException("卡片 ID 为空或重复。");

                    cards[cardIndex] = new BoardCard(cardDto.Id, TitleOr(cardDto.Title, "未命名卡片"), cardDto.Notes ?? "");
                }
                columns[columnIndex] =
                    new BoardColumn(columnDto.Id, TitleOr(columnDto.Title, "未命名列"), cards);
            }

            boards[boardIndex] = new Board(boardDto.Id, TitleOr(boardDto.Title, "未命名看板"), columns);
        }

        var workspace = new Workspace(boards);
        var activeBoardId = boards.Any(board => board.Id == document.ActiveBoardId)
            ? document.ActiveBoardId
            : boards[0].Id;
        return new WorkspaceLoadResult(workspace, activeBoardId, null);
    }

    private static string TitleOr(string? title, string fallback)
    {
        var clean = title?.Trim() ?? "";
        return clean.Length == 0 ? fallback : clean;
    }

    private static WorkspaceLoadResult DefaultResult(string? error = null)
    {
        var workspace = BoardOps.CreateDefaultWorkspace();
        return new WorkspaceLoadResult(workspace, workspace.Boards[0].Id, error);
    }

    private static string Serialize(Workspace workspace, Guid activeBoardId)
    {
        var document = new WorkspaceFileDto
        {
            Version = CurrentVersion,
            ActiveBoardId = activeBoardId,
            Boards = workspace.Boards.Select(board => new BoardDto
            {
                Id = board.Id,
                Title = board.Title,
                Columns = board.Columns.Select(column => new ColumnDto
                {
                    Id = column.Id,
                    Title = column.Title,
                    Cards = column.Cards.Select(card => new CardDto
                    {
                        Id = card.Id,
                        Title = card.Title,
                        Notes = card.Notes,
                    }).ToList(),
                }).ToList(),
            }).ToList(),
        };
        return JsonSerializer.Serialize(document, FlowDeckJsonContext.Default.WorkspaceFileDto);
    }

    private async Task WriteAsync(string json, CancellationToken cancellationToken)
    {
        var (fullPath, temp) = PrepareWrite();
        try
        {
            await File.WriteAllTextAsync(temp, json, new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temp, fullPath, overwrite: true);
        }
        finally
        {
            TryDeleteTemp(temp);
        }
    }

    private void Write(string json)
    {
        var (fullPath, temp) = PrepareWrite();
        try
        {
            File.WriteAllText(temp, json, new UTF8Encoding(false));
            File.Move(temp, fullPath, overwrite: true);
        }
        finally
        {
            TryDeleteTemp(temp);
        }
    }

    private (string FullPath, string Temp) PrepareWrite()
    {
        var fullPath = Path.GetFullPath(FilePath);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        var temp = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        return (fullPath, temp);
    }

    private static void TryDeleteTemp(string temp)
    {
        try
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private string? TryBackupCorruptFile()
    {
        try
        {
            var directory = Path.GetDirectoryName(FilePath) ?? ".";
            Directory.CreateDirectory(directory);
            var stem = Path.GetFileNameWithoutExtension(FilePath);
            var extension = Path.GetExtension(FilePath);
            var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var backup = Path.Combine(directory, $"{stem}.corrupt-{stamp}{extension}");
            for (var i = 1; File.Exists(backup); i++)
                backup = Path.Combine(directory, $"{stem}.corrupt-{stamp}-{i}{extension}");

            File.Copy(FilePath, backup, overwrite: false);
            return backup;
        }
        catch
        {
            return null;
        }
    }

    private static string ResolvePath(string? filePath)
    {
        if (!string.IsNullOrWhiteSpace(filePath)) return Path.GetFullPath(filePath);

        var fromEnvironment = Environment.GetEnvironmentVariable(DataPathEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(fromEnvironment)) return Path.GetFullPath(fromEnvironment);

        var baseDirectory = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (string.IsNullOrWhiteSpace(baseDirectory)) baseDirectory = AppContext.BaseDirectory;
        return Path.Combine(baseDirectory, "FlowDeck", "workspace.json");
    }
}
