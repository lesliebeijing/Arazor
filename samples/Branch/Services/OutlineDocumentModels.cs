using System.Text.Json.Serialization;

namespace Branch.Services;

public sealed class OutlineDocumentDto
{
    public int? Version { get; set; }
    public List<OutlineNodeDto>? Roots { get; set; }
}

public sealed class OutlineNodeDto
{
    public Guid Id { get; set; }
    public string? Title { get; set; }
    public bool? Expanded { get; set; }
    public List<OutlineNodeDto>? Children { get; set; }
}

[JsonSourceGenerationOptions(
    WriteIndented = true,
    MaxDepth = 256,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(OutlineDocumentDto))]
internal partial class BranchJsonContext : JsonSerializerContext
{
}
