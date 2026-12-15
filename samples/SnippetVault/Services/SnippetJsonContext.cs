using System.Text.Json.Serialization;

namespace SnippetVault.Services;

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(SnippetFileDto))]
internal partial class SnippetJsonContext : JsonSerializerContext
{
}
