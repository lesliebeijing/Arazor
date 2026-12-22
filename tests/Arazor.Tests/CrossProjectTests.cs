using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Arazor.Generator;
using Arazor.LanguageServer;
using Arazor.LanguageServer.Projects;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// A name asked of across projects: where it is written, where it is declared, what renaming it comes to. The editor has
/// two projects loaded, one referencing the other — the library, whose assembly the other one is compiled against, as a
/// real build makes it — and a third that has nothing to do with either. The projects are made up here, as in the
/// session tests; the library's assembly is the one thing that is really built.
/// </summary>
public sealed class CrossProjectTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "arazor-cross-" + Guid.NewGuid().ToString("N"));

    private const string Catalog = """
        namespace Core;

        public static class Catalog
        {
            public static string Title() => "目录";
            public static int Add(int first, int second) => first + second;
        }
        """;

    private const string Page = """
        <TextBlock Text="@Core.Catalog.Title()" />

        @code {
            private string name = Core.Catalog.Title();
        }
        """;

    private const string Other = "<TextBlock Text=\"@Core.Catalog.Title()\" />\n";

    private const string Worker = """
        namespace App;

        public static class Worker
        {
            public static string Heading() => Core.Catalog.Title() + "!";
        }
        """;

    private const string Unrelated = """
        namespace Other;

        public static class Title
        {
            public static string Title_Of_it() => "标题";
        }
        """;

    private string CoreDll => Full("Core/bin/Debug/net10.0/Core.dll");

    public CrossProjectTests()
    {
        foreach (var folder in new[] { "Core/Services", "Core/bin/Debug/net10.0", "App/Views", "App/Services", "Other/Services" })
            Directory.CreateDirectory(Path.Combine(_root, folder));
        File.WriteAllText(Full("Core/Core.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        File.WriteAllText(Full("App/App.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        File.WriteAllText(Full("Other/Other.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        Write("Core/Services/Catalog.cs", Catalog);
        Write("App/Views/Page.arazor", Page);
        Write("App/Views/Other.arazor", Other);
        Write("App/Services/Worker.cs", Worker);
        Write("Other/Services/Unrelated.cs", Unrelated);
        // The library as the application is compiled against it: its assembly, not its source.
        CSharpCompilation.Create("Core", [CSharpSyntaxTree.ParseText(Catalog)], GeneratorTests.References(),
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
            .Emit(CoreDll);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, true);
        }
        catch (IOException)
        {
            // A folder left behind in the temp directory costs nothing.
        }
    }

    private string Full(string path) => Path.Combine(_root, path);

    private void Write(string path, string text) => File.WriteAllText(Full(path), text);

    private static readonly ProjectOptions Options = new("App", "latest", "enable", ["DEBUG", "TRACE"]);

    private ProjectSnapshot Core()
        => new(Full("Core/Core.csproj"), GeneratorTests.ReferencePaths(), [Full("Core/Services/Catalog.cs")], [], Options, outputAssembly: CoreDll);

    // As MSBuild says of it: the assembly it is compiled against, and the project file that makes it.
    private ProjectSnapshot App()
        => new(Full("App/App.csproj"), [.. GeneratorTests.ReferencePaths(), CoreDll], [Full("App/Services/Worker.cs")], [Full("App/Views/Page.arazor"), Full("App/Views/Other.arazor")], Options,
            projectReferences: [Full("Core/Core.csproj")]);

    private ProjectSnapshot OtherProject()
        => new(Full("Other/Other.csproj"), GeneratorTests.ReferencePaths(), [Full("Other/Services/Unrelated.cs")], [], Options);

    private static TextPosition On(string text, string piece, int occurrence = 1)
    {
        var offset = -1;
        for (var i = 0; i < occurrence; i++) offset = text.IndexOf(piece, offset + 1, StringComparison.Ordinal);
        Assert.True(offset >= 0, piece + " is not in the text");
        var line = text.Substring(0, offset).Count('\n');
        return new TextPosition(line, offset - text.LastIndexOf('\n', offset) - 1);
    }

    [Fact]
    public async Task Where_a_name_of_the_library_is_written_is_asked_of_the_projects_that_use_it_too()
    {
        using var editor = new SessionTests.Editor(_root, null, Core(), App(), OtherProject());
        editor.Open("Core/Services/Catalog.cs", Catalog);
        editor.Open("App/Views/Page.arazor", Page);
        editor.Open("Other/Services/Unrelated.cs", Unrelated);
        await editor.SettleAsync();

        // From its declaration in the library: there, in the open view of the application, in its C#, and in the view of it
        // that is not open — the application is looked at whole for it.
        var fromLibrary = (await editor.ReferencesAsync("Core/Services/Catalog.cs", On(Catalog, "Title()")))!;
        Assert.Equal(
            [("App/Services/Worker.cs", 1, false), ("App/Views/Other.arazor", 1, false), ("App/Views/Page.arazor", 2, false), ("Core/Services/Catalog.cs", 1, true)],
            fromLibrary.Select(place => (Path.GetRelativePath(_root, place.Path), 1, place.Declaration)).GroupBy(place => (place.Item1, place.Declaration)).Select(group => (group.Key.Item1, group.Count(), group.Key.Declaration)));
        Assert.Equal(SessionTests.Written(Catalog, "Title")[0], fromLibrary[fromLibrary.Count - 1].Range);
        Assert.Equal(SessionTests.Written(Page, "Title"), fromLibrary.Where(place => place.Path.EndsWith("Page.arazor", StringComparison.Ordinal)).Select(place => place.Range));

        // From the application: the same places, the declaration among them.
        var fromApp = (await editor.ReferencesAsync("App/Views/Page.arazor", On(Page, "Title()")))!;
        Assert.Equal(fromLibrary.Select(place => (place.Path, place.Range)), fromApp.Select(place => (place.Path, place.Range)));
        Assert.Equal([("App/Services/Worker.cs", 1, false), ("App/Views/Other.arazor", 1, false), ("App/Views/Page.arazor", 2, false)],
            (await editor.ReferencesAsync("App/Views/Page.arazor", On(Page, "Title()"), includeDeclaration: false))!
            .Select(place => (Path.GetRelativePath(_root, place.Path), 1, place.Declaration)).GroupBy(place => (place.Item1, place.Declaration)).Select(group => (group.Key.Item1, group.Count(), group.Key.Declaration)));

        // Nothing is asked of a project that has nothing to do with it, and nothing is loaded for it.
        Assert.Equal(3, editor.Loader.Loads.Count);
        Assert.DoesNotContain(fromLibrary, place => place.Path.Contains("Other/Services", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_name_of_the_library_is_declared_in_its_source_not_in_a_document_made_of_its_assembly()
    {
        using var editor = new SessionTests.Editor(_root, null, Core(), App());
        editor.Open("App/Views/Page.arazor", Page);
        editor.Open("App/Services/Worker.cs", Worker);
        await editor.SettleAsync();

        // The library was not loaded yet (nothing of it is open): the application's project file says it makes the
        // assembly, so it is loaded for this.
        var place = Assert.Single((await editor.DefinitionAsync("App/Views/Page.arazor", On(Page, "Title()")))!);
        Assert.Equal(Full("Core/Services/Catalog.cs"), place.Path);
        Assert.False(place.Provided);
        Assert.Equal(SessionTests.Written(Catalog, "Title")[0], place.Range);

        // From the C# of the application likewise; and the class itself from its name.
        var fromCSharp = (await editor.DefinitionAsync("App/Services/Worker.cs", On(Worker, "Title()")))!;
        Assert.Equal(Full("Core/Services/Catalog.cs"), Assert.Single(fromCSharp).Path);
        var catalog = Assert.Single((await editor.DefinitionAsync("App/Views/Page.arazor", On(Page, "Catalog.Title()")))!);
        Assert.Equal((Full("Core/Services/Catalog.cs"), SessionTests.Written(Catalog, "Catalog")[0]), (catalog.Path, catalog.Range));
        Assert.Equal(2, editor.Loader.Loads.Count);
    }

    [Fact]
    public async Task Renaming_a_name_of_the_library_renames_it_where_the_other_project_writes_it_too()
    {
        using var editor = new SessionTests.Editor(_root, null, Core(), App());
        editor.Open("Core/Services/Catalog.cs", Catalog);
        editor.Open("App/Views/Page.arazor", Page);
        await editor.SettleAsync();

        var edits = (await editor.RenameAsync("Core/Services/Catalog.cs", On(Catalog, "Title()"), "Heading"))!;
        Assert.Equal(["App/Services/Worker.cs", "App/Views/Other.arazor", "App/Views/Page.arazor", "Core/Services/Catalog.cs"],
            edits.Files.Select(change => Path.GetRelativePath(_root, change.Path)));
        Assert.All(edits.Files, change => Assert.All(change.Edits, edit => Assert.Equal("Heading", edit.Text)));
        Assert.Empty(edits.Renamed);

        // From the application the name is the assembly's: it is changed where it is declared, not from where it is used.
        var refused = await Assert.ThrowsAsync<RenameRefused>(() => editor.RenameAsync("App/Views/Page.arazor", On(Page, "Title()"), "Heading"));
        Assert.Contains("引用的程序集", refused.Reason, StringComparison.Ordinal);
    }
}
