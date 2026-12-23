using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Arazor.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// The code the documentation shows, read here as a reader would type it in. Every razor block of the README, the
/// getting-started guides and the docs-site pages is made a whole file the way a reader would (a part of a view goes into a StackPanel, a part of
/// a component's code under a root element; the components the guide has the reader write are stubs here) and is taken
/// by the generator and by the C# compiler: what is wrong with it fails here, not in the reader's editor. The C# blocks
/// have to parse and the XML ones to be well formed; the two getting-started guides have to show the same code.
/// </summary>
public sealed class DocumentationTests
{
    // Everything the repository publishes as documentation: the README, the two guides, and every page of the VitePress
    // site (its README is how to build the site, not a page; node_modules is not part of what is written).
    private static readonly string[] Documents =
        ["README.md", "getting_started.md", "getting_started.en.md", .. DocsSite()];

    private static string[] DocsSite()
    {
        var root = Root();
        return Directory.EnumerateFiles(Path.Combine(root, "docs-site"), "*.md", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/'))
            .Where(path => path != "docs-site/README.md" && !path.Split('/').Contains("node_modules"))
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToArray();
    }

    // The components the getting-started guides have the reader write, with what the blocks of the guides use of them.
    private static readonly (string Path, string Source)[] GuideStubs =
    [
        ("Hello/Components/GreetingCard.arazor", "@namespace Hello.Components\n\n<StackPanel />\n\n@code {\n    [Param] public string Title { get; set; } = \"\";\n    [Param] public int Count { get; set; }\n}\n"),
        ("Hello/Components/Card.arazor", "@namespace Hello.Components\n\n<StackPanel>\n    <ContentControl Content=\"@Header\" />\n</StackPanel>\n\n@code {\n    [Param] public Func<Control>? Header { get; set; }\n    [Param] public Func<Control>? ChildContent { get; set; }\n}\n"),
        ("Hello/Components/Echo.arazor", "@namespace Hello.Components\n\n<StackPanel />\n\n@code {\n    [Param] public Action<string>? OnSend { get; set; }\n}\n"),
        ("Hello/Components/TemplateList.arazor", "@namespace Hello.Components\n\n<StackPanel />\n\n@code {\n    [Param] public ReactiveList<TodoItem> Items { get; set; } = new();\n    [Param] public Template<TodoItem>? Row { get; set; }\n}\n"),
        ("Hello/Components/NameBox.arazor", "@namespace Hello.Components\n\n<StackPanel />\n\n@code {\n    [Param] public string? Value { get; set; }\n    [Param] public Action<string?>? ValueChanged { get; set; }\n}\n"),
    // A XAML control of the reader's application, for the block that shows a XAML type used from .arazor.
        ("Hello/XamlControls/XamlBanner.cs", "namespace YourApp.XamlControls { public class XamlBanner : Avalonia.Controls.UserControl { } }"),
    ];

    // The components the README uses in blocks that are about something else.
    private static readonly (string Path, string Source)[] ReadmeStubs =
    [
        // A base class and interfaces written by hand, for the blocks that show a file inheriting the one and implementing the other.
        ("Hello/PageBase.cs", "public abstract class PageBase : Arazor.Runtime.ArazorComponent { }\npublic abstract class TitledPage : Arazor.Runtime.ArazorComponent { public readonly Arazor.Runtime.Signal<string> Title = new(\"标题\", \"TitledPage.Title\"); }\npublic interface ILabeled { string Label { get; } }\npublic interface IReloadable { }\n"),
        ("SettingsPage.arazor", "<StackPanel />\n"),
        ("OverviewPage.arazor", "<StackPanel />\n"),
        ("DetailPage.arazor", "<StackPanel />\n\n@code {\n    [Param] public int Lines { get; set; }\n}\n"),
        ("TodoApp.arazor", "<StackPanel />\n"),
        ("ConfirmDialog.arazor", "<StackPanel />\n\n@code {\n    [Param] public string Title { get; set; } = \"\";\n    [Param] public string Message { get; set; } = \"\";\n    [Param] public string ConfirmText { get; set; } = \"\";\n    [Param] public Action? OnConfirm { get; set; }\n    [Param] public Action? OnCancel { get; set; }\n}\n"),
        ("Card.arazor", "<StackPanel>\n    <ContentControl Content=\"@Header\" />\n    <ContentControl Content=\"@ChildContent\" />\n</StackPanel>\n\n@code {\n    [Param] public Func<Control>? Header { get; set; }\n    [Param] public Func<Control>? ChildContent { get; set; }\n}\n"),
        ("Echo.arazor", "<StackPanel />\n\n@code {\n    [Param] public Action<string>? OnSend { get; set; }\n}\n"),
        // The components the blocks on template parameters, generic components and binding on a component are about: what the blocks say of them.
        ("TemplateList.arazor", "<StackPanel />\n\n@code {\n    [Param] public System.Collections.Generic.IList<TodoItem>? Items { get; set; }\n    [Param] public Template<TodoItem>? Row { get; set; }\n    [Param] public TodoItem? Selected { get; set; }\n}\n"),
        ("Cell.arazor", "@typeparam T\n\n<StackPanel />\n\n@code {\n    [Param] public T? Value { get; set; }\n}\n"),
        ("NameBox.arazor", "<StackPanel />\n\n@code {\n    [Param] public string? Value { get; set; }\n    [Param] public Action<string?>? ValueChanged { get; set; }\n}\n"),
        // Types a block hands down or takes in, of the reader's application.
        ("AppStore.cs", "public class AppStore { }\npublic class Theme { }\n"),
    ];

    // The store of the README, for the block that shows a view reading it.
    private const string ReadmeStore = "Stores/TodoStore.arazor";

    private static string Root()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "Arazor.slnx"))) return directory.FullName;
        throw new FileNotFoundException("Arazor.slnx", AppContext.BaseDirectory);
    }

    /// <summary>A fenced block of a Markdown file: its number among the blocks of the file, its language, the line it starts at and its text.</summary>
    internal sealed record Block(string Document, int Number, string Language, int Line, string Text);

    internal static IEnumerable<Block> Blocks(string document)
    {
        var lines = File.ReadAllLines(Path.Combine(Root(), document));
        var number = 0;
        for (var i = 0; i < lines.Length; i++)
        {
            var fence = Regex.Match(lines[i], "^( *)```(\\w*)\\s*$");
            if (!fence.Success) continue;
            var indent = fence.Groups[1].Value;
            var end = i + 1;
            while (end < lines.Length && lines[end].TrimEnd() != indent + "```") end++;
            var text = string.Join("\n", lines.Skip(i + 1).Take(end - i - 1).Select(line => line.StartsWith(indent) ? line[indent.Length..] : line));
            yield return new Block(document, number++, fence.Groups[2].Value, i + 2, text);
            i = end;
        }
    }

    public static IEnumerable<object[]> Of(string language)
        => Documents.SelectMany(Blocks).Where(block => block.Language == language).Select(block => new object[] { block.Document, block.Number, block.Line, block.Text });

    public static IEnumerable<object[]> RazorBlocks() => Of("razor");

    public static IEnumerable<object[]> CSharpBlocks() => Of("csharp");

    public static IEnumerable<object[]> XmlBlocks() => Of("xml");

    [Theory]
    [MemberData(nameof(RazorBlocks))]
    public void Every_razor_block_is_taken_by_the_generator_and_the_compiler(string document, int number, int line, string block)
    {
        var files = new List<ArzFile>();
        var guides = document is "getting_started.md" or "getting_started.en.md";
        var stubs = guides ? GuideStubs : ReadmeStubs;
        var extra = new List<SyntaxTree>();
        var said = new List<string>();
        var shown = Whole(block).Select((whole, part) => ArzFile.Parse($"/docs/Block{part}.arazor", whole, "Docs")).ToList();
        files.AddRange(shown);
        foreach (var (path, source) in stubs)
        {
            if (path.EndsWith(".cs")) extra.Add(CSharpSyntaxTree.ParseText(source, GeneratorTests.ParseOptions, path: path, cancellationToken: TestContext.Current.CancellationToken));
            else if (!shown.Any(file => file.Source == source)) files.Add(ArzFile.Parse("/docs/" + path, source, "Docs"));
        }
        if (document == "README.md" || document.StartsWith("docs-site/reference/", StringComparison.Ordinal))
        {
            // The store the README (now docs-site/reference) shows a view reading.
            // Found by how it starts, not by its number: a block written above it must not make this the wrong one.
            var store = Documents.SelectMany(Blocks).First(item => item.Text.StartsWith("@* " + ReadmeStore + " *@", StringComparison.Ordinal)).Text;
            if (!shown.Any(file => file.Source == store)) files.Add(ArzFile.Parse("/docs/" + ReadmeStore, store, "Docs"));
        }

        // What a project of the reader's is: the framework, Avalonia, and the usings the SDK adds to every file.
        var token = TestContext.Current.CancellationToken;
        var compilation = CSharpCompilation.Create("ArazorDocumentation",
            new[] { CSharpSyntaxTree.ParseText("// anchor: gives the compilation parse options", GeneratorTests.ParseOptions, cancellationToken: token), CSharpSyntaxTree.ParseText(ImplicitUsings, cancellationToken: token) }.Concat(extra),
            GeneratorTests.References(), new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var run = ArzCompiler.Run(files, compilation, token);
        said.AddRange(run.Outputs.SelectMany(output => output.Diagnostics).Select(diagnostic => $"{diagnostic.Id}: {diagnostic.Message}"));

        // The C# the generator wrote, compiled: a type used where another is wanted, a method of the wrong shape. What the
        // excerpt leaves out is not known here — a name it does not define is the reader's to define.
        var built = compilation.AddSyntaxTrees(run.Outputs.Where(output => output.Source != null)
            .Select(output => CSharpSyntaxTree.ParseText(output.Source!, cancellationToken: token, path: output.File.Path)));
        said.AddRange(built.GetDiagnostics(token)
            .Where(error => error.Severity == DiagnosticSeverity.Error && !LeftToTheReader.Contains(error.Id))
            .Select(error => $"C# {error.Id} at {error.Location.GetLineSpan().Path}:{error.Location.GetLineSpan().StartLinePosition.Line + 1}: {error.GetMessage()}"));

        Assert.True(said.Count == 0, Where(document, number, line) + Environment.NewLine + string.Join(Environment.NewLine, said));
    }

    // The usings the SDK adds to every C# file of a project with implicit usings on, as every project made from the
    // template has.
    private const string ImplicitUsings =
        "global using System; global using System.Collections.Generic; global using System.IO; global using System.Linq; global using System.Net.Http; global using System.Threading; global using System.Threading.Tasks;";

    // What a name that is not defined in the excerpt is said with.
    private static readonly string[] LeftToTheReader = ["CS0103", "CS0117", "CS0246", "CS1061", "CS0234", "CS1955", "CS0305", "CS0304", "CS0411"];

    /// <summary>
    /// What a reader makes of a block: its parts as whole files. A block may show several files one after the other,
    /// each with its own <c>@code</c>; a part of a view, which goes into a StackPanel; or a part of a component's code,
    /// which goes under a root element — a reader writing what the document describes has those around it.
    /// </summary>
    internal static IEnumerable<string> Whole(string block)
    {
        foreach (var piece in Pieces(block))
        {
            var text = piece.TrimEnd();
            // Taken as it stands, it stands — as a view, or as the store a file of code alone is.
            var said = SaidOf(text);
            if (said.Length == 0) yield return text;
            // Several roots or none: the markup goes into a StackPanel. Code that only a component can hold ([Provide],
            // [Shortcut]…): the piece is a component's code, and gets a root.
            else if (said.Any(message => message.StartsWith("ARZ0003")) || said.Any(message => message.StartsWith("ARZ0004"))) yield return Rooted(text);
            else yield return text;
        }
    }

    private static string[] SaidOf(string text)
        => ArzCompiler.Run(new[] { ArzFile.Parse("/docs/Block.arazor", text, "Docs") }, Bare()).Outputs.Single().Diagnostics
            .Select(diagnostic => diagnostic.Id + ": " + diagnostic.Message).ToArray();

    private static CSharpCompilation Bare()
        => CSharpCompilation.Create("ArazorDocumentationPart",
            new[] { CSharpSyntaxTree.ParseText("// anchor: gives the compilation parse options", GeneratorTests.ParseOptions) }, GeneratorTests.References());

    // A new file starts where a @code or a @style begins and the piece has one already; the comment written above it goes with it.
    internal static IEnumerable<string> Pieces(string block)
    {
        var lines = block.Split('\n');
        var starts = new List<int> { 0 };
        var seen = false;
        for (var i = 0; i < lines.Length; i++)
        {
            if (!Regex.IsMatch(lines[i], "^@(code|style)\\s*\\{")) continue;
            if (seen)
            {
                var cut = i;
                while (cut > 0 && (lines[cut - 1].Trim().Length == 0 || lines[cut - 1].TrimStart().StartsWith("@*"))) cut--;
                starts.Add(cut);
            }
            seen = true;
        }
        starts.Add(lines.Length);
        for (var i = 0; i + 1 < starts.Count; i++) yield return string.Join("\n", lines.Skip(starts[i]).Take(starts[i + 1] - starts[i]));
    }

    // What markup the piece has goes into a StackPanel, the directives and the comment above it staying outside; a
    // piece that is a component's code alone gets the smallest root there is.
    private static string Rooted(string text)
    {
        var lines = text.Split('\n');
        var block = Array.FindIndex(lines, line => Regex.IsMatch(line, "^@(code|style)\\s*\\{"));
        if (block < 0) block = lines.Length;
        var markup = new List<int>();
        for (var i = 0; i < block; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0 || line.StartsWith("@using ") || line.StartsWith("@namespace ") || line.StartsWith("@accessibility ") || line.StartsWith("@*")) continue;
            markup.Add(i);
        }
        if (markup.Count == 0) return "<StackPanel />\n\n" + text;
        var result = lines.ToList();
        result.Insert(markup[^1] + 1, "</StackPanel>");
        result.Insert(markup[0], "<StackPanel>");
        return string.Join("\n", result);
    }

    [Theory]
    [MemberData(nameof(CSharpBlocks))]
    public void Every_csharp_block_parses(string document, int number, int line, string block)
    {
        // A block is a whole file, the members of a class, or the statements of a method.
        var candidates = new[] { block, "class Shown {\n" + block + "\n}", "class Shown { void Shown() {\n" + block + "\n} }" };
        var best = candidates.Select(candidate => CSharpSyntaxTree.ParseText(candidate, GeneratorTests.ParseOptions, cancellationToken: TestContext.Current.CancellationToken).GetDiagnostics(TestContext.Current.CancellationToken)
                .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).Select(diagnostic => diagnostic.ToString()).ToArray())
            .OrderBy(errors => errors.Length).First();
        Assert.True(best.Length == 0, Where(document, number, line) + " the C# does not parse:" + Environment.NewLine + string.Join(Environment.NewLine, best.Take(5)));
    }

    [Theory]
    [MemberData(nameof(XmlBlocks))]
    public void Every_xml_block_is_well_formed(string document, int number, int line, string block)
    {
        List<string> wrong;
        try
        {
            // A block may show the item groups of a project file one after the other: they go into a project.
            XDocument.Parse("<Project>" + block + "</Project>", LoadOptions.None);
            wrong = [];
        }
        catch (Exception ex)
        {
            wrong = [ex.Message];
        }
        Assert.True(wrong.Count == 0, Where(document, number, line) + " the XML is not well formed: " + wrong.FirstOrDefault());
    }

    [Fact]
    public void The_two_getting_started_guides_show_the_same_code()
    {
        var chinese = Blocks("getting_started.md").ToList();
        var english = Blocks("getting_started.en.md").ToList();
        Assert.Equal(chinese.Select(block => (block.Number, block.Language)), english.Select(block => (block.Number, block.Language)));
        for (var i = 0; i < chinese.Count; i++)
        {
            if (chinese[i].Language is not ("razor" or "csharp" or "xml")) continue;
            // What is said in the code may be said in either language; what the code is may not differ.
            Assert.True(Shape(chinese[i].Text) == Shape(english[i].Text),
                $"getting_started.md block {i} (line {chinese[i].Line}) and getting_started.en.md block {i} (line {english[i].Line}) differ beyond the words in them");
        }
    }

    // The code with every comment out, and every string taken out but for the holes of an interpolated one — which are
    // code. What is said in a string may be said in either language; what the code is may not differ.
    private static string Shape(string code)
    {
        var text = Regex.Replace(code, "@\\*[\\s\\S]*?\\*@", "");
        text = Regex.Replace(text, "//[^\n]*", "");
        var shape = new StringBuilder();
        var at = 0;
        WriteCode(text, ref at, shape, null);
        return string.Join("\n", shape.ToString().Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0));
    }

    /// <summary>
    /// Writes what is code from <paramref name="at"/> on: up to the end, or up to the quote that closes the attribute
    /// value the code is (the quotes of a value are not of a string in it).
    /// </summary>
    private static void WriteCode(string text, ref int at, StringBuilder shape, char? closing)
    {
        var depth = 0;
        for (; at < text.Length; at++)
        {
            var c = text[at];
            if (closing == '"' && depth == 0 && c == '"') { at++; return; }
            // The value of an attribute: a string, or an expression — which is code.
            if (c == '"' && closing != '"' && at > 0 && text[at - 1] == '=' && (at < 2 || char.IsLetterOrDigit(text[at - 2]) || text[at - 2] == '-'))
            {
                WriteValue(text, ref at, shape);
                at--;
            }
            else if (c == '"')
            {
                WriteLiteral(text, ref at, shape);
                at--;
            }
            else
            {
                if (c is '(' or '[' or '{') depth++;
                if (c is ')' or ']' or '}') depth--;
                shape.Append(c);
            }
        }
    }

    private static void WriteValue(string text, ref int at, StringBuilder shape)
    {
        if (at + 1 < text.Length && text[at + 1] == '@')
        {
            at++;
            WriteCode(text, ref at, shape, '"');
        }
        else WriteLiteral(text, ref at, shape);
    }

    /// <summary>Writes the literal starting at <paramref name="at"/> as nothing but the holes of it, and leaves <paramref name="at"/> past it.</summary>
    private static void WriteLiteral(string text, ref int at, StringBuilder shape)
    {
        shape.Append('"');
        var depth = 0;
        for (at++; at < text.Length; at++)
        {
            var c = text[at];
            if (depth == 0)
            {
                if (c == '\\') { at++; continue; }
                if (c == '"') break;
                if (c != '{') continue;
                if (at + 1 < text.Length && text[at + 1] == '{') { at++; continue; }
                depth = 1;
                shape.Append('{');
            }
            else if (c == '"') WriteLiteral(text, ref at, shape);
            else
            {
                if (c == '{') depth++;
                if (c == '}')
                {
                    depth--;
                    if (depth == 0) continue;
                }
                shape.Append(c);
            }
        }
        shape.Append('"');
        at++;
    }

    private static string Where(string document, int number, int line) => $"{document}, block {number}, line {line}:";
}
