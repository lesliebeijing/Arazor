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
/// What can be written on the <c>@using</c> and the <c>@namespace</c> lines of a file (<see cref="UsingCompletion"/>), and
/// the types that are not in scope, offered in the C# with the line that brings them in scope (<see cref="CSharpCompletion"/>).
/// The cursor stands where "|" does in the text of each case; it is not part of the text. The project is made up here, as
/// in the reference tests; only the asked file is open.
/// </summary>
public sealed class UsingTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "arazor-using-" + Guid.NewGuid().ToString("N"), "App");
    private SessionTests.Editor? _editor;

    // What every file sees of the namespaces: System, Avalonia, Avalonia.Controls, … — not System.Text, not App.Models.
    private const string Item = """
        namespace App.Models;

        public record Item(string Key, string Title);
        """;

    private const string Counter = """
        <Border />

        @code {
            [Param] public int Step { get; set; }
        }
        """;

    private const string Blank = "<StackPanel />\n";

    private const string AtSign = "@using |\n\n" + Blank;

    public UsingTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Views"));
        Directory.CreateDirectory(Path.Combine(_root, "Models"));
        File.WriteAllText(Path.Combine(_root, "App.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        File.WriteAllText(Path.Combine(_root, "Models", "Item.cs"), Item);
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

    private static (string Text, TextPosition At) Cursor(string marked)
    {
        var offset = marked.IndexOf('|');
        Assert.True(offset >= 0, "The text says nowhere where the cursor is.");
        var text = marked.Remove(offset, 1);
        return (text, DocumentText.Create(text).PositionAt(offset));
    }

    /// <summary>
    /// Where a piece of text is written the first time, as an editor counts lines and characters. The piece is written
    /// around the cursor ("<c>Sys|tem</c>" is "<c>Sys</c>" and then "<c>tem</c>"), so more of it may follow the cursor.
    /// </summary>
    private static TextRange Written(string marked, string piece, string? behindCursor = null)
    {
        var (text, _) = Cursor(marked);
        return DocumentText.Create(text).RangeOf(text.IndexOf(piece, StringComparison.Ordinal), piece.Length + (behindCursor?.Length ?? 0));
    }

    /// <summary>Where a piece of text ends, which is where something goes behind it.</summary>
    private static TextRange Behind(string marked, string piece)
    {
        var (text, _) = Cursor(marked);
        var at = text.IndexOf(piece, StringComparison.Ordinal);
        Assert.True(at >= 0, piece + " is not in the text.");
        return TextRange.Of(DocumentText.Create(text).PositionAt(at + piece.Length));
    }

    /// <summary>A page with markup in its root element: what comes before the cursor is what is being written.</summary>
    private static string Page(string markup) => "<StackPanel>\n    " + markup + "\n</StackPanel>\n";

    /// <summary>A page whose root element is done, with what is being written in its <c>@code</c>.</summary>
    private static string In(string code) => "<StackPanel />\n\n@code {\n    " + code + "\n}\n";

    private async Task<IReadOnlyList<CompletionItem>?> Asked(string marked)
    {
        var (text, at) = Cursor(marked);
        // One editor for them all: what is asked after the first is answered the way an editor's typing is, without
        // waiting for the project to be looked at again.
        if (_editor == null)
        {
            _editor = new SessionTests.Editor(_root, null, new ProjectSnapshot(Path.Combine(_root, "App.csproj"), GeneratorTests.ReferencePaths(),
                [Path.Combine(_root, "Models", "Item.cs")], [Path.Combine(_root, "Views", "Page.arazor"), Path.Combine(_root, "Views", "Counter.arazor")],
                new ProjectOptions("App", "latest", "enable", ["DEBUG", "TRACE"])));
            _editor.Open("Views/Counter.arazor", Counter);
            _editor.Open("Views/Page.arazor", text);
            await _editor.SettleAsync();
        }
        else
        {
            _editor.Replace("Views/Page.arazor", text);
        }
        return await _editor.CompleteAsync("Views/Page.arazor", at);
    }

    private async Task<IReadOnlyList<CompletionItem>> Offered(string marked) => await Asked(marked) ?? [];

    private static string[] Labels(IReadOnlyList<CompletionItem> items) => items.Select(item => item.Label).ToArray();

    private static CompletionItem One(IReadOnlyList<CompletionItem> items, string label) => Assert.Single(items, item => item.Label == label);

    private static int At(IReadOnlyList<CompletionItem> items, string label) => Labels(items).ToList().IndexOf(label);

    // --- what a @using line names ---

    [Fact]
    public async Task A_line_is_completed_while_all_but_it_is_cut_out_of_the_file()
    {
        // A new file, its first line being written: there is no markup yet, and the file's class is not made.
        const string marked = "@using Sys|";
        var offset = marked.IndexOf('|');
        var text = marked.Remove(offset, 1);
        var (spot, code) = Spotter.Read(text, offset);
        Assert.Null(spot);
        Assert.Equal(CodeKind.Using, code?.Kind);
        Assert.NotNull(Usings.Typing(text, offset, null));

        // Asked at once, with the file as it was at hand: its root element, closed, stands where the file no longer reaches.
        await Asked("<StackPanel>\n</StackPanel>\n\n@code {\n    |\n}\n");
        var cut = Labels(await Asked(marked) ?? []);
        Assert.True(cut.SequenceEqual(["System"]), string.Join(", ", cut));
    }

    [Fact]
    public async Task Behind_the_keyword_come_the_namespaces_the_project_knows_its_own_first()
    {
        var items = await Offered(AtSign);
        var labels = Labels(items);

        // The project's own — its C# declares App and App.Models, its components App.Views — before the rest; each by name.
        Assert.True(At(items, "App") < At(items, "System"), string.Join(", ", labels));
        foreach (var name in new[] { "System", "Avalonia", "Arazor" }) Assert.Contains(name, labels);
        Assert.Equal(9, One(items, "System").Kind);
        Assert.DoesNotContain(items, item => item.Label.Contains('.', StringComparison.Ordinal));
        // That a type can be named too is said, and is the first thing in the list.
        Assert.Equal("static", labels[0]);
        Assert.Equal(14, One(items, "static").Kind);
        Assert.Contains("@using static", One(items, "static").Documentation, StringComparison.Ordinal);

        // Nothing is typed: the name goes in where the cursor is, behind the space that is there.
        var system = One(items, "System");
        Assert.Equal(TextRange.Of(Cursor(AtSign).At), system.Range);
        Assert.Equal("System", system.Text);
        Assert.Empty(system.Additional);
        // Right behind the keyword, where no space is: the name is written after one.
        Assert.Equal(" System", One(await Offered("@using|\n\n" + Blank), "System").Text);
        Assert.Equal(" static ", One(await Offered("@using|\n\n" + Blank), "static").Text);
        // Between spaces and a name written already: in the place of its first part, which is what stands where the cursor is.
        var spaces = One(await Offered("@using  |  System.Text\n\n" + Blank), "Avalonia");
        Assert.Equal(Written("@using  |  System.Text\n\n" + Blank, "System"), spaces.Range);
    }

    [Fact]
    public async Task What_is_chosen_takes_the_place_of_the_part_being_written_whole()
    {
        // The part typed so far.
        var system = One(await Offered("@using Sys|\n\n" + Blank), "System");
        Assert.Equal(Written("@using Sys|\n\n" + Blank, "Sys"), system.Range);
        Assert.Equal("System", system.Text);
        // Only what is typed is the beginning of: "Sys" is not the beginning of "static".
        Assert.DoesNotContain(await Offered("@using Sys|\n\n" + Blank), item => item.Label == "static");

        // The rest of the part, written around the cursor: it is the part that is chosen for.
        const string around = "@using Sys|tem.Text\n\n" + Blank;
        Assert.Equal((Written(around, "Sys", "tem"), "System"), (One(await Offered(around), "System").Range, One(await Offered(around), "System").Text));
        // Whatever the case it was typed in.
        const string upper = "@using Sys|TEM.Text\n\n" + Blank;
        Assert.Equal(Written(upper, "Sys", "TEM"), One(await Offered(upper), "System").Range);

        // Behind a dot, what the namespace holds, the project's own too.
        var systemDot = await Offered("@using System.|\n\n" + Blank);
        foreach (var name in new[] { "Collections", "Linq", "Text", "Threading" }) Assert.Contains(name, Labels(systemDot));
        var linq = One(systemDot, "Linq");
        Assert.Equal(TextRange.Of(Cursor("@using System.|\n\n" + Blank).At), linq.Range);
        Assert.Equal("Linq", linq.Text);
        // A type is not written in a plain @using.
        Assert.DoesNotContain(systemDot, item => item.Label == "Math");
        Assert.Equal(new[] { "Models", "Views" }, Labels(await Offered("@using App.|\n\n" + Blank)));
        // What is typed is the beginning of the part, not of the whole name: "Coll" is "Collections", not "Collections.Generic".
        const string collections = "@using System.Coll|ections\n\n" + Blank;
        Assert.Equal(new[] { "Collections" }, Labels(await Offered(collections)));
        Assert.Equal(Written(collections, "Coll", "ections"), One(await Offered(collections), "Collections").Range);
        // Whatever the case of what stands before the dot.
        Assert.Contains("Linq", Labels(await Offered("@using system.|\n\n" + Blank)));
    }

    [Fact]
    public async Task After_static_and_after_the_equals_of_an_alias_a_type_can_be_written_too()
    {
        var system = await Offered("@using static System.|\n\n" + Blank);
        // The types of the namespace, and its namespaces as well: "@using static System.Linq.Enumerable".
        var math = One(system, "Math");
        Assert.Equal(("System.Math", 7), (math.Detail, math.Kind));
        Assert.Contains("Linq", Labels(system));
        Assert.Equal(TextRange.Of(Cursor("@using static System.|\n\n" + Blank).At), math.Range);
        // There being few, what each is about comes with it.
        Assert.Contains("class System.Math", math.Documentation, StringComparison.Ordinal);
        Assert.Null(math.Key);

        var alias = await Offered("@using Short = App.Mod|\n\n" + Blank);
        var models = One(alias, "Models");
        Assert.Equal(Written("@using Short = App.Mod|\n\n" + Blank, "Mod"), models.Range);
        Assert.Equal("Models", models.Text);
        // The project's types, and what other assemblies show.
        Assert.Contains("Item", Labels(await Offered("@using Short = App.Models.|\n\n" + Blank)));
        Assert.Contains("Button", Labels(await Offered("@using Short = Avalonia.Controls.|\n\n" + Blank)));

        // The name an alias goes by is nothing to suggest; nor behind the name it names.
        Assert.Null(await Asked("@using Sho|rt = App.Models\n\n" + Blank));
        Assert.Null(await Asked("@using Short | = App.Models\n\n" + Blank));
    }

    [Fact]
    public async Task A_namespace_line_names_namespaces_only()
    {
        var items = await Offered("@namespace |\n\n" + Blank);
        Assert.DoesNotContain(items, item => item.Label is "static" or "Math");
        Assert.True(At(items, "App") < At(items, "System"), string.Join(", ", Labels(items)));
        Assert.Equal(new[] { "Models", "Views" }, Labels(await Offered("@namespace App.|\n\n" + Blank)));
    }

    [Fact]
    public async Task A_line_is_ended_the_way_the_file_s_ones_are()
    {
        // The file's lines end with nothing, as the README writes them: so does the one written here.
        Assert.Equal("Text", One(await Offered("@using System.Tex|\n\n" + Blank), "Text").Text);
        Assert.Equal("Text", One(await Offered("@using System.Tex|\n@using App.Models\n\n" + Blank), "Text").Text);

        // Where they end with a ";", it comes with the name.
        var ended = One(await Offered("@using System.Linq;\n@using System.Tex|\n\n" + Blank), "Text");
        Assert.Equal("Text;", ended.Text);
        Assert.Empty(ended.Additional);
        // Behind the last ";", when the part chosen is not the last one of the name.
        var first = One(await Offered("@using System.Linq;\n@using Sys|tem.Text\n\n" + Blank), "System");
        Assert.Equal("System", first.Text);
        var semicolon = Assert.Single(first.Additional);
        Assert.Equal(";", semicolon.Text);
        Assert.Equal(Behind("@using System.Linq;\n@using Sys|tem.Text\n\n" + Blank, "tem.Text"), semicolon.Range);
        // What the line has already stays where it is.
        Assert.Equal("Text", One(await Offered("@using System.Tex|;\n\n" + Blank), "Text").Text);
        Assert.Equal("Text", One(await Offered("@using System.Tex|;\n@using System.Linq\n\n" + Blank), "Text").Text);
        Assert.Equal("Text", One(await Offered("@using System.Tex|  ;\n\n" + Blank), "Text").Text);
    }

    [Theory]
    [InlineData("@|using System.Linq\n\n<StackPanel />\n")]
    [InlineData("@usi|ng System.Linq\n\n<StackPanel />\n")]
    [InlineData("@using System.Linq;|\n\n<StackPanel />\n")]
    [InlineData("@using System.Linq\n|\n<StackPanel />\n")]
    [InlineData("@accessibility |public\n\n<StackPanel />\n")]
    [InlineData("@using System.Linq @* a note *@|\n\n<StackPanel />\n")]
    [InlineData("@using zz|\n\n<StackPanel />\n")]
    [InlineData("@using System.Zz|\n\n<StackPanel />\n")]
    public async Task Where_no_name_is_being_written_nothing_is_offered(string marked) => Assert.Null(await Asked(marked));

    [Fact]
    public async Task A_using_behind_a_root_that_closes_itself_is_read_like_one_at_the_top()
    {
        // The parser takes a directive behind the root element too, and this one has no closing tag to look behind.
        const string marked = "<StackPanel />\n@using System.Tex|\n";
        Assert.Equal("Text", One(await Offered(marked), "Text").Text);
        var hover = await _editor!.HoverAsync("Views/Page.arazor", 1, 10);
        Assert.NotNull(hover);
        Assert.Contains("namespace", hover.Markdown, StringComparison.Ordinal);
    }

    // --- a type that is not in scope ---

    [Fact]
    public async Task A_type_that_is_not_in_scope_is_offered_with_the_line_that_brings_it_in_scope()
    {
        const string marked = "<StackPanel>\n    <TextBlock Text=\"@Stri|\" />\n</StackPanel>\n";
        var items = await Offered(marked);
        var builder = One(items, "StringBuilder");

        // Told by where it is, as the types in scope are; and after them all, for it is not in scope.
        Assert.Equal(("System.Text.StringBuilder", 7), (builder.Detail, builder.Kind));
        Assert.StartsWith("8", builder.SortText, StringComparison.Ordinal);
        var ordered = items.ToList();
        Assert.Equal(ordered.FindLastIndex(item => !item.SortText.StartsWith("8", StringComparison.Ordinal)) + 1,
            ordered.FindIndex(item => item.SortText.StartsWith("8", StringComparison.Ordinal)));
        // The name goes where the typed letters are; the line at the top of the file, there being no @using in it.
        Assert.Equal(Written(marked, "Stri"), builder.Range);
        Assert.Equal("StringBuilder", builder.Text);
        var line = Assert.Single(builder.Additional);
        Assert.Equal(TextRange.Of(new TextPosition(0, 0)), line.Range);
        Assert.Equal("@using System.Text\n", line.Text);
        // The list comes without what it is about; asked, that comes, and with it what choosing the item writes.
        Assert.Null(builder.Documentation);
        var about = (await _editor!.DescribeAsync(builder.Key!))!;
        Assert.Contains("class System.Text.StringBuilder", about, StringComparison.Ordinal);
        Assert.EndsWith("**接受后在本文件顶部加一行** `@using System.Text`。", about, StringComparison.Ordinal);

        // An item of the list that is in scope writes nothing but itself.
        var math = One(await Offered(Page("<TextBlock Text=\"@Mat|\" />")), "Math");
        Assert.Empty(math.Additional);
        Assert.DoesNotContain((await _editor.DescribeAsync(math.Key!))!, "接受后", StringComparison.Ordinal);

    }

    [Fact]
    public async Task A_type_that_is_not_in_scope_comes_once_three_letters_are_typed()
    {
        // Less: every list would be full of them.
        Assert.DoesNotContain(await Offered(Page("<TextBlock Text=\"@St|\" />")), item => item.SortText.StartsWith("8", StringComparison.Ordinal));
        // The rest of the word, written around the cursor, goes with what is chosen, as for what is in scope.
        Assert.Equal(Written(Page("<TextBlock Text=\"@Stri|zz\" />"), "Stri", "zz"), One(await Offered(Page("<TextBlock Text=\"@Stri|zz\" />")), "StringBuilder").Range);

        var outside = (await Offered(Page("<TextBlock Text=\"@Str|\" />"))).Where(item => item.SortText.StartsWith("8", StringComparison.Ordinal)).ToList();
        Assert.InRange(outside.Count, 1, 40);
        // The shorter names first, among what is neither the project's own nor typed exactly as it is named — all of these are.
        var lengths = outside.Select(item => item.Label.Length).ToArray();
        Assert.Equal(lengths.OrderBy(length => length).ToArray(), lengths);
        Assert.StartsWith("800", outside[0].SortText, StringComparison.Ordinal);

        // The project's own first, and typed as it is named before another way of typing it.
        var item = One(await Offered(Page("<TextBlock Text=\"@Ite|\" />")), "Item");
        Assert.Equal(("App.Models.Item", "800Item"), (item.Detail, item.SortText));
        Assert.Equal("@using App.Models\n", Assert.Single(item.Additional).Text);

        // In @code, where a type is written.
        var inCode = One(await Offered(In("private Stri| words;")), "StringBuilder");
        Assert.Equal(Written(In("private Stri| words;"), "Stri"), inCode.Range);
        Assert.Equal("@using System.Text\n", Assert.Single(inCode.Additional).Text);
        // After "new": what can be made, from outside as from what is in scope.
        Assert.Contains("StringBuilder", Labels(await Offered(In("private void Enter() {\n        var words = new Stri|"))));
        Assert.DoesNotContain(await Offered(In("private void Enter() {\n        var x = new IDis|")), item => item.Label == "IDisposable");
    }

    [Fact]
    public async Task Once_a_type_is_in_scope_it_is_offered_as_the_others_are()
    {
        var marked = "@using System.Text\n\n" + Page("<TextBlock Text=\"@Stri|\" />");
        var builder = One(await Offered(marked), "StringBuilder");
        Assert.Equal(("System.Text.StringBuilder", "5StringBuilder"), (builder.Detail, builder.SortText));
        Assert.Empty(builder.Additional);
        Assert.DoesNotContain((await _editor!.DescribeAsync(builder.Key!))!, "接受后", StringComparison.Ordinal);
        // The namespace of the project's own type as well.
        Assert.Empty(One(await Offered("@using App.Models\n\n" + Page("<TextBlock Text=\"@Ite|\" />")), "Item").Additional);
    }

    [Fact]
    public async Task The_line_goes_behind_the_last_using_of_the_file_and_ends_as_its_lines_do()
    {
        const string marked = "@using System.Linq\n@using App.Models\n\n<StackPanel />\n\n@code {\n    private Stri| words;\n}\n";
        var line = Assert.Single(One(await Offered(marked), "StringBuilder").Additional);
        // Behind the last @using, on the empty line before the markup.
        Assert.Equal((TextRange.Of(new TextPosition(2, 0)), "@using System.Text\n"), (line.Range, line.Text));

        Assert.Equal("@using System.Text;\n", Assert.Single(One(await Offered("@using System.Linq;\n@using App.Models;\n\n<StackPanel />\n\n@code {\n    private Stri| words;\n}\n"), "StringBuilder").Additional).Text);
        // One line of the file has it: the line written here has it too.
        Assert.Equal("@using System.Text;\n", Assert.Single(One(await Offered("@using System.Linq\n@using App.Models;\n\n<StackPanel />\n\n@code {\n    private Stri| words;\n}\n"), "StringBuilder").Additional).Text);
        // The last line of a file with no line break behind it: the line is given one.
        Assert.Equal("@using System.Text\n", Assert.Single(One(await Offered("@using System.Linq\n@using App.Models\n\n<StackPanel />\n\n@code {\n    private Stri| words;\n}"), "StringBuilder").Additional).Text);

        // Behind a @namespace, which is no @using: at the top of the file, before it.
        const string namespaced = "@namespace App.Views\n\n<StackPanel />\n\n@code {\n    private Stri| words;\n}\n";
        var before = Assert.Single(One(await Offered(namespaced), "StringBuilder").Additional);
        Assert.Equal((TextRange.Of(new TextPosition(0, 0)), "@using System.Text\n"), (before.Range, before.Text));

        // The line break the file is written with.
        const string crlf = "@using System.Linq\r\n\r\n<StackPanel />\r\n\r\n@code {\r\n    private Stri| words;\r\n}\r\n";
        var windows = Assert.Single(One(await Offered(crlf), "StringBuilder").Additional);
        Assert.Equal((TextRange.Of(new TextPosition(1, 0)), "@using System.Text\r\n"), (windows.Range, windows.Text));
    }

    // --- a control that is not in scope, written as a tag ---

    [Fact]
    public async Task A_control_whose_namespace_is_not_in_scope_is_offered_as_a_tag_with_the_line_that_brings_it_in_scope()
    {
        // What the README tells to import by hand: "Shapes", which no file sees.
        const string marked = "<StackPanel>\n    <Ell| /></StackPanel>\n";
        var ellipse = One(await Offered(marked), "Ellipse");
        Assert.Equal((7, "Avalonia.Controls.Shapes"), (ellipse.Kind, ellipse.Detail));
        // Behind the components and the controls in scope.
        Assert.StartsWith("3Ellipse", ellipse.SortText, StringComparison.Ordinal);
        Assert.True(At(await Offered(marked), "Ellipse") > At(await Offered(marked), "StackPanel"), string.Join(", ", Labels(await Offered(marked))));
        Assert.Equal("Ellipse", ellipse.Text);
        Assert.Equal(Written("<StackPanel>\n    <Ell| /></StackPanel>\n", "Ell"), ellipse.Range);
        // A tag whose ">" is not typed yet comes as a pair, as the others do.
        Assert.Equal("Ellipse>$0</Ellipse>", One(await Offered("<StackPanel>\n    <Ell|\n</StackPanel>\n"), "Ellipse").Text);
        var line = Assert.Single(ellipse.Additional);
        Assert.Equal((TextRange.Of(new TextPosition(0, 0)), "@using Avalonia.Controls.Shapes\n"), (line.Range, line.Text));
        Assert.EndsWith("**接受后在本文件顶部加一行** `@using Avalonia.Controls.Shapes`。", ellipse.Documentation, StringComparison.Ordinal);

        // A name the file sees already is the tag it is: nothing else is offered for it.
        var stack = One(await Offered("<StackPanel>\n    <Sta|ckPanel /></StackPanel>\n"), "StackPanel");
        Assert.Equal("Avalonia.Controls", stack.Detail);
        Assert.Empty(stack.Additional);
        // Less than three letters: the list would be long, of names from every assembly.
        Assert.DoesNotContain(await Offered("<StackPanel>\n    <El| /></StackPanel>\n"), item => item.Additional.Count > 0);
    }
}
