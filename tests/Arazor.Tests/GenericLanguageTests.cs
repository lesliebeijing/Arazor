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
/// What the language service does with a component that has type parameters (<c>@typeparam</c>): the tag hovers as the
/// generic class, what the tag gives for a type parameter (<c>T="int"</c>) hovers as that parameter, goes to where it is
/// declared and is found among the places that name it; behind the tag's name the parameters come as attributes, and
/// behind one of them the types the file can name; a use whose argument cannot be told is said at the tag.
/// The cursor stands where "|" does in the text of each case; it is not part of the text.
/// </summary>
public sealed class GenericLanguageTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "arazor-generic-" + Guid.NewGuid().ToString("N"), "App");
    private SessionTests.Editor? _editor;

    private const string Item = """
        namespace App.Models;

        public record Item(string Title);
        """;

    private const string Cell = """
        @typeparam T

        <TextBlock Text="@Text" />

        @code {
            [Param] public T? Value { get; set; }
            [Derived] public string Text => Value?.ToString() ?? "";
        }
        """;

    private const string Cells = """
        @using App.Models

        <StackPanel>
            <Cell T="int" Value="@Count" />
            <Cell T="Item" Value="@Selected" />
            <Cell Value="@Caption" />
        </StackPanel>

        @code {
            [State] public int Count = 3;
            [State] public Item Selected = new("one");
            [State] public string Caption = "three";
        }
        """;

    public GenericLanguageTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Views"));
        Directory.CreateDirectory(Path.Combine(_root, "Models"));
        File.WriteAllText(Path.Combine(_root, "App.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        File.WriteAllText(Path.Combine(_root, "Models", "Item.cs"), Item);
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

    /// <summary>Where the first character of a piece of text is: an attribute's name of one letter, as "T" in "T=\"int\"".</summary>
    private static TextRange First(string text, string piece)
    {
        var start = Spot(text, piece).Start;
        return new TextRange(start, start with { Character = start.Character + 1 });
    }

    /// <summary>The places sorted by where they are, to compare sets of them.</summary>
    private static (string Path, int Line, int Character, bool Declaration)[] Places(IEnumerable<ReferencePlace> places)
        => places.Select(place => (place.Path, place.Range.Start.Line, place.Range.Start.Character, place.Declaration))
            .OrderBy(place => place.Path, StringComparer.Ordinal).ThenBy(place => place.Line).ThenBy(place => place.Character).ToArray();

    private static ReferencePlace In(string path, TextRange range, bool declaration = false) => new(path, range, declaration);

    private static (string Text, TextPosition At) Cursor(string marked)
    {
        var offset = marked.IndexOf('|');
        Assert.True(offset >= 0, "The text says nowhere where the cursor is.");
        var text = marked.Remove(offset, 1);
        return (text, DocumentText.Create(text).PositionAt(offset));
    }

    private SessionTests.Editor Editor()
        => _editor ??= new SessionTests.Editor(_root, null, new ProjectSnapshot(Full("App.csproj"), GeneratorTests.ReferencePaths(), [Full("Models/Item.cs")],
            [Full("Views/Cell.arazor"), Full("Views/Cells.arazor")], new ProjectOptions("App", "latest", "enable", ["DEBUG", "TRACE"])));

    /// <summary>Both files open, said of nothing. The editor is the class's to close.</summary>
    private async Task<SessionTests.Editor> Opened()
    {
        var editor = Editor();
        editor.Open("Views/Cell.arazor", Cell);
        editor.Open("Views/Cells.arazor", Cells);
        await editor.SettleAsync();
        Assert.Empty(editor.Last("Views/Cell.arazor").Diagnostics);
        Assert.Empty(editor.Last("Views/Cells.arazor").Diagnostics);
        return editor;
    }

    private async Task<IReadOnlyList<CompletionItem>?> Asked(string marked)
    {
        var (text, at) = Cursor(marked);
        // One editor for them all: what is asked after the first is answered the way an editor's typing is.
        var editor = _editor == null ? await Opened() : _editor;
        editor.Replace("Views/Cells.arazor", text);
        return await editor.CompleteAsync("Views/Cells.arazor", at);
    }

    private async Task<IReadOnlyList<CompletionItem>> Offered(string marked) => await Asked(marked) ?? [];

    private static string[] Labels(IReadOnlyList<CompletionItem> items) => items.Select(item => item.Label).ToArray();

    private static CompletionItem One(IReadOnlyList<CompletionItem> items, string label) => Assert.Single(items, item => item.Label == label);

    // --- what a name is, and where it is declared ---

    [Fact]
    public async Task The_tag_is_hovered_as_the_generic_class_and_what_it_gives_for_a_type_parameter_as_that_parameter()
    {
        var editor = await Opened();

        var tag = await editor.HoverAsync("Views/Cells.arazor", On(Cells, "<Cell").Line, On(Cells, "<Cell").Character + 2);
        Assert.NotNull(tag);
        Assert.Contains("class App.Views.Cell<T>", tag.Markdown, StringComparison.Ordinal);

        // The attribute that gives the type: the parameter it gives it to, and the type itself where it is declared.
        var given = await editor.HoverAsync("Views/Cells.arazor", On(Cells, "T=\"int\"").Line, On(Cells, "T=\"int\"").Character);
        Assert.NotNull(given);
        Assert.Contains("类型参数", given.Markdown, StringComparison.Ordinal);
        Assert.Contains("Cell<T>", given.Markdown, StringComparison.Ordinal);
        Assert.Equal(First(Cells, "T=\"int\""), given.Range);
        var second = await editor.HoverAsync("Views/Cells.arazor", On(Cells, "T=\"Item\"").Line, On(Cells, "T=\"Item\"").Character);
        Assert.Contains("类型参数", second!.Markdown, StringComparison.Ordinal);

        // The parameter where the file declares it.
        var declared = await editor.HoverAsync("Views/Cell.arazor", 0, 11);
        Assert.NotNull(declared);
        Assert.Contains("类型参数", declared.Markdown, StringComparison.Ordinal);
        Assert.Equal(Spot(Cell, "T"), declared.Range);

        // Behind the attribute: where the parameter is declared.
        Assert.Equal([new DefinitionPlace(Full("Views/Cell.arazor"), Spot(Cell, "T"))], await editor.DefinitionAsync("Views/Cells.arazor", On(Cells, "T=\"int\"")));
        // What was given, asked of the file that declares it: the same place, it being the declaration.
        Assert.Equal([new DefinitionPlace(Full("Views/Cell.arazor"), Spot(Cell, "T"))], await editor.DefinitionAsync("Views/Cell.arazor", On(Cell, "@typeparam T") with { Character = 11 }));
    }

    // --- the places that name the type parameter ---

    [Fact]
    public async Task The_places_that_name_a_type_parameter_are_where_it_is_declared_used_and_given()
    {
        var editor = await Opened();

        // Asked of the declaration: the declaration, the parameter's use in @code, and every tag that gives it.
        var places = (await editor.ReferencesAsync("Views/Cell.arazor", On(Cell, "@typeparam T") with { Character = 11 }))!;
        Assert.Equal(Places([In(Full("Views/Cell.arazor"), Spot(Cell, "T"), true), In(Full("Views/Cell.arazor"), Spot(Cell, "T?")),
            In(Full("Views/Cells.arazor"), First(Cells, "T=\"int\"")), In(Full("Views/Cells.arazor"), First(Cells, "T=\"Item\""))]), Places(places));

        // Asked of what a tag gives: the same places. What one file writes: the attributes of that file.
        var fromTag = await editor.ReferencesAsync("Views/Cells.arazor", On(Cells, "T=\"int\""));
        Assert.Equal(Places(places), Places(fromTag!));
        var marks = await editor.HighlightsAsync("Views/Cells.arazor", On(Cells, "T=\"Item\""));
        Assert.Equal(2, marks!.Count);
        Assert.All(marks, mark => Assert.Equal(1, mark.End.Character - mark.Start.Character));
    }

    // --- what can be written ---

    [Fact]
    public async Task Behind_the_tag_s_name_come_its_type_parameters_and_behind_one_of_them_the_types_the_file_can_name()
    {
        var attributes = await Offered("@using App.Models\n\n<StackPanel>\n    <Cell | />\n</StackPanel>\n\n@code {\n}\n");
        var parameter = One(attributes, "T");
        Assert.Equal((10, "类型实参"), (parameter.Kind, parameter.Detail));
        Assert.Contains("类型参数", parameter.Documentation, StringComparison.Ordinal);
        // A parameter of the component as any other is there too.
        Assert.Contains("Value", Labels(attributes));
        Assert.True(Labels(attributes).ToList().IndexOf("T") < Labels(attributes).ToList().IndexOf("Value"), string.Join(", ", Labels(attributes)));

        var types = await Offered("@using App.Models\n\n<StackPanel>\n    <Cell T=\"|\" />\n</StackPanel>\n\n@code {\n}\n");
        // The project's own, and what the file sees of the framework's.
        Assert.Contains("Item", Labels(types));
        Assert.Contains("Int32", Labels(types));
        Assert.Contains("String", Labels(types));
        Assert.Equal(TextRange.Of(Cursor("@using App.Models\n\n<StackPanel>\n    <Cell T=\"|\" />\n</StackPanel>\n\n@code {\n}\n").At), One(types, "Item").Range);
        // Not a component with type parameters of its own: it could not be named by its name alone.
        Assert.DoesNotContain(types, item => item.Label == "Cell");

        // What is typed is the beginning of the name; the rest of it, written around the cursor, goes with what is chosen.
        const string around = "@using App.Models\n\n<StackPanel>\n    <Cell T=\"Ite|m\" />\n</StackPanel>\n\n@code {\n}\n";
        var whole = around.Replace("|", string.Empty, StringComparison.Ordinal);
        var item = One(await Offered(around), "Item");
        Assert.Equal(("Item", Spot(whole, "Item")), (item.Text, item.Range));
    }

    // --- what cannot be told, and renaming ---

    [Fact]
    public async Task What_cannot_be_told_is_said_at_the_tag()
    {
        var editor = Editor();
        editor.Open("Views/Cell.arazor", Cell);
        editor.Open("Views/Cells.arazor", Cells.Replace("<Cell Value=\"@Caption\" />", "<Cell />", StringComparison.Ordinal));
        await editor.SettleAsync();
        var untold = Cells.Replace("<Cell Value=\"@Caption\" />", "<Cell />", StringComparison.Ordinal);
        var said = editor.Last("Views/Cells.arazor").Diagnostics.Single(diagnostic => diagnostic.Id == "ARZ0018");
        Assert.Equal(new TextRange(On(untold, "<Cell />"), On(untold, "<Cell />") with { Character = On(untold, "<Cell />").Character + "<Cell".Length }), said.Range);
        Assert.Contains("推不出来", said.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_type_parameter_is_renamed_where_it_is_declared_used_and_given()
    {
        var editor = await Opened();

        var edits = (await editor.RenameAsync("Views/Cell.arazor", On(Cell, "@typeparam T") with { Character = 11 }, "TItem"))!;
        Assert.Equal(Cell.Replace("@typeparam T\n", "@typeparam TItem\n", StringComparison.Ordinal).Replace("public T? Value", "public TItem? Value", StringComparison.Ordinal), Applied(Cell, Change(edits, "Views/Cell.arazor")!));
        Assert.Equal(Cells.Replace("T=\"int\"", "TItem=\"int\"", StringComparison.Ordinal).Replace("T=\"Item\"", "TItem=\"Item\"", StringComparison.Ordinal), Applied(Cells, Change(edits, "Views/Cells.arazor")!));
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
