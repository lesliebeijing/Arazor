using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Arazor.Generator;

/// <summary>
/// Compiles every .arazor file into a partial class that builds native Avalonia controls.
/// Pipeline: parse (cached per file) → class shells → semantic binding → emit.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class ArazorGenerator : IIncrementalGenerator
{
    private static readonly Dictionary<string, DiagnosticDescriptor> Descriptors = new Dictionary<string, DiagnosticDescriptor>(StringComparer.Ordinal);

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        // Parsing is cached per file: the model compares by path + source text, so unchanged
        // .arazor files are never re-parsed when the compilation changes.
        var files = context.AdditionalTextsProvider
            .Combine(context.AnalyzerConfigOptionsProvider)
            .Select(static (pair, token) =>
            {
                var (text, options) = pair;
                if (!text.Path.EndsWith(".arazor", StringComparison.OrdinalIgnoreCase)) return ArzFile.None;
                // The SDK exposes MSBuild properties as global editorconfig keys: build_property.RootNamespace
                options.GlobalOptions.TryGetValue("build_property.RootNamespace", out var rootNamespace);
                var source = text.GetText(token)?.ToString() ?? string.Empty;
                return ArzFile.Parse(text.Path, source, rootNamespace);
            });

        // Binding needs the whole set (components reference each other through their parameters)
        // together with the compilation, so attributes are checked against real property types.
        context.RegisterSourceOutput(
            files.Collect().Combine(context.CompilationProvider),
            static (productionContext, pair) => Generate(productionContext, pair.Left, pair.Right));
    }

    private static void Generate(SourceProductionContext context, ImmutableArray<ArzFile> files, Compilation compilation)
    {
        var pending = new List<Emitter>();
        var declarations = new List<ArzDeclaration>();
        foreach (var file in files)
        {
            if (file.IsNone) continue;
            Report(context, file, file.Diagnostics);
            if (file.Document == null) continue;
            try
            {
                var emitter = new Emitter(file, file.Document);
                declarations.Add(emitter.BuildDeclarations());
                pending.Add(emitter);
            }
            catch (Exception ex)
            {
                context.ReportDiagnostic(Diagnostic.Create(Descriptor("ARZ0999"), LocationOf(file, 0), "Arazor 生成器内部错误: " + ex.Message));
            }
        }

        var binder = ArzBinder.Create(compilation, declarations);
        foreach (var emitter in pending)
        {
            try
            {
                Emit(context, emitter, binder);
            }
            catch (Exception ex)
            {
                // Type information is best-effort: retry without it so one unexpected type never blocks the build.
                try { Emit(context, emitter, null); }
                catch { /* reported below */ }
                context.ReportDiagnostic(Diagnostic.Create(
                    Descriptor("ARZ0999"), LocationOf(emitter.File, 0), "Arazor 生成器内部错误（已回退到无类型模式）: " + ex.Message));
            }
        }
    }

    private static void Emit(SourceProductionContext context, Emitter emitter, ArzBinder? binder)
    {
        var file = emitter.File;
        var (hintName, source) = emitter.Build(binder);
        Report(context, file, emitter.Diagnostics);
        context.AddSource(hintName, SourceText.From(source, Encoding.UTF8));
    }

    private static void Report(SourceProductionContext context, ArzFile file, IReadOnlyList<ArzDiagnostic> diagnostics)
    {
        foreach (var diagnostic in diagnostics)
        {
            context.ReportDiagnostic(Diagnostic.Create(Descriptor(diagnostic.Id), LocationOf(file, diagnostic.Offset), diagnostic.Id + ": " + diagnostic.Message));
        }
    }

    private static DiagnosticDescriptor Descriptor(string id)
    {
        lock (Descriptors)
        {
            if (!Descriptors.TryGetValue(id, out var descriptor))
            {
                Descriptors[id] = descriptor = new DiagnosticDescriptor(id, "Arazor", "{0}", "Arazor", DiagnosticSeverity.Error, isEnabledByDefault: true);
            }
            return descriptor;
        }
    }

    private static Location LocationOf(ArzFile file, int offset)
    {
        var source = file.Source ?? string.Empty;
        if (offset < 0 || offset > source.Length) offset = 0;
        var line = 1;
        var column = 0;
        for (var i = 0; i < offset; i++)
        {
            if (source[i] == '\n')
            {
                line++;
                column = 0;
            }
            else column++;
        }
        var end = Math.Min(offset + 1, source.Length);
        return Location.Create(file.Path ?? string.Empty, new TextSpan(offset, Math.Max(1, end - offset)), new LinePositionSpan(new LinePosition(line - 1, column), new LinePosition(line - 1, column + 1)));
    }
}
