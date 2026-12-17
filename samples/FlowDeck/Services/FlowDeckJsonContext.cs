using System.Text.Json.Serialization;

namespace FlowDeck.Services;

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(WorkspaceFileDto))]
internal partial class FlowDeckJsonContext : JsonSerializerContext
{
}
