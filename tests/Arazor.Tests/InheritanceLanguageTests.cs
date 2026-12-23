using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Arazor.Generator;
using Arazor.LanguageServer;
using Arazor.LanguageServer.Projects;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// What the language service does with an <c>@inherits</c> and an <c>@implements</c> line: the name is hovered with
/// the type it is, gone behind to where that is declared, and found among the places that name it — the line is one to
/// the C# that writes the type too; behind the keyword comes what can be named, a component's bases (a store's) and
/// the interfaces; what names nothing is said at the name. The cursor stands where "|" does in the text of each case; it
/// is not part of the text.
/// </summary>
public sealed class InheritanceLanguageTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "arazor-inherits-" + Guid.NewGuid().ToString("N"), "App");
    private SessionTests.Editor? _editor;

    // Bases and interfaces, written by hand in the project: a component's and a store's, a class that is neither, and
    // C# that writes a base by name.
    private const string Bases = """
        namespace App;

        public abstract class PageBase : Arazor.Runtime.ArazorComponent
        {
            public virtual string Title => "";
        }

        public abstract class StoreBase : Arazor.Runtime.ArazorStore { }

        public class Plain { }

        public interface ILabeled { string Label { get; } }
        public interface IReloadable { }

        public static class Reader
        {
            public static string Of(App.PageBase page) => page.Title;
        }
        """;

    private const string Counter = "<Border />\n";

    private const string Page = """
        @inherits PageBase
        @implements ILabeled, IReloadable

        <StackPanel />

        @code {
            public string Label => "page";
        }
        """;

    public InheritanceLanguageTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Views"));
        File.WriteAllText(Path.Combine(_root, "App.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        File.WriteAllText(Path.Combine(_root, "Bases.cs"), Bases);
        File.WriteAllText(Path.Combine(_root, "Views", "Counter.arazor"), Counter);
    }

    public void Dispose()
    {
        _editor?.Dispose();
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

    /// <summary>The exact place of the first time a piece of text is in a text.</summary>
    private static TextRange Spot(string text, string piece) => DocumentText.Create(text).RangeOf(text.IndexOf(piece, StringComparison.Ordinal), piece.Length);

    private static TextPosition On(string text, string piece) => DocumentText.Create(text).PositionAt(text.IndexOf(piece, StringComparison.Ordinal));

    private static (string Text, TextPosition At) Cursor(string marked)
    {
        var offset = marked.IndexOf('|');
        Assert.True(offset >= 0, "The text says nowhere where the cursor is.");
        var text = marked.Remove(offset, 1);
        return (text, DocumentText.Create(text).PositionAt(offset));
    }

    /// <summary>Where a piece of text ends, which is where something goes behind it.</summary>
    private static TextRange Behind(string marked, string piece)
    {
        var (text, _) = Cursor(marked);
        var at = text.IndexOf(piece, StringComparison.Ordinal);
        Assert.True(at >= 0, piece + " is not in the text.");
        return TextRange.Of(DocumentText.Create(text).PositionAt(at + piece.Length));
    }

    /// <summary>Where a piece of text is written the first time, written around the cursor ("<c>Sys|tem</c>" is "Sys" and "tem").</summary>
    private static TextRange Written(string marked, string piece, string? behindCursor = null)
    {
        var (text, _) = Cursor(marked);
        return DocumentText.Create(text).RangeOf(text.IndexOf(piece, StringComparison.Ordinal), piece.Length + (behindCursor?.Length ?? 0));
    }

    private SessionTests.Editor Editor()
        => _editor ??= new SessionTests.Editor(_root, null, new ProjectSnapshot(Full("App.csproj"), GeneratorTests.ReferencePaths(), [Full("Bases.cs")],
            [Full("Views/Page.arazor"), Full("Views/Counter.arazor")], new ProjectOptions("App", "latest", "enable", ["DEBUG", "TRACE"])));

    /// <summary>The page as it is, open and settled, said of nothing. The editor is the class's to close.</summary>
    private async Task<SessionTests.Editor> Opened()
    {
        var editor = Open(Page);
        await editor.SettleAsync();
        Assert.Empty(editor.Last("Views/Page.arazor").Diagnostics);
        return editor;
    }

    private SessionTests.Editor Open(string text)
    {
        var editor = Editor();
        editor.Open("Views/Page.arazor", text);
        return editor;
    }

    private async Task<IReadOnlyList<CompletionItem>?> Asked(string marked)
    {
        var (text, at) = Cursor(marked);
        // One editor for them all: what is asked after the first is answered the way an editor's typing is. The file is
        // said of as it stands — a line being written is missing its name — and offered of all the same.
        var editor = _editor == null ? Open(text) : Replace(text);
        if (_editor == null) await editor.SettleAsync();
        return await editor.CompleteAsync("Views/Page.arazor", at);
    }

    private SessionTests.Editor Replace(string text)
    {
        _editor!.Replace("Views/Page.arazor", text);
        return _editor;
    }

    private async Task<IReadOnlyList<CompletionItem>> Offered(string marked) => await Asked(marked) ?? [];

    private static string[] Labels(IReadOnlyList<CompletionItem> items) => items.Select(item => item.Label).ToArray();

    private static CompletionItem One(IReadOnlyList<CompletionItem> items, string label) => Assert.Single(items, item => item.Label == label);

    // --- what a name is, and where it is declared ---

    [Fact]
    public async Task A_name_is_hovered_with_the_type_it_is_and_goes_behind_to_where_it_is_declared()
    {
        var editor = await Opened();

        var pageBase = await editor.HoverAsync("Views/Page.arazor", On(Page, "PageBase").Line, On(Page, "PageBase").Character);
        Assert.NotNull(pageBase);
        Assert.Contains("class App.PageBase", pageBase.Markdown, StringComparison.Ordinal);
        Assert.Equal(Spot(Page, "PageBase"), pageBase.Range);

        var labeled = await editor.HoverAsync("Views/Page.arazor", On(Page, "ILabeled").Line, On(Page, "ILabeled").Character + 1);
        Assert.NotNull(labeled);
        Assert.Contains("interface App.ILabeled", labeled.Markdown, StringComparison.Ordinal);
        Assert.Equal(Spot(Page, "ILabeled"), labeled.Range);

        // The second of a line's names, and in the middle of it.
        var reloadable = await editor.HoverAsync("Views/Page.arazor", On(Page, "IReloadable").Line, On(Page, "IReloadable").Character + 3);
        Assert.NotNull(reloadable);
        Assert.Contains("interface App.IReloadable", reloadable.Markdown, StringComparison.Ordinal);
        Assert.Equal(Spot(Page, "IReloadable"), reloadable.Range);

        // Behind the name: where the type is declared, in the C#.
        Assert.Equal([new DefinitionPlace(Full("Bases.cs"), SessionTests.Written(Bases, "PageBase")[0])], await editor.DefinitionAsync("Views/Page.arazor", On(Page, "PageBase")));
        Assert.Equal([new DefinitionPlace(Full("Bases.cs"), SessionTests.Written(Bases, "IReloadable")[0])], await editor.DefinitionAsync("Views/Page.arazor", On(Page, "IReloadable") with { Character = On(Page, "IReloadable").Character + 2 }));

        // Behind the keyword and on the "," of a line: nothing.
        Assert.Null(await editor.HoverAsync("Views/Page.arazor", 0, 5));
        Assert.Null(await editor.HoverAsync("Views/Page.arazor", 1, 21));
    }

    // --- the places that name the type ---

    [Fact]
    public async Task The_line_is_among_the_places_that_name_its_type_as_the_C_sharp_is()
    {
        var editor = await Opened();
        editor.Open("Bases.cs", Bases);
        await editor.SettleAsync();

        // The declaration, and every place the project writes the name: the C# that writes it by hand, and the line.
        Assert.Equal<ReferencePlace>([new(Full("Bases.cs"), SessionTests.Written(Bases, "PageBase")[0], true), new(Full("Bases.cs"), SessionTests.Written(Bases, "PageBase")[1]),
            new(Full("Views/Page.arazor"), Spot(Page, "PageBase"))],
            await editor.ReferencesAsync("Views/Page.arazor", On(Page, "PageBase")));

        // Asked of the C#: the line is among the answers there too.
        var fromCSharp = await editor.ReferencesAsync("Bases.cs", DocumentText.Create(Bases).PositionAt(Bases.IndexOf("App.PageBase", StringComparison.Ordinal) + 4), true);
        Assert.Contains(fromCSharp!, place => Paths.Comparison.Equals(place.Path, Full("Views/Page.arazor")) && place.Range == Spot(Page, "PageBase"));

        // What one file writes: the line is the only place in it.
        Assert.Equal([Spot(Page, "PageBase")], await editor.HighlightsAsync("Views/Page.arazor", On(Page, "PageBase")));
        Assert.Equal([Spot(Page, "IReloadable")], await editor.HighlightsAsync("Views/Page.arazor", On(Page, "IReloadable")));
    }

    // --- what can be written behind the keyword ---

    [Fact]
    public async Task Behind_inherits_come_the_classes_a_component_can_have_as_its_base()
    {
        var items = await Offered("@inherits |\n\n<StackPanel />\n");
        var pageBase = One(items, "PageBase");
        Assert.Equal(("App.PageBase", 7), (pageBase.Detail, pageBase.Kind));
        Assert.Contains("class App.PageBase", pageBase.Documentation, StringComparison.Ordinal);
        Assert.Equal(TextRange.Of(Cursor("@inherits |\n\n<StackPanel />\n").At), pageBase.Range);
        Assert.Equal("PageBase", pageBase.Text);
        // A class that is no component's base, an interface, a store's base and a component made from a file are not offered.
        foreach (var name in new[] { "Plain", "ILabeled", "StoreBase", "Counter" }) Assert.DoesNotContain(items, item => item.Label == name);

        // Right behind the keyword, where no space is: the name is written after one.
        Assert.Equal(" PageBase", One(await Offered("@inherits|\n\n<StackPanel />\n"), "PageBase").Text);
        // What is typed is the beginning of the name; what begins with nothing of them offers nothing.
        Assert.Equal(["PageBase"], Labels(await Offered("@inherits Pag|\n\n<StackPanel />\n")));
        Assert.Null(await Asked("@inherits Pl|\n\n<StackPanel />\n"));
        // Around the cursor, the name being written is replaced whole.
        const string around = "@inherits Pag|eBase\n\n<StackPanel />\n";
        Assert.Equal((Written(around, "Pag", "eBase"), "PageBase"), (One(await Offered(around), "PageBase").Range, One(await Offered(around), "PageBase").Text));

        // A store's base is a store's.
        var store = await Offered("@inherits |\n\n@code {\n}\n");
        Assert.Equal(["StoreBase"], Labels(store));
    }

    [Fact]
    public async Task Behind_implements_come_the_interfaces_the_file_sees()
    {
        var items = await Offered("@implements |\n\n<StackPanel />\n");
        foreach (var name in new[] { "ILabeled", "IReloadable", "IDisposable" }) Assert.Contains(name, Labels(items));
        foreach (var name in new[] { "PageBase", "Plain", "StoreBase", "Counter" }) Assert.DoesNotContain(items, item => item.Label == name);
        var labeled = One(items, "ILabeled");
        Assert.Equal(("App.ILabeled", 8), (labeled.Detail, labeled.Kind));
        Assert.Equal(TextRange.Of(Cursor("@implements |\n\n<StackPanel />\n").At), labeled.Range);
        Assert.Equal("ILabeled", labeled.Text);

        // Right behind the keyword; the name of the piece the cursor is in, behind the ","; written around the cursor.
        Assert.Equal(" ILabeled", One(await Offered("@implements|\n\n<StackPanel />\n"), "ILabeled").Text);
        const string behind = "@implements ILabeled, |\n\n<StackPanel />\n";
        Assert.Equal((TextRange.Of(Cursor(behind).At), "IReloadable"), (One(await Offered(behind), "IReloadable").Range, One(await Offered(behind), "IReloadable").Text));
        const string around = "@implements ILabeled, IRel|oadable\n\n<StackPanel />\n";
        Assert.Equal(Written(around, "IRel", "oadable"), One(await Offered(around), "IReloadable").Range);
        // Before a name written already: the list is of all, and what is chosen takes the name's place.
        const string beforeName = "@implements ILabeled, |IReloadable\n\n<StackPanel />\n";
        Assert.Equal((Spot(Cursor(beforeName).Text, "IReloadable"), "IReloadable"), (One(await Offered(beforeName), "IReloadable").Range, One(await Offered(beforeName), "IReloadable").Text));

        // The line ends as the file's lines do: with nothing, as the README writes them; with the ";" the file's lines end with.
        Assert.Equal("IReloadable", One(await Offered("@implements ILabeled, |\n@inherits PageBase\n\n<StackPanel />\n"), "IReloadable").Text);
        Assert.Equal("IReloadable;", One(await Offered("@inherits PageBase;\n@implements |\n\n<StackPanel />\n"), "IReloadable").Text);
        // A name before another ends nothing: the ";" of the line goes behind its last name.
        const string first = "@inherits PageBase;\n@implements |, ILabeled\n\n<StackPanel />\n";
        var before = One(await Offered(first), "IReloadable");
        Assert.Equal("IReloadable", before.Text);
        var semicolon = Assert.Single(before.Additional);
        Assert.Equal((";", Behind(first, "ILabeled")), (semicolon.Text, semicolon.Range));
        Assert.Empty(One(await Offered("@implements |, ILabeled\n\n<StackPanel />\n"), "IReloadable").Additional);
    }

    [Theory]
    [InlineData("@inhe|rits PageBase\n\n<StackPanel />\n")]
    [InlineData("@|implements ILabeled\n\n<StackPanel />\n")]
    [InlineData("@inherits PageBase;|\n\n<StackPanel />\n")]
    [InlineData("@inherits App.Pa|geBase\n\n<StackPanel />\n")]
    [InlineData("@implements ILabeled, App.|PageBase\n\n<StackPanel />\n")]
    public async Task Where_no_name_is_being_written_nothing_is_offered(string marked) => Assert.Null(await Asked(marked));

    // --- what names nothing ---

    [Fact]
    public async Task What_names_nothing_is_said_at_the_name()
    {
        const string broken = "@inherits Nowhere\n@implements Plain\n\n<StackPanel />\n";
        var editor = Open(broken);
        await editor.SettleAsync();
        var said = editor.Last("Views/Page.arazor").Diagnostics.Where(diagnostic => diagnostic.Id.StartsWith("ARZ", StringComparison.Ordinal)).ToArray();
        Assert.Equal([("ARZ0005", Spot(broken, "Nowhere")), ("ARZ0002", Spot(broken, "Plain"))], said.Select(diagnostic => (diagnostic.Id, diagnostic.Range)));
        Assert.Contains("找不到类型", said[0].Message, StringComparison.Ordinal);
        Assert.Contains("不是接口", said[1].Message, StringComparison.Ordinal);
        Assert.Equal([MessageKind.Error, MessageKind.Error], said.Select(diagnostic => diagnostic.Severity));

        // Written as it can be: nothing is said.
        editor.Replace("Views/Page.arazor", Page);
        await editor.SettleAsync();
        Assert.Empty(editor.Last("Views/Page.arazor").Diagnostics);
    }

    // --- renaming ---

    [Fact]
    public async Task The_name_is_renamed_with_its_type()
    {
        var editor = await Opened();

        var spot = await editor.PrepareRenameAsync("Views/Page.arazor", On(Page, "PageBase"));
        Assert.Equal((Spot(Page, "PageBase"), "PageBase"), (spot!.Range, spot.Placeholder));
        var edits = (await editor.RenameAsync("Views/Page.arazor", On(Page, "PageBase"), "Shell"))!;
        Assert.Equal(Page.Replace("PageBase", "Shell", StringComparison.Ordinal), Applied(Page, Change(edits, "Views/Page.arazor")!));
        Assert.Equal(Bases.Replace("PageBase", "Shell", StringComparison.Ordinal), Applied(Bases, Change(edits, "Bases.cs")!));
        Assert.Equal(2, edits.Files.Count);
        Assert.Empty(edits.Renamed);

        // An interface's name too, behind the "," of its line.
        edits = (await editor.RenameAsync("Views/Page.arazor", On(Page, "IReloadable") with { Character = On(Page, "IReloadable").Character + 1 }, "IDisposable"))!;
        Assert.Equal(Page.Replace("IReloadable", "IDisposable", StringComparison.Ordinal), Applied(Page, Change(edits, "Views/Page.arazor")!));
        Assert.Equal(Bases.Replace("IReloadable", "IDisposable", StringComparison.Ordinal), Applied(Bases, Change(edits, "Bases.cs")!));
    }

    /// <summary>What a file is with a change made to it.</summary>
    private static string Applied(string text, FileChange change)
    {
        var document = DocumentText.Create(text);
        foreach (var edit in change.Edits.OrderByDescending(edit => document.OffsetAt(edit.Range?.Start ?? default)))
        {
            var at = document.OffsetAt(edit.Range?.Start ?? default);
            text = text.Remove(at, document.OffsetAt(edit.Range?.End ?? default) - at).Insert(at, edit.Text);
        }
        return text;
    }

    /// <summary>The change to a file of the project, by its path in the project; null where it is not changed.</summary>
    private static FileChange? Change(RenameEdits edits, string file)
        => edits.Files.SingleOrDefault(change => Paths.Comparison.Equals(change.Path, file) || change.Path.EndsWith(Path.DirectorySeparatorChar + file, Paths.Start));
}
