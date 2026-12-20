using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// Where the layers end. The reactive core and the parser front-end are kept free of the UI framework by building
/// them here on their own, with nothing but what the platform provides: a reference to Avalonia, or to a control
/// type, would not build. The generator names the framework in one file, and that is checked too.
/// </summary>
public sealed class ArchitectureTests
{
    [Fact]
    public void The_reactive_core_builds_on_its_own_with_no_UI_framework()
    {
        // Signals, effects, scopes and scheduling; lists and objects that notify; the attributes; what a row
        // listens to its item with; the base class of a store. The rest of the runtime is the control layer, Avalonia's.
        var runtime = Path.Combine(Root(), "src", "Arazor.Runtime");
        Builds(
            new[] { "Signals.cs", "ReactiveCollections.cs", "Attributes.cs", "ItemListener.cs", "ArazorStore.cs" }.Select(file => Path.Combine(runtime, file)),
            Platform());
    }

    [Fact]
    public void The_parser_front_end_builds_without_binder_emitter_or_UI_framework()
    {
        // Markup and C#, whatever a tag resolves to. It does not even need Roslyn.
        var generator = Path.Combine(Root(), "src", "Arazor.Generator");
        Builds(
            new[] { "Lexer.cs", "ArzParser.cs", "Model.cs", "Code.cs" }.Select(file => Path.Combine(generator, file)),
            Platform());
    }

    [Fact]
    public void The_generator_names_the_UI_framework_in_one_place()
    {
        // What the binder and the emitter assume about the target is in Target.cs: a name of it anywhere else
        // means something was added without going through ArzTarget.
        var generator = Path.Combine(Root(), "src", "Arazor.Generator");
        var elsewhere = new List<string>();
        foreach (var file in Directory.EnumerateFiles(generator, "*.cs", SearchOption.TopDirectoryOnly).OrderBy(file => file, StringComparer.Ordinal))
        {
            if (Path.GetFileName(file) == "Target.cs") continue;

            // Token by token, so that comments and documentation do not count.
            var code = CSharpSyntaxTree.ParseText(File.ReadAllText(file), cancellationToken: TestContext.Current.CancellationToken)
                .GetRoot(TestContext.Current.CancellationToken);
            if (code.DescendantTokens().Any(token => token.Text.Contains("Avalonia", StringComparison.Ordinal)))
                elsewhere.Add(Path.GetFileName(file));
        }

        Assert.True(elsewhere.Count == 0, "Avalonia is named outside Target.cs: " + string.Join(", ", elsewhere));
    }

    private static string Root()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Arazor.slnx"))) return directory.FullName;
        }
        throw new FileNotFoundException("Arazor.slnx", AppContext.BaseDirectory);
    }

    /// <summary>
    /// What the platform offers and nothing else: the assemblies of the shared framework this test runs on, and
    /// none of those beside it (Arazor's own, Avalonia's, the test's).
    /// </summary>
    private static IEnumerable<MetadataReference> Platform()
        => ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(path => path.Contains(Path.DirectorySeparatorChar + "Microsoft.NETCore.App" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .Select(path => MetadataReference.CreateFromFile(path));

    /// <summary>Builds the files as they are in the repository, with the implicit usings of the repository and the given references.</summary>
    private static void Builds(IEnumerable<string> files, IEnumerable<MetadataReference> references)
    {
        var trees = new List<SyntaxTree>
        {
            CSharpSyntaxTree.ParseText("global using System; global using System.Collections.Generic; global using System.IO; global using System.Linq;" +
                                       " global using System.Net.Http; global using System.Threading; global using System.Threading.Tasks;"),
        };
        trees.AddRange(files.Select(file => CSharpSyntaxTree.ParseText(File.ReadAllText(file), path: file)));
        var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary).WithNullableContextOptions(NullableContextOptions.Enable);
        var compilation = CSharpCompilation.Create("Arazor.Boundary", trees, references, options);

        // CS5001: a library has no entry point.
        var errors = compilation.GetDiagnostics()
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error && diagnostic.Id != "CS5001")
            .Select(diagnostic => diagnostic.ToString()).ToList();
        Assert.True(errors.Count == 0, string.Join(Environment.NewLine + Environment.NewLine, errors));
    }
}
