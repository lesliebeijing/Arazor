using System.Text.Json;
using System.Text.Json.Serialization;
using Forge.Models;

namespace Forge.Services;

public sealed class ForgeSettingsLoadResult
{
    public ForgeSettings Settings { get; init; } = new();

    public string? Error { get; init; }

    public bool Exists { get; init; }
}

public static class ForgeSettingsStore
{
    public const string FileName = "forge.json";

    public static ForgeSettingsLoadResult Load(string workspacePath)
    {
        var path = Path.Combine(workspacePath, FileName);
        if (!File.Exists(path)) return new ForgeSettingsLoadResult();
        try
        {
            var json = File.ReadAllText(path);
            var settings = JsonSerializer.Deserialize(json, ForgeSettingsJsonContext.Default.ForgeSettings) ?? new ForgeSettings();
            return new ForgeSettingsLoadResult { Settings = settings, Exists = true };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new ForgeSettingsLoadResult { Error = ex.Message };
        }
    }
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(ForgeSettings))]
internal sealed partial class ForgeSettingsJsonContext : JsonSerializerContext
{
}
