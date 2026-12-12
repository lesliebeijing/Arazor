using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Arazor.Generator;

/// <summary>
/// One .arazor file as the compiler leaves it: the generated class, or nothing when the file could not be compiled,
/// and everything that was wrong with the source, in the order the build reports it.
/// </summary>
internal sealed class ArzOutput
{
    public ArzOutput(ArzFile file, string? hintName, string? source, IReadOnlyList<ArzDiagnostic> diagnostics)
    {
        File = file;
        HintName = hintName;
        Source = source;
        Diagnostics = diagnostics;
    }

    public ArzFile File { get; }

    /// <summary>Null with <see cref="Source"/> when the file has no generated code (it did not parse, or the generator gave up on it).</summary>
    public string? HintName { get; }

    public string? Source { get; }

    public IReadOnlyList<ArzDiagnostic> Diagnostics { get; }
}

/// <summary>All the files of one run, with the binder that resolved them.</summary>
internal sealed class ArzCompilation
{
    internal ArzCompilation(IReadOnlyList<ArzOutput> outputs, ArzBinder? binder)
    {
        Outputs = outputs;
        Binder = binder;
    }

    public IReadOnlyList<ArzOutput> Outputs { get; }

    /// <summary>Null when Arazor / Avalonia are not referenced: everything was emitted from the name tables.</summary>
    public ArzBinder? Binder { get; }
}

/// <summary>
/// The steps of the generator for a whole set of files, without the generator host: parse, class shells, binding,
/// emit. The generator runs them inside Roslyn's pipeline; a language server runs the same code on the same
/// compilation, so the editor reports what the build would.
/// </summary>
internal static class ArzCompiler
{
    public static ArzCompilation Run(IReadOnlyList<ArzFile> files, Compilation compilation, CancellationToken token = default)
    {
        var outputs = new List<ArzOutput>();
        var pending = new List<Emitter>();
        var declarations = new List<ArzDeclaration>();
        foreach (var file in files)
        {
            token.ThrowIfCancellationRequested();
            if (file.IsNone) continue;
            if (file.Document == null)
            {
                outputs.Add(new ArzOutput(file, null, null, file.Diagnostics));
                continue;
            }
            try
            {
                var emitter = new Emitter(file, file.Document);
                declarations.Add(emitter.BuildDeclarations());
                pending.Add(emitter);
            }
            catch (Exception ex)
            {
                outputs.Add(new ArzOutput(file, null, null, With(file.Diagnostics, "Arazor 生成器内部错误: " + ex.Message)));
            }
        }

        var binder = ArzBinder.Create(compilation, declarations);
        foreach (var emitter in pending)
        {
            token.ThrowIfCancellationRequested();
            var file = emitter.File;
            // What the parser found first, as the build reports it, then what emitting found.
            var diagnostics = file.Diagnostics.ToList();
            string hintName;
            string source;
            try
            {
                (hintName, source) = emitter.Build(binder);
                diagnostics.AddRange(emitter.Diagnostics);
            }
            catch (Exception ex)
            {
                // Type information is best-effort: retry without it so one unexpected type never blocks the build.
                try
                {
                    (hintName, source) = emitter.Build(null);
                    diagnostics.AddRange(emitter.Diagnostics);
                }
                catch
                {
                    // Nothing of this file can be compiled. The file is left out, as the build leaves it out.
                    outputs.Add(new ArzOutput(file, null, null, With(file.Diagnostics, "Arazor 生成器内部错误（已回退到无类型模式）: " + ex.Message)));
                    continue;
                }
                With(diagnostics, "Arazor 生成器内部错误（已回退到无类型模式）: " + ex.Message);
            }
            outputs.Add(new ArzOutput(file, hintName, source, diagnostics));
        }
        return new ArzCompilation(outputs, binder);
    }

    /// <summary>An internal error is reported at the top of the file, after what the file already had.</summary>
    private static List<ArzDiagnostic> With(IReadOnlyList<ArzDiagnostic> diagnostics, string message)
    {
        var all = diagnostics.ToList();
        With(all, message);
        return all;
    }

    private static void With(List<ArzDiagnostic> diagnostics, string message) => diagnostics.Add(new ArzDiagnostic("ARZ0999", message, 0));
}
