using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;

namespace Arazor.Generator;

/// <summary>
/// One .arazor file as the compiler leaves it: the generated class, or nothing when the file could not be compiled,
/// and everything that was wrong with the source, in the order the build reports it.
/// </summary>
internal sealed class ArzOutput
{
    public ArzOutput(ArzFile file, string? hintName, string? source, IReadOnlyList<ArzDiagnostic> diagnostics,
        IReadOnlyList<ArzFragment>? fragments = null, bool codeBroken = false)
    {
        File = file;
        HintName = hintName;
        Source = source;
        Diagnostics = diagnostics;
        Fragments = fragments ?? Array.Empty<ArzFragment>();
        CodeBroken = codeBroken;
    }

    public ArzFile File { get; }

    /// <summary>Null with <see cref="Source"/> when the file has no generated code (it did not parse, or the generator gave up on it).</summary>
    public string? HintName { get; }

    public string? Source { get; }

    public IReadOnlyList<ArzDiagnostic> Diagnostics { get; }

    /// <summary>
    /// Where in <see cref="Source"/> the C# the user wrote is, with where each piece comes from in the file: what a
    /// compiler says of those characters is said of an exact place in the .arazor file.
    /// </summary>
    public IReadOnlyList<ArzFragment> Fragments { get; }

    /// <summary>
    /// True when the C# inside <c>@code</c> did not read as C#. It is in the generated text as it was written, so the
    /// compiler says what is wrong with it, and it is all that is on the map: the template refers to members that
    /// were not emitted, so what the compiler says of the template is not worth passing on.
    /// </summary>
    public bool CodeBroken { get; }
}

/// <summary>What emitting one .arazor file made.</summary>
internal sealed class ArzEmission
{
    public ArzEmission(string hintName, string source, IReadOnlyList<ArzFragment> fragments, bool codeBroken, IReadOnlyCollection<ArzFile> uses)
    {
        HintName = hintName;
        Source = source;
        Fragments = fragments;
        CodeBroken = codeBroken;
        Uses = uses;
    }

    public string HintName { get; }
    public string Source { get; }
    public IReadOnlyList<ArzFragment> Fragments { get; }
    public bool CodeBroken { get; }

    /// <summary>The files of the components this one has in its markup.</summary>
    public IReadOnlyCollection<ArzFile> Uses { get; }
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
        var emitted = new List<int>();
        var contained = new List<IReadOnlyCollection<ArzFile>>();
        foreach (var emitter in pending)
        {
            token.ThrowIfCancellationRequested();
            var file = emitter.File;
            // What the parser found first, as the build reports it, then what emitting found.
            var diagnostics = file.Diagnostics.ToList();
            ArzEmission emission;
            try
            {
                emission = emitter.Build(binder);
                diagnostics.AddRange(emitter.Diagnostics);
            }
            catch (Exception ex)
            {
                // Type information is best-effort: retry without it so one unexpected type never blocks the build.
                try
                {
                    emission = emitter.Build(null);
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
            outputs.Add(new ArzOutput(file, emission.HintName, emission.Source, diagnostics, emission.Fragments, emission.CodeBroken));
            emitted.Add(outputs.Count - 1);
            contained.Add(emission.Uses);
        }
        Version(outputs, emitted, contained);
        return new ArzCompilation(outputs, binder);
    }

    /// <summary>
    /// Fills in the version of every emitted file: of its own code, and of the versions of the components it has in
    /// its markup. A component that changed is, under hot reload, a new type, and so is because of this every component
    /// that has it in its markup, as far up as it is used: theirs is the new code that builds the new one. What contains
    /// no changed component is written exactly as before, and hot reload leaves it alone.
    /// </summary>
    /// <param name="outputs">Every output; those at <paramref name="emitted"/> are replaced in place.</param>
    /// <param name="emitted">Where in <paramref name="outputs"/> the files that were emitted are.</param>
    /// <param name="contained">For each of those, the files of the components it has in its markup.</param>
    private static void Version(List<ArzOutput> outputs, List<int> emitted, List<IReadOnlyCollection<ArzFile>> contained)
    {
        if (emitted.Count == 0) return;
        var files = new HashSet<ArzFile>(emitted.Select(index => outputs[index].File));
        var uses = new Dictionary<ArzFile, ArzFile[]>();
        var version = new Dictionary<ArzFile, string>();
        for (var i = 0; i < emitted.Count; i++)
        {
            var file = outputs[emitted[i]].File;
            uses[file] = contained[i].Where(files.Contains).OrderBy(used => used.Path, StringComparer.Ordinal).ToArray();
            version[file] = Hash(outputs[emitted[i]].Source!);
        }
        // What each file is given what it contains, until nothing changes any more; at most as many rounds as there are
        // files (components that contain each other never settle, and still come out the same way every build).
        for (var round = 0; round < emitted.Count; round++)
        {
            var next = new Dictionary<ArzFile, string>();
            var settled = true;
            foreach (var entry in uses)
            {
                var text = new StringBuilder(version[entry.Key]);
                foreach (var inner in entry.Value) text.Append('|').Append(version[inner]);
                next[entry.Key] = Hash(text.ToString());
                settled &= next[entry.Key] == version[entry.Key];
            }
            version = next;
            if (settled) break;
        }
        for (var i = 0; i < emitted.Count; i++)
        {
            var output = outputs[emitted[i]];
            outputs[emitted[i]] = new ArzOutput(output.File, output.HintName, output.Source!.Replace(Emitter.VersionPlace, Versioned(version[output.File])),
                output.Diagnostics, output.Fragments, output.CodeBroken);
        }
    }

    /// <summary>The line of the class that says what version it is.</summary>
    private static string Versioned(string version)
        => Emitter.VersionPlace.Substring(0, Emitter.VersionPlace.Length - 2 - Emitter.VersionLength) + version + "\";";

    /// <summary>FNV-1a over the text, as 16 hex digits.</summary>
    private static string Hash(string text)
    {
        ulong hash = 14695981039346656037;
        foreach (var c in text)
        {
            hash ^= c;
            hash *= 1099511628211;
        }
        return hash.ToString("X16", System.Globalization.CultureInfo.InvariantCulture);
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
