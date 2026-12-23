using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Arazor.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// How the generator's whole run — binding every file and emitting it — grows with the number of components in the
/// project. Not run with the ordinary tests: set ARAZOR_BENCH=1 and run this class alone.
/// </summary>
public sealed class GeneratorScaleTests
{
    /// <summary>
    /// A chain of components: each one uses the one before it, so every file is bound against the component before
    /// it and the version of all it contains has to settle. The shape of a real screen made of components.
    /// </summary>
    private static ArzFile[] Chain(int count)
    {
        var files = new ArzFile[count];
        for (var i = 0; i < count; i++)
        {
            var use = i == 0 ? string.Empty : "\n    <C" + (i - 1) + " />";
            var source = "<StackPanel>" + use + "\n    <TextBlock Text=\"@($\\\"Item {Count}\\\")\" />\n    <Button Content=\"Add\" @onClick=\"Increment\" />\n</StackPanel>\n\n@code {\n    [State] public int Count { get; set; }\n    private void Increment() => Count++;\n    [Derived] public bool Has => Count > 0;\n}\n";
            files[i] = ArzFile.Parse("/src/C" + i + ".arazor", source, "Bench");
        }
        return files;
    }

    private static Compilation Compilation(CancellationToken token)
        => CSharpCompilation.Create("ArazorScaleBench",
            new[] { CSharpSyntaxTree.ParseText("// anchor: gives the compilation parse options", GeneratorTests.ParseOptions, cancellationToken: token) },
            GeneratorTests.References(), new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

    [Fact]
    [Trait("Category", "Benchmark")]
    public void Binding_and_emitting_a_large_project_is_measured_when_asked()
    {
        if (Environment.GetEnvironmentVariable("ARAZOR_BENCH") != "1") return;
        var token = TestContext.Current.CancellationToken;
        var compilation = Compilation(token);
        foreach (var count in new[] { 100, 500, 1000 })
        {
            var files = Chain(count);
            var parsed = Stopwatch.StartNew();
            var parsedFiles = files.Select(file => ArzFile.Parse(file.Path, file.Source, file.RootNamespace)).ToArray();
            parsed.Stop();
            var run = ArzCompiler.Run(parsedFiles, compilation, token);
            Assert.Equal(count, run.Outputs.Count);
            Assert.All(run.Outputs, output => Assert.NotNull(output.Source));
            var times = new List<double>();
            for (var round = 0; round < 3; round++)
            {
                var watch = Stopwatch.StartNew();
                ArzCompiler.Run(parsedFiles, compilation, token);
                watch.Stop();
                times.Add(watch.Elapsed.TotalMilliseconds);
            }
            times.Sort();
            TestContext.Current.TestOutputHelper?.WriteLine($"ARAZOR_BENCH components={count} bind_emit_ms={times[1]:F1} parse_ms={parsed.Elapsed.TotalMilliseconds:F1} (median of 3)");
        }
    }
}
