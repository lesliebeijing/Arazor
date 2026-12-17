namespace Forge.Models;

/// <summary>The small persisted state file. The JSON source generator keeps native publishing reflection-free.</summary>
public sealed class ForgeState
{
    public string? LastWorkspace { get; set; }

    public List<string> RecentWorkspaces { get; set; } = new();

    public List<string> OpenFiles { get; set; } = new();

    public string? ActiveFile { get; set; }

    public string? StartupProject { get; set; }

    public List<string> ExpandedDirectories { get; set; } = new();

    public List<StoredBreakpoint> Breakpoints { get; set; } = new();

    public double? WindowWidth { get; set; }

    public double? WindowHeight { get; set; }
}

public sealed class StoredBreakpoint
{
    public string FilePath { get; set; } = "";

    public int Line { get; set; }
}
