namespace Forge.Models;

/// <summary>The optional `forge.json` at a workspace root.</summary>
public sealed class ForgeSettings
{
    public string? StartupProject { get; set; }

    public DebugSettings Debug { get; set; } = new();
}

public sealed class DebugSettings
{
    public List<string> Args { get; set; } = new();

    public Dictionary<string, string> Env { get; set; } = new(StringComparer.Ordinal);

    public string? WorkingDirectory { get; set; }

    public bool StopAtEntry { get; set; }
}
