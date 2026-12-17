using System.Text.Json.Serialization;

namespace LogLens.Services;

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(LogLensSettings))]
internal partial class SettingsJsonContext : JsonSerializerContext
{
}
