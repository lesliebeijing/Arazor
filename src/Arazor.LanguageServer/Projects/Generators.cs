using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Arazor.LanguageServer.Projects;

/// <summary>
/// The source generators of a project other than Arazor's, run the way the build runs them: over the C# of the
/// project, with the additional files it is given and what its analyzer configuration files say. What they make is
/// part of what the project compiles, so it is part of what the C# of .arazor files is checked against: without
/// it, a member that one of them makes would be said to be missing.
///
/// They are loaded into this process, as the build loads them into the compiler's, and they stay loaded (nothing
/// unloads an assembly here): one that is built again while the service runs is the one from before, until the
/// service is started again. One that cannot be loaded, or that fails while it runs, is known by name; then nothing
/// is to be checked, for all that depends on what it makes would be said to be wrong.
/// </summary>
internal sealed class Generators
{
    /// <summary>
    /// Loading is the slow part, and the same generators are in the projects of a solution, and in every loading
    /// of a project. Lazy so that a path is loaded once even when two projects come to it at the same time.
    /// </summary>
    private static readonly ConcurrentDictionary<string, Lazy<(ISourceGenerator[] Generators, string[] Failures)>> Cache = new(Paths.Comparison);

    /// <summary>Loads one assembly at a time, whichever path it is loaded from.</summary>
    private static readonly object Loading = new();

    // Null in a project that has no generator but Arazor's: a driver has to have at least one.
    private GeneratorDriver? _driver;

    private Generators(ISourceGenerator[] generators, ProjectSnapshot project, CSharpParseOptions parseOptions)
    {
        if (generators.Length == 0) return;
        // A driver takes a generator whole, and runs one that is stepwise stepwise all the same: the wrap is what
        // tells it which the generator is.
        var additionalTexts = project.AdditionalFiles.Select(path => (AdditionalText)new FileText(path)).ToImmutableArray();
        _driver = CSharpGeneratorDriver.Create(generators.Select(generator => generator is IIncrementalGenerator bySteps ? bySteps.AsSourceGenerator() : generator),
            additionalTexts, parseOptions, EditorConfigs.Of(project), new GeneratorDriverOptions());
    }

    /// <param name="failure">Why nothing can be checked, when a generator of the project could not be loaded.</param>
    public static Generators Load(ProjectSnapshot project, CSharpParseOptions parseOptions, out string? failure)
    {
        var generators = new List<ISourceGenerator>();
        var failures = new List<string>();
        foreach (var path in project.Analyzers)
        {
            // Arazor's is not run here: the same code runs over the files themselves, where it can be asked about them.
            if (Path.GetFileName(path).StartsWith("Arazor.Generator", StringComparison.OrdinalIgnoreCase)) continue;
            var loaded = Cache.GetOrAdd(path, key => new Lazy<(ISourceGenerator[], string[])>(() => Load(key))).Value;
            // The same generator is in a solution's projects more than once; one of it is enough.
            foreach (var generator in loaded.Generators)
            {
                if (!generators.Contains(generator)) generators.Add(generator);
            }
            failures.AddRange(loaded.Failures);
        }
        failure = failures.Count == 0 ? null : string.Join("；", failures.Distinct());
        return new Generators([.. generators], project, parseOptions);
    }

    /// <summary>The generators the assembly holds (the stepwise ones among them, as what a driver is given), and what kept it from being read as it should be.</summary>
    private static (ISourceGenerator[] Generators, string[] Failures) Load(string path)
    {
        var name = Path.GetFileName(path);
        Assembly assembly;
        try
        {
            // Two paths can hold two builds of a generator with the same identity. The runtime will only have
            // one of them, and loading both at the same time fails the second; one at a time, the second is
            // given the one already there, as it would be if it came a moment later.
            lock (Loading) assembly = Assembly.LoadFrom(path);
        }
        catch (Exception ex) when (ex is IOException or BadImageFormatException or ArgumentException or MemberAccessException)
        {
            return ([], [name + " 加载不了（" + ex.Message + "）"]);
        }
        Type?[] types;
        var failures = new List<string>();
        try
        {
            types = assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            // Some of its types did not load; those that did are still had. Not to be had without the editor's
            // side of Roslyn are the ones that fix code in an IDE (a package puts them in the assembly of its
            // generators), and the build does without them too. Anything else that is lacking is a failure, for
            // a generator may be among what did not load.
            types = ex.Types;
            var lacking = ex.LoaderExceptions.Where(exception => exception != null && !IsEditorSide(exception)).ToArray();
            if (lacking.Length > 0) failures.Add(name + " 里的类型没有全部加载（" + lacking[0]!.Message + "）");
        }
        var generators = new List<ISourceGenerator>();
        foreach (var type in types)
        {
            // As the build finds them: classes, made with no argument given, there for anyone to see.
            if (type == null || !type.IsClass || type.IsAbstract || type.IsGenericTypeDefinition || !(type.IsPublic || type.IsNestedPublic || type.IsNestedAssembly)) continue;
            try
            {
                var steps = typeof(IIncrementalGenerator).IsAssignableFrom(type);
                var all = typeof(ISourceGenerator).IsAssignableFrom(type);
                if (!steps && !all) continue;
                var instance = Activator.CreateInstance(type)!;
                // Of one that is both, the build goes by the newer way.
                if (steps) generators.Add(((IIncrementalGenerator)instance).AsSourceGenerator());
                else generators.Add((ISourceGenerator)instance);
            }
            catch (Exception ex)
            {
                // Whatever its constructor throws, the service goes on; the generator is known by name.
                failures.Add(type.FullName + " 没能创建（" + (ex.InnerException ?? ex).Message + "）");
            }
        }
        return ([.. generators], [.. failures]);
    }

    /// <summary>What kept a type from loading when it is the editor's side of Roslyn, which is not here and need not be: the build has no more of it.</summary>
    private static bool IsEditorSide(Exception exception)
    {
        var file = exception is FileNotFoundException missing ? missing.FileName : (exception as FileLoadException)?.FileName;
        return file != null && file.StartsWith("Microsoft.CodeAnalysis", StringComparison.OrdinalIgnoreCase) &&
               (file.Contains("Workspaces", StringComparison.OrdinalIgnoreCase) || file.Contains("Features", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// What the generators make for the C# of the project. The driver is kept from one round to the next, so that
    /// what did not change is not made again. Throws when a generator fails while it runs (the compiler says so
    /// as a warning of its own, and goes on without what the generator would have made): the caller checks
    /// nothing then, rather than check against less than what the build compiles.
    /// </summary>
    public ImmutableArray<SyntaxTree> Run(Compilation userCompilation, CancellationToken token)
    {
        if (_driver == null) return [];
        _driver = _driver.RunGenerators(userCompilation, token);
        var result = _driver.GetRunResult();
        var failed = result.Diagnostics.Where(diagnostic => diagnostic.Severity is DiagnosticSeverity.Error or DiagnosticSeverity.Warning &&
                                                             (diagnostic.Id == "CS8785" || diagnostic.Id.StartsWith("AD", StringComparison.Ordinal))).ToArray();
        if (failed.Length > 0)
        {
            throw new GeneratorFailure(string.Join("；", failed.Select(diagnostic => diagnostic.GetMessage())),
                string.Join("、", failed.Select(diagnostic => diagnostic.Id).Distinct()));
        }
        return result.GeneratedTrees;
    }

    /// <summary>What a driver says when a generator fails ("CS8785: Generator X failed to generate source..."), by code and in full.</summary>
    public sealed class GeneratorFailure(string message, string codes) : Exception(message)
    {
        public string Codes { get; } = codes;
    }
}

/// <summary>An additional file of the project, read when a generator asks for it, and again when the file changed.</summary>
internal sealed class FileText(string path) : AdditionalText
{
    private SourceText? _text;
    private string _stamp = string.Empty;

    public override string Path { get; } = path;

    public override SourceText? GetText(CancellationToken cancellationToken = default)
    {
        try
        {
            var file = new FileInfo(Path);
            var stamp = file.LastWriteTimeUtc.Ticks.ToString("G") + ":" + file.Length.ToString("G");
            if (_text == null || stamp != _stamp)
            {
                _text = SourceText.From(File.ReadAllText(Path));
                _stamp = stamp;
            }
            return _text;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Gone, or not to be read: nothing, as the build would have nothing.
            return null;
        }
    }
}
