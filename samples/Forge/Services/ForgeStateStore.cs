using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Forge.Models;

namespace Forge.Services;

public sealed class ForgeStateStore
{
    public ForgeStateStore(string filePath)
    {
        FilePath = Path.GetFullPath(filePath);
    }

    public static ForgeStateStore Default { get; } = new(ForgePaths.DefaultStateFile);

    public string FilePath { get; }

    public ForgeState Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new ForgeState();
            var json = File.ReadAllText(FilePath, Encoding.UTF8);
            return JsonSerializer.Deserialize(json, ForgeJsonContext.Default.ForgeState) ?? new ForgeState();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new ForgeState();
        }
    }

    public void Save(ForgeState state)
    {
        var directory = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        var temporary = FilePath + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(state, ForgeJsonContext.Default.ForgeState), new UTF8Encoding(false));
        File.Move(temporary, FilePath, overwrite: true);
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ForgeState))]
internal sealed partial class ForgeJsonContext : JsonSerializerContext
{
}
