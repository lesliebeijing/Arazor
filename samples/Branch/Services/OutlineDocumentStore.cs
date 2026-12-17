using System.Text;
using System.Text.Json;
using Branch.Models;

namespace Branch.Services;

public sealed record OutlineLoadResult(OutlineSession? Session, string? Error);

public static class OutlineDocumentStore
{
    public const int CurrentVersion = 1;
    public const string DocumentEnvironmentVariable = "BRANCH_DOCUMENT";

    public static string ResolveStartupPath()
    {
        var fromEnvironment = Environment.GetEnvironmentVariable(DocumentEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(fromEnvironment)) return Path.GetFullPath(fromEnvironment);
        var baseDirectory = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (string.IsNullOrWhiteSpace(baseDirectory)) baseDirectory = AppContext.BaseDirectory;
        return Path.Combine(baseDirectory, "Branch", "outline.json");
    }

    public static OutlineLoadResult Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return new OutlineLoadResult(null, $"找不到文件：{path}");
            using var stream = File.OpenRead(path);
            var document = JsonSerializer.Deserialize(stream, BranchJsonContext.Default.OutlineDocumentDto);
            if (document == null) return new OutlineLoadResult(null, "大纲文件为空或不是有效 JSON。");
            if (document.Version != CurrentVersion)
                return new OutlineLoadResult(null, $"不支持的大纲版本：{document.Version?.ToString() ?? "缺失"}");

            var usedIds = new HashSet<Guid>();
            var roots = new List<OutlineNode>();
            if (document.Roots != null)
            {
                foreach (var node in document.Roots) roots.Add(BuildNode(node, usedIds));
            }
            return new OutlineLoadResult(new OutlineSession(path, roots), null);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return new OutlineLoadResult(null, $"读取大纲失败：{ex.Message}");
        }
    }

    /// <summary>Returns null on success, otherwises a displayable error message.</summary>
    public static string? Save(string path, OutlineSession session)
    {
        string? temporary = null;
        try
        {
            var document = new OutlineDocumentDto
            {
                Version = CurrentVersion,
                Roots = session.Roots.Select(ToDto).ToList(),
            };
            var json = JsonSerializer.Serialize(document, BranchJsonContext.Default.OutlineDocumentDto);
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(temporary, json, new UTF8Encoding(false));
            File.Move(temporary, path, overwrite: true);
            temporary = null;
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return $"保存失败：{ex.Message}";
        }
        finally
        {
            if (temporary != null)
            {
                try
                {
                    if (File.Exists(temporary)) File.Delete(temporary);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }
    }

    private static OutlineNode BuildNode(OutlineNodeDto dto, HashSet<Guid> usedIds)
    {
        var id = dto.Id == Guid.Empty || usedIds.Contains(dto.Id) ? Guid.NewGuid() : dto.Id;
        usedIds.Add(id);
        var children = new List<OutlineNode>();
        if (dto.Children != null)
        {
            foreach (var child in dto.Children) children.Add(BuildNode(child, usedIds));
        }
        return new OutlineNode(id, dto.Title ?? "未命名", dto.Expanded ?? true, children);
    }

    private static OutlineNodeDto ToDto(OutlineNode node)
        => new()
        {
            Id = node.Id,
            Title = node.Title,
            Expanded = node.Expanded,
            Children = node.Children.Select(ToDto).ToList(),
        };
}
