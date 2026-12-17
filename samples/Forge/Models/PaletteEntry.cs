namespace Forge.Models;

/// <summary>One row of the quick-open / command-palette overlay.</summary>
public sealed class PaletteEntry
{
    public PaletteEntry(string title, string detail, Func<Task> execute)
    {
        Title = title;
        Detail = detail;
        Execute = execute;
    }

    public string Title { get; }

    public string Detail { get; }

    public Func<Task> Execute { get; }
}
