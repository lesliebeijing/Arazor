using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Loader;
using System.Text;
using System.Text.RegularExpressions;
using Arazor.LanguageServer.Projects;
using ICSharpCode.Decompiler;
using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.Documentation;
using ICSharpCode.Decompiler.Metadata;
using ICSharpCode.Decompiler.TypeSystem;
using Microsoft.CodeAnalysis;
using FullTypeName = ICSharpCode.Decompiler.TypeSystem.FullTypeName;
using TopLevelTypeName = ICSharpCode.Decompiler.TypeSystem.TopLevelTypeName;
// The decompiler has types of the names the compiler has too; these are the compiler's.
using ISymbol = Microsoft.CodeAnalysis.ISymbol;
using Accessibility = Microsoft.CodeAnalysis.Accessibility;
using TypeKind = Microsoft.CodeAnalysis.TypeKind;

namespace Arazor.LanguageServer;

/// <summary>
/// What is declared in a referenced assembly — Avalonia's, .NET's, another project's — for the editor to show. There is
/// no file to go to, so the server provides one: the source read back out of the assembly with the engine of ILSpy
/// (<c>ICSharpCode.Decompiler</c>). It is what the assembly says, decompiled, and not the source it was written from.
///
/// It is read from the assembly as it runs ("lib", the shared framework) rather than from the one the compiler was
/// given ("ref"), which has the signatures and no code in them. Each type is read once and kept.
/// </summary>
internal static class Metadata
{
    /// <summary>The scheme of the documents the server provides. The editor's extension answers for it.</summary>
    public const string Scheme = "arazor-metadata";

    private static readonly object Gate = new();
    private static readonly Dictionary<string, UniversalAssemblyResolver> Resolvers = new(Paths.Comparison);
    private static readonly Dictionary<string, CSharpDecompiler> Engines = new(Paths.Comparison);
    private static readonly Dictionary<string, string> Sources = new(Paths.Comparison);
    private static readonly DecompilerSettings Settings = new() { ShowXmlDocumentation = true };

    /// <summary>A line for the log, from here where there is no session to say it to.</summary>
    internal static Action<string>? Trace { get; set; }

    // --- the documents ---

    /// <summary>
    /// The document a symbol of a referenced assembly is declared in, and the characters of its name in it. Null when the
    /// assembly cannot be found or read: nothing is said then, as for anything declared where the editor cannot go.
    /// </summary>
    public static DefinitionPlace? Place(Compilation compilation, string project, ISymbol symbol)
    {
        var original = symbol.OriginalDefinition;
        if (DeclaredIn(original) is not { } declared || declared.ContainingAssembly is not { } assembly) return null;
        if (Assembly(compilation, assembly.Name) is not { } file) return null;
        var id = original.GetDocumentationCommentId();
        if (id == null) return null;
        lock (Gate)
        {
            try
            {
                var directories = Directories(compilation);
                var engine = Engine(file, file, directories);
                var type = Name(declared);
                // A type of the framework is named by an assembly and made by another: it is forwarded on. Follow.
                var module = engine.TypeSystem.FindType(type).GetDefinition()?.ParentModule?.MetadataFile;
                if (module != null && !Paths.Comparison.Equals(module.FileName, file)) engine = Engine(module.FileName!, file, directories);
                var text = Source(engine, type);
                // What a constructor declares is named as its type is.
                var name = original is INamedTypeSymbol named ? named.Name : original is IMethodSymbol { MethodKind: MethodKind.Constructor } ? declared.Name : original.Name;
                var at = original is INamedTypeSymbol ? TypeAt(text, name) : MemberAt(engine, type, id, text, file, directories, name, original is IMethodSymbol);
                var line = at?.Number ?? 0;
                var column = at?.Column ?? 0;
                return new DefinitionPlace(Address(type.ReflectionName, Chain(declared), assembly, file, project),
                    new TextRange(new TextPosition(line, column), new TextPosition(line, column + name.Length)));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // What cannot be read is not shown; the editor says it found nothing.
                Trace?.Invoke("Reading " + original.ToDisplayString() + " out of " + Path.GetFileName(file) + " failed: " + ex.Message);
                return null;
            }
        }
    }

    /// <summary>
    /// The address of the document a namespace is listed in (<see cref="List"/>), at its first line. Shown as
    /// "System [namespace].cs".
    /// </summary>
    public static DefinitionPlace Listing(string ns, string project)
        => new(Scheme + "://namespace/" + Uri.EscapeDataString((ns.Length > 0 ? ns : "global") + " [namespace]") + ".cs?namespace=" + Uri.EscapeDataString(ns) + "&project=" + Uri.EscapeDataString(project),
            new TextRange(new TextPosition(0, 0), new TextPosition(0, 0)));

    /// <summary>
    /// The text of a provided document, by its address (<see cref="Place"/>, <see cref="Listing"/>). The address says all
    /// it takes to make the document again, so that it is there after the service was started anew; what a namespace
    /// holds is said by the compilation of the project, when it is loaded. Null where the address is not one of this
    /// server's.
    /// </summary>
    public static string? Text(string address, MarkupSnapshot? markup)
    {
        var assembly = Value(address, "assembly");
        var type = Value(address, "type");
        var ns = Value(address, "namespace");
        if (assembly != null && type != null)
        {
            lock (Gate)
            {
                try
                {
                    var file = Implementation(assembly) ?? assembly;
                    var directories = markup?.Compiled is { } compilation ? Directories(compilation) : [];
                    var engine = Engine(file, file, directories);
                    var name = new FullTypeName(type);
                    var module = engine.TypeSystem.FindType(name).GetDefinition()?.ParentModule?.MetadataFile;
                    if (module != null && !Paths.Comparison.Equals(module.FileName, file)) engine = Engine(module.FileName!, file, directories);
                    return Source(engine, name);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    return "// Arazor：这个类型读不出来（" + ex.GetType().Name + "：" + ex.Message + "）。";
                }
            }
        }
        if (ns == null) return null;
        if (markup?.Compiled is not { } compiled)
        {
            var project = Value(address, "project");
            return "// 命名空间 " + ns + Environment.NewLine + "// Arazor：工程 " + (project ?? "") + " 还没有加载，列不出这个命名空间里的类型。";
        }
        INamespaceSymbol? current = compiled.GlobalNamespace;
        foreach (var part in ns.Split('.', StringSplitOptions.RemoveEmptyEntries)) current = current?.GetNamespaceMembers().FirstOrDefault(member => member.Name == part);
        return current == null ? null : List(compiled, current);
    }

    /// <summary>
    /// What a namespace holds, as a document to read: the types declared in it, by what declares them. It is a listing
    /// and not source; it is for seeing what a <c>@using</c> brings in reach.
    /// </summary>
    private static string List(Compilation compilation, INamespaceSymbol ns)
    {
        var text = new StringBuilder();
        void Say(string line) => text.Append("    ").AppendLine(line);
        text.Append("namespace ").Append(ns.IsGlobalNamespace ? "global" : ns.ToDisplayString()).AppendLine();
        text.AppendLine("{");
        Say("// 命名空间 " + (ns.IsGlobalNamespace ? "（全局）" : ns.ToDisplayString()) + "。只读：这是 Arazor 列出来的，不是哪个文件里的源码。");

        // What the namespace holds, everywhere: a namespace is one thing over every assembly that says something in it.
        var own = new List<INamedTypeSymbol>();
        var groups = new SortedDictionary<string, List<INamedTypeSymbol>>(StringComparer.OrdinalIgnoreCase);
        foreach (var type in ns.GetTypeMembers().OrderBy(type => type.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (type.Locations.Any(location => location.SourceTree != null)) own.Add(type);
            // What is private in an assembly is not there to be written in a @using.
            else if (type.DeclaredAccessibility == Accessibility.Public && groups.TryGetValue(type.ContainingAssembly.Name, out var types)) types.Add(type);
            else if (type.DeclaredAccessibility == Accessibility.Public) groups[type.ContainingAssembly.Name] = [type];
        }
        if (own.Count > 0)
        {
            text.AppendLine();
            Say("// 工程里声明的");
            foreach (var type in own) Say(Declared(type) + "   // " + FileOf(type));
        }
        foreach (var (assembly, types) in groups)
        {
            text.AppendLine();
            Say("// 来自 " + assembly);
            foreach (var type in types) Say(Declared(type));
        }
        text.AppendLine("}");
        return text.ToString();
    }

    private static string FileOf(INamedTypeSymbol type)
        => type.Locations.Length > 0 && type.Locations[0].SourceTree != null ? Path.GetFileName(type.Locations[0].SourceTree!.FilePath) : "?";

    private static string Declared(INamedTypeSymbol type)
    {
        var words = new List<string>();
        var access = type.DeclaredAccessibility switch
        {
            Accessibility.Public => "public",
            Accessibility.Internal => "internal",
            Accessibility.Protected => "protected",
            Accessibility.ProtectedOrInternal => "protected internal",
            Accessibility.ProtectedAndInternal => "private protected",
            Accessibility.Private => "private",
            _ => string.Empty,
        };
        if (access.Length > 0) words.Add(access);
        // A class can be static, abstract or sealed; an interface is abstract and a struct sealed by what they are.
        var kind = type.TypeKind switch
        {
            TypeKind.Struct => "struct",
            TypeKind.Interface => "interface",
            TypeKind.Enum => "enum",
            TypeKind.Delegate => "delegate",
            _ => "class",
        };
        if (kind == "class" && type.IsAbstract && type.IsSealed) words.Add("static");
        else if (kind == "class")
        {
            if (type.IsAbstract) words.Add("abstract");
            if (type.IsSealed) words.Add("sealed");
        }
        if (type.IsReadOnly && kind == "struct") words.Add("readonly");
        words.Add(kind);
        words.Add(type.Name + (type.TypeParameters.Length > 0 ? "<" + string.Join(", ", type.TypeParameters.Select(parameter => parameter.Name)) + ">" : string.Empty));
        return string.Join(" ", words) + " { }";
    }

    // --- addresses ---

    // The editor shows the last of an address's path as the document's name, and by that says what language the document
    // is in. So they all end the one way: a name, a space, something in brackets, ".cs" — the shape the extension declares
    // its own language for, in its manifest. Ending in ".cs" and nothing more, they would be taken for C# files, which
    // the C# extension takes an interest in; and a language an extension changes is changed back from the name by the
    // editor as soon as it makes the document anew.

    /// <summary>
    /// The address of the document a type is shown in: the type by the name it is read by, the assembly as it runs, and the
    /// project, whose references say where to look for what the assembly refers to. What the editor shows of it is the last
    /// part of the path: "Button [Avalonia.Controls].cs".
    /// </summary>
    private static string Address(string type, List<INamedTypeSymbol> chain, IAssemblySymbol assembly, string implementation, string project)
    {
        var top = chain[0];
        var ns = top.ContainingNamespace.IsGlobalNamespace ? assembly.Name : top.ContainingNamespace.ToDisplayString();
        return Scheme + "://" + Uri.EscapeDataString(assembly.Name) + "/" + Uri.EscapeDataString(string.Join(".", chain.Select(type => type.Name)) + " [" + ns + "]") + ".cs?type=" + Uri.EscapeDataString(type)
               + "&assembly=" + Uri.EscapeDataString(implementation) + "&project=" + Uri.EscapeDataString(project);
    }

    /// <summary>
    /// What an address says of a name in its part after the "?". As it was made, or as an editor gives it back — with
    /// what is in that part still encoded, as one piece. Null when it does not say the name.
    /// </summary>
    public static string? Value(string address, string name)
    {
        var query = address.IndexOf('?');
        if (query < 0) return null;
        var part = address[(query + 1)..];
        if (!part.Contains('=') && part.Contains('%')) part = Uri.UnescapeDataString(part);
        foreach (var pair in part.Split('&'))
        {
            var equals = pair.IndexOf('=');
            if (equals > 0 && Uri.UnescapeDataString(pair[..equals]) == name) return Uri.UnescapeDataString(pair[(equals + 1)..]);
        }
        return null;
    }

    // --- reading the assemblies ---

    private static INamedTypeSymbol? DeclaredIn(ISymbol symbol) => symbol as INamedTypeSymbol ?? symbol.ContainingType;

    /// <summary>The type and the ones it is declared in, the outermost first.</summary>
    private static List<INamedTypeSymbol> Chain(INamedTypeSymbol declared)
    {
        var chain = new List<INamedTypeSymbol>();
        for (var type = declared; type != null; type = type.ContainingType) chain.Add(type);
        chain.Reverse();
        return chain;
    }

    /// <summary>The name the decompiler reads a type by: "Avalonia.Controls.Button", a nested one by its declaring type's too.</summary>
    private static FullTypeName Name(INamedTypeSymbol declared)
    {
        var chain = Chain(declared);
        var top = chain[0];
        var ns = top.ContainingNamespace.IsGlobalNamespace ? string.Empty : top.ContainingNamespace.ToDisplayString();
        var full = new FullTypeName(new TopLevelTypeName(ns, top.Name, top.TypeParameters.Length));
        foreach (var type in chain.Skip(1)) full = full.NestedType(type.Name, type.TypeParameters.Length);
        return full;
    }

    private static CSharpDecompiler Engine(string module, string start, IReadOnlyList<string> directories)
    {
        if (Engines.TryGetValue(module, out var engine)) return engine;
        if (!Resolvers.TryGetValue(start, out var resolver))
        {
            resolver = new UniversalAssemblyResolver(start, false, null);
            foreach (var directory in directories) resolver.AddSearchDirectory(directory);
            Resolvers[start] = resolver;
        }
        Engines[module] = engine = new CSharpDecompiler(module, resolver, Settings);
        return engine;
    }

    private static string Source(CSharpDecompiler engine, FullTypeName type)
    {
        var key = engine.TypeSystem.MainModule.MetadataFile?.FileName + "\n" + type;
        if (Sources.TryGetValue(key, out var text)) return text;
        // What is kept is what was looked at lately: a service that runs all day does not keep all of .NET in it.
        if (Sources.Count >= 200) Sources.Clear();
        Sources[key] = text = engine.DecompileTypeAsString(type);
        return text;
    }

    /// <summary>
    /// Where what the assemblies the compiler was given refer to can be: a decompiler is not told by the project what
    /// is referenced, so it is told here.
    /// </summary>
    private static List<string> Directories(Compilation compilation)
        => compilation.ExternalReferences.OfType<PortableExecutableReference>().Select(reference => reference.FilePath).Where(path => path != null)
            .Select(path => Implementation(path!)).OfType<string>().Select(Path.GetDirectoryName).OfType<string>()
            .Distinct(Paths.Comparison).ToList();

    /// <summary>The file of an assembly the project references, as it is to read: null where the reference is not in a file.</summary>
    private static string? Assembly(Compilation compilation, string name)
        => compilation.ExternalReferences.OfType<PortableExecutableReference>().Select(reference => reference.FilePath)
            .Where(path => path != null && string.Equals(Path.GetFileName(path), name + ".dll", StringComparison.OrdinalIgnoreCase))
            .Select(path => Implementation(path!)).OfType<string>().FirstOrDefault();

    /// <summary>
    /// The assembly as it runs, for the one the compiler was given. A package has both: "ref" is what the compiler reads,
    /// with the signatures and no code in them, and "lib" is what runs. What another project built is in its "bin", beside
    /// the "ref" of it the compiler reads. The framework's pack says what the compiler reads; what runs is in the runtime
    /// that is installed, the one of the same version if it is there, else the newest of the same major version.
    /// </summary>
    internal static string? Implementation(string reference)
    {
        var separator = Path.DirectorySeparatorChar;
        var file = Path.GetFileName(reference);
        var directory = Path.GetDirectoryName(reference) ?? string.Empty;
        var at = reference.LastIndexOf(separator + "ref" + separator, StringComparison.Ordinal);
        if (at >= 0)
        {
            var lib = reference[..at] + separator + "lib" + separator + reference[(at + 5)..];
            if (File.Exists(lib)) return lib;
        }
        // What another project was built into: "obj/Debug/net10.0/refint/X.dll" was made into "bin/Debug/net10.0/X.dll".
        var intermediate = directory.IndexOf(separator + "obj" + separator, StringComparison.Ordinal);
        if (intermediate >= 0 && directory.EndsWith(separator + "refint", StringComparison.Ordinal))
        {
            var built = directory[..intermediate] + separator + "bin" + separator + directory[(intermediate + 5)..^"refint".Length];
            if (File.Exists(Path.Combine(built, file))) return Path.Combine(built, file);
        }
        var packs = reference.IndexOf(separator + "packs" + separator, StringComparison.Ordinal);
        if (packs >= 0)
        {
            // After "packs": the pack, its version, "ref", the framework, the file.
            var parts = reference[(packs + 7)..].Split(separator);
            if (parts.Length >= 5 && parts[2] == "ref" && parts[0].EndsWith(".Ref", StringComparison.Ordinal))
            {
                var major = parts[1].Split('.')[0] + ".";
                var shared = reference[..packs] + separator + "shared" + separator + parts[0][..^".Ref".Length] + separator;
                if (Directory.Exists(shared))
                {
                    foreach (var candidate in Directory.GetDirectories(shared)
                                 .Where(path => Path.GetFileName(path).StartsWith(major, StringComparison.Ordinal))
                                 .OrderByDescending(path => Version.TryParse(Path.GetFileName(path), out var version) ? version : new Version(0, 0)))
                    {
                        if (File.Exists(Path.Combine(candidate, file))) return Path.Combine(candidate, file);
                    }
                }
            }
        }
        // Nothing else is there: what the compiler reads is still the signatures of it.
        return File.Exists(reference) ? reference : null;
    }

    // --- where in the document it is ---

    private static readonly Regex TypeDeclaration = new Regex(
        @"^(\[[^\]]*\]\s*)*((?:(?:public|internal|private|protected|static|abstract|sealed|partial|new|unsafe|ref|readonly)\s+)*)(?:record struct|record class|record|class|struct|interface|enum|delegate\s+[\w.<>\[\], ?]+)\s+(?<name>[\w.]+)",
        RegexOptions.Compiled);

    /// <summary>Where a type's name is in its document: the line it is declared on, and the column its name is at.</summary>
    private static (int Number, int Column)? TypeAt(string text, string name)
    {
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].TrimStart();
            var match = TypeDeclaration.Match(line);
            if (!match.Success) continue;
            // A nested type is written with the ones it is in: "class Button.SizeChangedEventArgs".
            var written = match.Groups["name"];
            if (written.Value.Split('.')[^1] != name) continue;
            return (i, line.Length - lines[i].Length + written.Index + written.Value.Length - name.Length);
        }
        return null;
    }

    /// <summary>
    /// Where a member's name is in its type's document. The member is read on its own, which the decompiler writes as it
    /// writes it inside the type — without the indentation, and with the "using" lines of the whole document in front:
    /// where those lines are in the type's is where the member is.
    /// </summary>
    private static (int Number, int Column)? MemberAt(CSharpDecompiler engine, FullTypeName type, string id, string text, string start, IReadOnlyList<string> directories, string name, bool method)
    {
        var modules = new List<MetadataFile> { engine.TypeSystem.MainModule.MetadataFile };
        modules.AddRange(engine.TypeSystem.ReferenceClosure);
        var (module, handle) = IdStringProvider.FindEntity(id, modules);
        if (module == null) return null;
        var owner = module.FileName != null && !Paths.Comparison.Equals(module.FileName, start) ? Engine(module.FileName, start, directories) : engine;
        var lines = text.Split('\n');
        var alone = owner.DecompileAsString([handle]).Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0)
            .SkipWhile(line => line.StartsWith("using ", StringComparison.Ordinal)).ToArray();
        for (var i = 0; i + alone.Length <= lines.Length; i++)
        {
            var same = true;
            for (var j = 0; same && j < alone.Length; j++) same = lines[i + j].Trim() == alone[j];
            if (!same) continue;
            // What the decompiler writes in front of the declaration — what it says of the member, its attributes — is not
            // where the name is: that is on the first line that is the declaration's.
            for (var k = i; k < i + alone.Length; k++)
            {
                var trimmed = lines[k].Trim();
                if (trimmed.StartsWith("//", StringComparison.Ordinal) || trimmed.StartsWith("[", StringComparison.Ordinal)) continue;
                // A method's name is the one its parameter list follows; anything else's is the last one on the line, after its type.
                var found = method ? Regex.Match(lines[k], @"(?<![\w.])" + Regex.Escape(name) + @"(?:<[^>]*>)?\s*\(") : Regex.Match(lines[k], @"(?<![\w.])" + Regex.Escape(name) + @"(?![\w])");
                while (!method && found.Success && found.NextMatch() is { Success: true } next) found = next;
                return (k, found.Success ? found.Index : 0);
            }
            return (i, 0);
        }
        return null;
    }
}
