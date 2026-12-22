using System;
using System.Collections.Generic;

namespace Arazor.LanguageServer.Projects;

/// <summary>
/// The compiler options that change how a .arazor file is read, and what the C# compiler is to make of its own
/// warnings in the project: the switches the build passes, in the words of its properties.
/// </summary>
public sealed record ProjectOptions(string RootNamespace, string LangVersion, string Nullable, IReadOnlyList<string> Defines)
{
    /// <summary>The warnings the project silences (NoWarn), each code on its own.</summary>
    public IReadOnlyList<string> NoWarn { get; init; } = Array.Empty<string>();

    /// <summary>Warnings the build fails on though the compiler counts them warnings (WarningsAsErrors), each code on its own.</summary>
    public IReadOnlyList<string> WarningsAsErrors { get; init; } = Array.Empty<string>();

    /// <summary>Warnings taken out of <see cref="WarningsAsErrors"/> (WarningsNotAsErrors), each code on its own.</summary>
    public IReadOnlyList<string> WarningsNotAsErrors { get; init; } = Array.Empty<string>();

    /// <summary>True when every warning fails the build (TreatWarningsAsErrors).</summary>
    public bool TreatWarningsAsErrors { get; init; }

    /// <summary>How much the compiler warns (WarningLevel); 4 when the project says nothing.</summary>
    public int WarningLevel { get; init; } = 4;

    /// <summary>True when the build makes an XML documentation file, which has the compiler warn of undocumented public members.</summary>
    public bool DocumentationFile { get; init; }
}

/// <summary>
/// What the build of one project hands to the compiler: the assemblies it references, the C# files it compiles,
/// the .arazor files the generator is given, the other files it is given (the source generators'), the analyzers and
/// source generators that run in it, the analyzer configuration files, and the options in between. As the build sees
/// them, because they come from the build of the project itself (a design-time one).
/// </summary>
public sealed class ProjectSnapshot
{
    public ProjectSnapshot(string path, IReadOnlyList<string> references, IReadOnlyList<string> sources,
        IReadOnlyList<string> markupFiles, ProjectOptions options, IReadOnlyList<string>? analyzers = null,
        IReadOnlyList<string>? additionalFiles = null, IReadOnlyList<string>? editorConfigs = null,
        string? outputAssembly = null, IReadOnlyList<string>? projectReferences = null)
    {
        Path = path;
        References = references;
        Sources = sources;
        MarkupFiles = markupFiles;
        Options = options;
        Analyzers = analyzers ?? Array.Empty<string>();
        AdditionalFiles = additionalFiles ?? Array.Empty<string>();
        EditorConfigFiles = editorConfigs ?? Array.Empty<string>();
        OutputAssembly = outputAssembly;
        ProjectReferences = projectReferences ?? Array.Empty<string>();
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

    /// <summary>Full paths of the analyzers and source generators that run in the build, Arazor's generator among them.</summary>
    public IReadOnlyList<string> Analyzers { get; }

    /// <summary>Full paths of every additional file the build hands the compiler, the .arazor files included.</summary>
    public IReadOnlyList<string> AdditionalFiles { get; }

    /// <summary>Full paths of the .editorconfig files the build hands the compiler: the project's own, and the one the SDK makes in obj with what MSBuild says (build_property.*).</summary>
    public IReadOnlyList<string> EditorConfigFiles { get; }

    /// <summary>Full path of the assembly the build makes of the project, where the build says so: it is what other projects reference.</summary>
    public string? OutputAssembly { get; }

    /// <summary>Full paths of the project files this one references by a ProjectReference, as its build says.</summary>
    public IReadOnlyList<string> ProjectReferences { get; }

    public ProjectOptions Options { get; }

    /// <summary>
    /// The same project with a file of it under a new name: what the editor renaming a file comes to. Nothing else of it
    /// changes — what the project file says is looked at again when that changes.
    /// </summary>
    public ProjectSnapshot Renamed(string oldPath, string newPath)
    {
        string[] Replaced(IReadOnlyList<string> files) => [.. files.Select(file => Paths.Comparison.Equals(file, oldPath) ? newPath : file)];
        return new ProjectSnapshot(Path, References, Replaced(Sources), Replaced(MarkupFiles), Options, Replaced(Analyzers), Replaced(AdditionalFiles), Replaced(EditorConfigFiles), OutputAssembly, ProjectReferences);
    }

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
