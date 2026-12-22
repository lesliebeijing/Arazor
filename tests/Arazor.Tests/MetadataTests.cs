using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Arazor.LanguageServer;
using Arazor.LanguageServer.Projects;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// What is declared in a referenced assembly — Avalonia's, .NET's — is shown in a document the service makes by reading
/// the assembly back (<see cref="Metadata"/>). The real assemblies are read here, the way the service reads them; where a
/// name is in the document is said as an editor counts it, so that the cursor lands on it.
/// </summary>
public sealed class MetadataTests : IDisposable
{
    // A small project on disk, as in the definition tests; the assemblies are the ones the generator tests reference.
    private readonly string _root = Path.Combine(Path.GetTempPath(), "arazor-metadata-" + Guid.NewGuid().ToString("N"), "App");

    private const string Page = """
        @using System.Linq
        @using static System.Math

        <StackPanel>
            <Button @onClick="Click" />
            <TextBox @bind-Text="name" />
            <TextBlock Text="@Abs(-1)" />
            <MyButton />
        </StackPanel>

        @code {
            private string name = "";
            private void Click() { }
        }
        """;

    // A type the project declares itself, in C#: it is in a file, and is not read out of any assembly.
    private const string Control = """
        namespace App;

        public class MyButton : Avalonia.Controls.Button { }
        """;

    public MetadataTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Views"));
        Directory.CreateDirectory(Path.Combine(_root, "Controls"));
        File.WriteAllText(Path.Combine(_root, "App.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        File.WriteAllText(Path.Combine(_root, "Controls", "MyButton.cs"), Control);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path.GetDirectoryName(_root)!, true);
        }
        catch (IOException)
        {
            // A folder left behind in the temp directory costs nothing.
        }
    }

    private string Full(string path) => Path.Combine(_root, path);

    private static TextPosition On(string text, string piece, int into = 0)
    {
        var at = SessionTests.At(text, piece);
        return new TextPosition(at.Line, at.Character + into);
    }

    private async Task<SessionTests.Editor> Opened(ArazorSessionOptions? options = null)
    {
        Metadata.Trace = line => Console.WriteLine(line);
        var editor = new SessionTests.Editor(_root, options, new ProjectSnapshot(Full("App.csproj"), GeneratorTests.ReferencePaths(), [Full("Controls/MyButton.cs")],
            [Full("Views/Page.arazor")], new ProjectOptions("App", "latest", "enable", ["DEBUG", "TRACE"])));
        editor.Open("Views/Page.arazor", Page);
        await editor.SettleAsync();
        Assert.Empty(editor.Last("Views/Page.arazor").Diagnostics);
        return editor;
    }

    /// <summary>What going to a name says, and the text of the document it says it in.</summary>
    private static async Task<(DefinitionPlace Place, string Text)> Shown(SessionTests.Editor editor, string at, int into)
    {
        var place = Assert.Single((await editor.DefinitionAsync("Views/Page.arazor", On(Page, at, into)))!);
        Assert.True(place.Provided, place.Path);
        var text = await editor.Session.MetadataTextAsync(place.Path, TestContext.Current.CancellationToken);
        Assert.NotNull(text);
        return (place, text!);
    }

    [Fact]
    public async Task What_a_referenced_assembly_declares_is_nowhere_for_an_editor_that_shows_no_document_of_the_service()
    {
        // Not read out of any assembly then: for an editor that cannot open the documents, the moment it takes is wasted.
        using var editor = await Opened(new ArazorSessionOptions { MetadataDocuments = false });
        editor.Open("Controls/MyButton.cs", Control);
        await editor.SettleAsync();

        Assert.Null(await editor.DefinitionAsync("Views/Page.arazor", On(Page, "<StackPanel", 1)));
        Assert.Null(await editor.DefinitionAsync("Controls/MyButton.cs", On(Control, "Avalonia.Controls.Button", 21)));
        // What the project declares itself is in its files, as ever; and what it says of it is hovered as before.
        var own = Assert.Single((await editor.DefinitionAsync("Views/Page.arazor", On(Page, "<MyButton", 1)))!);
        Assert.Equal(Full("Controls/MyButton.cs"), own.Path);
        var panel = On(Page, "<StackPanel", 1);
        Assert.Contains("StackPanel", (await editor.HoverAsync("Views/Page.arazor", panel.Line, panel.Character))!.Markdown, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("<StackPanel", 1, "StackPanel", "public class StackPanel")]
    [InlineData("<Button @onClick", 8, "Click", "Click")]
    [InlineData("<TextBox @bind-Text", 9, "Text", "Text")]
    [InlineData("<TextBlock Text=", 11, "Text", "Text")]
    [InlineData("static System.Math", 14, "Math", "public static class Math")]
    [InlineData("@Abs(-1)", 2, "Abs", "Abs")]
    public async Task What_a_referenced_assembly_declares_is_shown_as_it_reads_out_of_the_assembly(string at, int into, string name, string declared)
    {
        using var editor = await Opened();
        var (place, text) = await Shown(editor, at, into);

        Assert.StartsWith("arazor-metadata://", place.Path);
        // The name is where the place says it is, in the line of its declaration.
        var lines = text.Split('\n');
        Assert.Equal(place.Range.Start.Line, place.Range.End.Line);
        Assert.Equal(name, lines[place.Range.Start.Line].Substring(place.Range.Start.Character, name.Length));
        Assert.Contains(declared, lines[place.Range.Start.Line]);
        Assert.True(text.Contains("using ", StringComparison.Ordinal), "it is the whole type, decompiled: " + text[..Math.Min(text.Length, 200)]);

        // Read again is not read again: what was read is kept.
        Assert.Same(text, await editor.Session.MetadataTextAsync(place.Path, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task The_name_of_the_document_is_the_type_and_its_namespace()
    {
        using var editor = await Opened();
        var (place, _) = await Shown(editor, "<StackPanel", 1);

        // What the editor shows as the document's name: the last of its address.
        var last = place.Path[(place.Path.LastIndexOf('/') + 1)..].Split('?')[0];
        Assert.Equal("StackPanel%20%5BAvalonia.Controls%5D.cs", last);
        Assert.Equal("StackPanel [Avalonia.Controls].cs", Uri.UnescapeDataString(last));
        Assert.Equal("Avalonia.Controls.StackPanel", Key(place.Path, "type"));
        Assert.True(File.Exists(Key(place.Path, "assembly")), Key(place.Path, "assembly"));
    }

    [Fact]
    public async Task A_namespace_is_shown_by_what_it_holds()
    {
        using var editor = await Opened();
        var (place, text) = await Shown(editor, "@using System.Linq", 15);

        Assert.Contains("?namespace=System.Linq", place.Path);
        Assert.Equal("System.Linq [namespace].cs", ShownName(place.Path));
        Assert.Equal(TextRange.Of(new TextPosition(0, 0)), place.Range);
        Assert.Contains("namespace System.Linq", text);
        Assert.Contains("class Enumerable { }", text);
        Assert.Contains("// 来自 System.Linq", text);
    }

    [Fact]
    public async Task Every_document_is_named_as_the_extension_declares_its_language_for()
    {
        // The editor says what language a document is in by the last of a document's name, and takes one ending in ".cs"
        // and nothing more for a C# file — which the C# extension then takes an interest in. The extension asks for its own
        // language wherever a name is "… [something].cs" (filenamePatterns, in its manifest), so the names made here are
        // read against that very pattern.
        using var declared = JsonDocument.Parse(File.ReadAllText(Path.Combine(Repo(), "ide", "vscode", "package.json")));
        var language = Assert.Single(declared.RootElement.GetProperty("contributes").GetProperty("languages").EnumerateArray(), one => one.GetProperty("id").GetString() == "arazor-csharp");
        var shown = AsTheEditorReads(Assert.Single(language.GetProperty("filenamePatterns").EnumerateArray()).GetString()!);

        using var editor = await Opened();
        foreach (var address in new[] { (await Shown(editor, "<StackPanel", 1)).Place.Path, (await Shown(editor, "@using System.Linq", 15)).Place.Path })
        {
            Assert.Matches(shown, ShownName(address));
        }
        Assert.Matches(shown, ShownName(Metadata.Listing("", "/p/App.csproj").Path));
        // A file of a project is not taken for one of these.
        Assert.DoesNotMatch(shown, "MyButton.cs");
    }

    // What the editor shows as the document's name: the last of its address.
    private static string ShownName(string address)
        => Uri.UnescapeDataString(address[(address.LastIndexOf('/') + 1)..].Split('?')[0]);

    // What the editor's pattern comes to for a name, as far as these patterns go: "*" is anything but a slash, "[…]" a
    // class of characters, the rest itself. In a class "[[]" and "[]]" are a bracket, a bracket on its own opening or
    // closing it; and one closed with nothing in it — a "]" outside a class makes one — leaves the pattern matching
    // nothing, with nothing said. The editor's own reading is seen when the extension is tried in the editor.
    private static Regex AsTheEditorReads(string pattern)
    {
        var expression = new StringBuilder("^");
        var opened = -1;
        for (var i = 0; i < pattern.Length; i++)
        {
            var letter = pattern[i];
            if (letter == '*' && opened < 0) expression.Append("[^/]*");
            else if (opened < 0 && letter == '[')
            {
                opened = expression.Length;
                expression.Append('[');
            }
            else if (opened >= 0 && letter == ']' && expression.Length > opened + 1)
            {
                opened = -1;
                expression.Append(']');
            }
            else
            {
                Assert.True(opened >= 0 || letter != ']', $"{pattern}: a bracket on its own, which is an empty class");
                expression.Append(Regex.Escape(letter.ToString()));
            }
        }
        Assert.True(opened < 0, "a class of the pattern is left open");
        return new Regex(expression.Append('$').ToString(), RegexOptions.CultureInvariant);
    }

    private static string Repo()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Arazor.slnx"))) return directory.FullName;
        }
        throw new FileNotFoundException("Arazor.slnx", AppContext.BaseDirectory);
    }

    [Fact]
    public async Task A_part_of_a_namespace_name_is_that_namespace()
    {
        using var editor = await Opened();
        var (place, text) = await Shown(editor, "@using System.Linq", 8);

        Assert.Contains("?namespace=System", place.Path);
        Assert.Contains("namespace System", text);
        Assert.Contains("class Math { }", text);
    }

    [Fact]
    public async Task A_type_declared_in_the_project_is_in_its_file_as_before()
    {
        using var editor = await Opened();

        var place = Assert.Single((await editor.DefinitionAsync("Views/Page.arazor", On(Page, "<MyButton", 1)))!);
        Assert.False(place.Provided);
        Assert.Equal(Full("Controls/MyButton.cs"), place.Path);
        Assert.Equal("MyButton", Control.Substring(DocumentText.Create(Control).OffsetAt(place.Range.Start), place.Range.End.Character - place.Range.Start.Character));
    }

    private static string Key(string address, string name)
        => Assert.IsType<string>(Metadata.Value(address, name));

    // --- where the assembly to read is found ---

    [Fact]
    public void The_assembly_that_runs_is_read_rather_than_the_one_the_compiler_was_given()
    {
        string Make(params string[] parts)
        {
            var path = Path.Combine([_root, .. parts]);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            System.IO.File.WriteAllText(path, string.Empty);
            return path;
        }

        // A package: what the compiler reads, and beside it what runs.
        var package = Make("packages", "Avalonia", "12.2.1", "ref", "net10.0", "Avalonia.Controls.dll");
        var lib = Make("packages", "Avalonia", "12.2.1", "lib", "net10.0", "Avalonia.Controls.dll");
        Assert.Equal(lib, Metadata.Implementation(package));

        // Another project's: what was built of it.
        var built = Make("Other", "bin", "Debug", "net10.0", "Other.dll");
        Assert.Equal(built, Metadata.Implementation(Make("Other", "obj", "Debug", "net10.0", "refint", "Other.dll")));

        // The framework: the pack says the version, the runtime installed of the same major version is read.
        var pack = Make("dotnet", "packs", "Microsoft.NETCore.App.Ref", "10.0.16", "ref", "net10.0", "System.Runtime.dll");
        Make("dotnet", "shared", "Microsoft.NETCore.App", "9.0.9", "System.Runtime.dll");
        var runtime = Make("dotnet", "shared", "Microsoft.NETCore.App", "10.0.6", "System.Runtime.dll");
        Make("dotnet", "shared", "Microsoft.NETCore.App", "11.0.1", "System.Runtime.dll");
        Assert.Equal(runtime, Metadata.Implementation(pack));
        var another = Make("dotnet", "packs", "Microsoft.NETCore.App.Ref", "12.0.0", "ref", "net12.0", "System.Runtime.dll");
        Assert.Equal(another, Metadata.Implementation(another));

        // Nothing else is there: what the compiler reads is still the signatures of it.
        var only = Make("Somewhere", "Only.dll");
        Assert.Equal(only, Metadata.Implementation(only));
    }
}
