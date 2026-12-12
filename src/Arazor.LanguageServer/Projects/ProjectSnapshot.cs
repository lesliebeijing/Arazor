using System;
using System.Collections.Generic;

namespace Arazor.LanguageServer.Projects;

/// <summary>The compiler options that change how a .arazor file is read.</summary>
public sealed record ProjectOptions(string RootNamespace, string LangVersion, string Nullable, IReadOnlyList<string> Defines);

/// <summary>
/// What the build of one project hands to the compiler: the assemblies it references, the C# files it compiles,
/// the .arazor files the generator is given, and the options in between. As the build sees them, because they
/// come from the build of the project itself (a design-time one).
/// </summary>
public sealed class ProjectSnapshot
{
    public ProjectSnapshot(string path, IReadOnlyList<string> references, IReadOnlyList<string> sources,
        IReadOnlyList<string> markupFiles, ProjectOptions options)
    {
        Path = path;
        References = references;
        Sources = sources;
        MarkupFiles = markupFiles;
        Options = options;
    }

    /// <summary>Full path of the project file.</summary>
    public string Path { get; }

    public string Directory => System.IO.Path.GetDirectoryName(Path)!;

    /// <summary>Full paths of the assemblies, the ones from packages and projects included.</summary>
    public IReadOnlyList<string> References { get; }

    /// <summary>Full paths of the C# files, the ones the SDK generates included.</summary>
    public IReadOnlyList<string> Sources { get; }

    /// <summary>Full paths of the .arazor files the project hands to the generator.</summary>
    public IReadOnlyList<string> MarkupFiles { get; }

    public ProjectOptions Options { get; }

    /// <summary>True for a file in the project's folder, or in a folder below it.</summary>
    public bool Contains(string path) => path.Length > Directory.Length && path.StartsWith(Directory, Paths.Start) &&
                                        (System.IO.Path.EndsInDirectorySeparator(Directory) || System.IO.Path.IsPathRooted(path[Directory.Length..]));
}

/// <summary>How a project is found and what it contains. The editor's version asks MSBuild; tests have their own.</summary>
public interface IProjectLoader
{
    /// <summary>The project file a document belongs to (the nearest one above it), or null when there is none.</summary>
    string? FindProject(string documentPath);

    /// <exception cref="OperationCanceledException">The load was cancelled.</exception>
    Task<ProjectLoadResult> LoadAsync(string projectPath, CancellationToken cancellation);
}

public sealed record ProjectLoadResult(ProjectSnapshot? Project, string? Error, string? Warning = null)
{
    public static ProjectLoadResult Failed(string error) => new(null, error);
}

/// <summary>Path comparison that follows the file system: case matters on Linux and does not on macOS and Windows.</summary>
internal static class Paths
{
    public static readonly StringComparer Comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    public static readonly StringComparison Start = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;
}
