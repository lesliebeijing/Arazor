using System.Globalization;
using System.Text;
using System.Text.Json;
using SnippetVault.Models;

namespace SnippetVault.Services;

public sealed class SnippetFileDto
{
    public int Version { get; set; } = 1;
    public List<SnippetDto> Snippets { get; set; } = new();
}

public sealed class SnippetDto
{
    public Guid Id { get; set; }
    public string Title { get; set; } = "";
    public string Language { get; set; } = "";
    public string[] Tags { get; set; } = Array.Empty<string>();
    public string Content { get; set; } = "";
    public bool IsFavorite { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

public sealed record SnippetLoadResult(IReadOnlyList<Snippet> Snippets, string? Error);

public sealed class SnippetStore
{
    public const int CurrentVersion = 1;
    public const string DataPathEnvironmentVariable = "SNIPPET_VAULT_DATA";

    public SnippetStore(string? filePath = null)
    {
        FilePath = ResolvePath(filePath);
    }

    public string FilePath { get; }

    public SnippetLoadResult Load()
    {
        if (!File.Exists(FilePath))
            return new SnippetLoadResult(Array.Empty<Snippet>(), null);

        try
        {
            return new SnippetLoadResult(Read(FilePath), null);
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException)
        {
            var backup = TryBackupCorruptFile();
            var message = backup == null
                ? $"数据文件损坏：{ex.Message}"
                : $"数据文件损坏，原文件已备份到 {backup}。";
            return new SnippetLoadResult(Array.Empty<Snippet>(), message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new SnippetLoadResult(Array.Empty<Snippet>(), $"读取数据文件失败：{ex.Message}");
        }
    }

    public void Save(IEnumerable<Snippet> snippets) => Write(FilePath, snippets);

    public List<Snippet> Read(string path)
    {
        var fullPath = Path.GetFullPath(path);
        using var stream = File.OpenRead(fullPath);
        return Read(stream);
    }

    public List<Snippet> Read(Stream stream)
    {
        using var reader = new StreamReader(
            stream,
            Encoding.UTF8,
            detectEncodingFromByteOrderMarks: true,
            bufferSize: 1024,
            leaveOpen: true);
        return Parse(reader.ReadToEnd());
    }

    public List<Snippet> Import(Stream stream)
        => Read(stream).Select(CloneWithNewId).ToList();

    private static List<Snippet> Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new InvalidDataException("数据文件为空。");

        var document = JsonSerializer.Deserialize(json, SnippetJsonContext.Default.SnippetFileDto)
            ?? throw new InvalidDataException("数据文件为空。");

        if (document.Version != CurrentVersion)
            throw new InvalidDataException($"不支持的数据文件版本：{document.Version}。");

        return (document.Snippets ?? new List<SnippetDto>()).Select(ToSnippet).ToList();
    }

    public void Write(string path, IEnumerable<Snippet> snippets)
    {
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

        var temp = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                Write(stream, snippets);
            File.Move(temp, fullPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                try { File.Delete(temp); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    public void Write(Stream stream, IEnumerable<Snippet> snippets)
    {
        var document = new SnippetFileDto
        {
            Version = CurrentVersion,
            Snippets = snippets.Select(ToDto).ToList(),
        };
        var json = JsonSerializer.Serialize(document, SnippetJsonContext.Default.SnippetFileDto);

        if (stream.CanSeek)
        {
            stream.SetLength(0);
            stream.Position = 0;
        }

        using var writer = new StreamWriter(stream, new UTF8Encoding(false), 1024, leaveOpen: true);
        writer.Write(json);
        writer.Flush();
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
        return Path.Combine(baseDirectory, "SnippetVault", "snippets.json");
    }

    private static Snippet ToSnippet(SnippetDto dto) => new()
    {
        Id = dto.Id == Guid.Empty ? Guid.NewGuid() : dto.Id,
        Title = dto.Title ?? "",
        Language = dto.Language ?? "",
        Tags = NormalizeTags(dto.Tags),
        Content = dto.Content ?? "",
        IsFavorite = dto.IsFavorite,
        CreatedAtUtc = dto.CreatedAtUtc == default ? DateTimeOffset.UtcNow : dto.CreatedAtUtc,
        UpdatedAtUtc = dto.UpdatedAtUtc == default ? DateTimeOffset.UtcNow : dto.UpdatedAtUtc,
    };

    private static Snippet CloneWithNewId(Snippet source) => new()
    {
        Id = Guid.NewGuid(),
        Title = source.Title,
        Language = source.Language,
        Tags = source.Tags.ToArray(),
        Content = source.Content,
        IsFavorite = source.IsFavorite,
        CreatedAtUtc = source.CreatedAtUtc,
        UpdatedAtUtc = source.UpdatedAtUtc,
    };

    private static SnippetDto ToDto(Snippet snippet) => new()
    {
        Id = snippet.Id,
        Title = snippet.Title,
        Language = snippet.Language,
        Tags = snippet.Tags.ToArray(),
        Content = snippet.Content,
        IsFavorite = snippet.IsFavorite,
        CreatedAtUtc = snippet.CreatedAtUtc,
        UpdatedAtUtc = snippet.UpdatedAtUtc,
    };

    private static string[] NormalizeTags(IEnumerable<string>? tags)
    {
        if (tags == null) return Array.Empty<string>();
        return tags
            .Where(tag => !string.IsNullOrWhiteSpace(tag))
            .Select(tag => tag.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }
}
