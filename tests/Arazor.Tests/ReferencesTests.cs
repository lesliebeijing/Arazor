using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Arazor.LanguageServer;
using Arazor.LanguageServer.Projects;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// Where else a name is written in the project (<see cref="References"/>): the markup of every .arazor file is walked,
/// and the C# the user wrote is searched by the compiler's own search. Always said in the files' own characters, each
/// place once. The projects are made up here, as in the definition tests; only the asked file is open, the others are
/// read from disk as the editor would.
/// </summary>
public sealed class ReferencesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "arazor-references-" + Guid.NewGuid().ToString("N"), "App");

    private const string Item = """
        namespace App.Models;

        public record Item(string Key, string Title);
        """;

    private const string Counter = """
        <Border Child="@ChildContent()" />

        @code {
            [Param] public int Step { get; set; }
            [Param] public Action? OnTick { get; set; }
            [Param] public System.Func<Avalonia.Controls.Control>? ChildContent { get; set; }
            private int taps;
            private void Bump() { taps++; Step = taps; }
        }
        """;

    private const string Host = """
        @using App.Models

        <StackPanel>
            <Counter Step="1" @onTick="Tick">
                <TextBlock Text="a" />
            </Counter>
            <Counter Step="2" />
            <TextBox @bind-Text="note" />
            @foreach (var item in Items)
            {
                <CheckBox @key="item.Key" Content="@item.Title" />
            }
            <TextBlock Text="b" />
            @switch (Tab)
            {
                case 0:
                    <TextBlock Text="c" />
                    break;
            }
        </StackPanel>

        @code {
            public System.Collections.Generic.List<Item> Items { get; } = [];
            public int Tab;
            private string note = "";
            private void Tick() { Tab++; }
            private Counter New() => new Counter { Step = 3 };
        }
        """;

    // A property of the component, read from C#.
    private const string Reader = """
        public static class Reader
        {
            public static int Of(App.Views.Counter counter) => counter.Step;
        }
        """;

    private static readonly TextRange FileStart = TextRange.Of(new TextPosition(0, 0));

    /// <summary>Where a component is declared: its file, from its first line.</summary>
    private ReferencePlace Component => new(Full("Views/Counter.arazor"), FileStart, true);

    /// <summary>The exact place of the first time a piece of text is in a text.</summary>
    private static TextRange Spot(string text, string piece) => DocumentText.Create(text).RangeOf(text.IndexOf(piece, StringComparison.Ordinal), piece.Length);

    public ReferencesTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Views"));
        Directory.CreateDirectory(Path.Combine(_root, "Models"));
        File.WriteAllText(Path.Combine(_root, "App.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        File.WriteAllText(Path.Combine(_root, "Models", "Item.cs"), Item);
        File.WriteAllText(Path.Combine(_root, "Views", "Counter.arazor"), Counter);
        File.WriteAllText(Path.Combine(_root, "Reader.cs"), Reader);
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

    private ReferencePlace In(string path, TextRange range, bool declaration = false) => new(Full(path), range, declaration);

    /// <summary>Every time a name is written as a word of its own, in the order the text has them.</summary>
    private static TextRange[] Written(string text, string name) => [.. SessionTests.Written(text, name)];

    /// <summary>The cursor on the first character of the n-th time a name is written as a word of its own.</summary>
    private static TextPosition On(string text, string name, int occurrence = 1) => SessionTests.Written(text, name)[occurrence - 1].Start;

    private async Task<SessionTests.Editor> Opened()
    {
        var editor = new SessionTests.Editor(_root, null, new ProjectSnapshot(Full("App.csproj"), GeneratorTests.ReferencePaths(), [Full("Models/Item.cs"), Full("Reader.cs")],
            [Full("Views/Counter.arazor")], new ProjectOptions("App", "latest", "enable", ["DEBUG", "TRACE"])));
        editor.Open("Views/Host.arazor", Host);
        await editor.SettleAsync();
        Assert.Empty(editor.Last("Views/Host.arazor").Diagnostics);
        return editor;
    }

    private static Task<System.Collections.Generic.IReadOnlyList<ReferencePlace>?> Where(SessionTests.Editor editor, string name, int occurrence = 1, bool withDeclaration = true)
        => editor.ReferencesAsync("Views/Host.arazor", On(Host, name, occurrence), withDeclaration);

    private ReferencePlace[] InHost(string name) => Written(Host, name).Select(range => In("Views/Host.arazor", range)).ToArray();

    private ReferencePlace[] In(string file, string text, string name, int declaration = 0)
        => [.. SessionTests.Written(text, name).Select((range, index) => new ReferencePlace(Full(file), range, index + 1 == declaration))];

    // --- markup: a tag, an attribute ---

    [Fact]
    public async Task A_component_tag_is_every_tag_of_it_in_the_markup_and_in_the_C_sharp()
    {
        using var editor = await Opened();

        // Both start tags, the closing one, in @code what it is declared as and made into — and in C#, where it is named.
        var tags = InHost("Counter");
        Assert.Equal(5, tags.Length);
        var read = In("Reader.cs", Reader, "Counter");
        Assert.Equal<ReferencePlace>([.. read, Component, .. tags], await Where(editor, "Counter", 3));
        Assert.Equal<ReferencePlace>([.. read, .. tags], await Where(editor, "Counter", 3, withDeclaration: false));

        // The closing tag is the same name as the start tag.
        Assert.Equal<ReferencePlace>([.. read, Component, .. tags], await Where(editor, "Counter", 2));
    }

    [Fact]
    public async Task An_attribute_of_a_component_is_its_declaration_every_attribute_of_it_and_what_C_sharp_sets()
    {
        using var editor = await Opened();

        // In the component: where it is declared, and where its own C# sets it. In this file: on both uses, and in an
        // initializer. In a .cs file: where it is read.
        Assert.Equal<ReferencePlace>([.. In("Reader.cs", Reader, "Step"), .. In("Views/Counter.arazor", Counter, "Step", 1), .. InHost("Step")], await Where(editor, "Step", 2));
        Assert.Equal(3, InHost("Step").Length);
    }

    [Fact]
    public async Task The_get_and_set_of_a_property_are_no_places_of_its_name()
    {
        using var editor = await Opened();

        // A property whose accessors are written as they are, not made anew for [Param]: declared here, and written in
        // the condition of the loop. The "get" of the declaration is how it is declared, not a place of the name.
        Assert.Equal<ReferencePlace>(In("Views/Host.arazor", Host, "Items", 2), await Where(editor, "Items", 1));
    }

    [Fact]
    public async Task A_callback_of_a_component_is_the_property_of_it_that_it_stands_for()
    {
        using var editor = await Opened();

        // "@onTick" on a component is the property OnTick of it, as the hover says.
        Assert.Equal<ReferencePlace>([.. In("Views/Counter.arazor", Counter, "OnTick", 1), .. InHost("@onTick")], await Where(editor, "onTick"));
    }

    [Fact]
    public async Task An_attribute_of_a_control_is_every_attribute_that_is_that_property()
    {
        using var editor = await Opened();

        // Text is written here four times: on three TextBlocks, and in the "@bind-Text" of a TextBox.
        var text = InHost("Text");
        Assert.Equal(4, text.Length);

        // It is declared in an assembly, which is no place to go to: only where it is written here. The Text of a
        // TextBlock is not the Text of a TextBox.
        Assert.Equal<ReferencePlace>([text[0], text[2], text[3]], await Where(editor, "Text", 1));
        Assert.Equal<ReferencePlace>([text[1]], await Where(editor, "Text", 2));
    }

    [Fact]
    public async Task A_tag_of_a_control_is_every_tag_of_it()
    {
        using var editor = await Opened();

        Assert.Equal<ReferencePlace>(InHost("StackPanel"), await Where(editor, "StackPanel"));
    }

    // --- the C# the user wrote ---

    [Fact]
    public async Task A_member_declared_in_code_is_wherever_the_C_sharp_writes_it()
    {
        using var editor = await Opened();

        // Switched on in the markup; declared, then incremented, in @code.
        Assert.Equal<ReferencePlace>(In("Views/Host.arazor", Host, "Tab", 2), await Where(editor, "Tab"));
    }

    [Fact]
    public async Task The_item_of_a_foreach_is_where_it_is_declared_and_everywhere_the_loop_writes_it()
    {
        using var editor = await Opened();

        // In the key of the row and in its content.
        Assert.Equal<ReferencePlace>(In("Views/Host.arazor", Host, "item", 1), await Where(editor, "item", 2));
        // From its declaration just the same.
        Assert.Equal(await Where(editor, "item", 2), await Where(editor, "item", 1));
    }

    [Fact]
    public async Task What_a_binding_reads_and_writes_is_one_place()
    {
        using var editor = await Opened();

        // The target of a binding is in the code made of the file twice, once to read and once to write: it is written once.
        Assert.Equal<ReferencePlace>(In("Views/Host.arazor", Host, "note", 2), await Where(editor, "note"));
    }

    [Fact]
    public async Task A_type_declared_in_C_sharp_is_its_declaration_and_what_writes_it()
    {
        using var editor = await Opened();

        Assert.Equal<ReferencePlace>([.. In("Models/Item.cs", Item, "Item", 1), .. InHost("Item")], await Where(editor, "Item"));
        Assert.Single(InHost("Item"));
    }

    [Fact]
    public async Task A_namespace_in_a_using_line_is_the_line_and_its_declaration_in_C_sharp()
    {
        using var editor = await Opened();

        var on = On(Host, "App.Models") with { Character = 11 };
        // The compiler says a namespace is declared at its last name: "Models", in "namespace App.Models;".
        Assert.Equal<ReferencePlace>([new(Full("Models/Item.cs"), Spot(Item, "Models"), true), .. InHost("App.Models")], await editor.ReferencesAsync("Views/Host.arazor", on, true));

        // On a part of the name, it is that part's namespace: "App" is declared in C#, and written in C#, where a type
        // of it is named whole; named by no line whole.
        Assert.Equal([In("Models/Item.cs", Item, "App", 1)[0], In("Reader.cs", Reader, "App")[0]], await editor.ReferencesAsync("Views/Host.arazor", On(Host, "App.Models"), true));
    }

    [Fact]
    public async Task What_names_nothing_has_no_places()
    {
        using var editor = await Opened();

        var literal = SessionTests.At(Host, "Text=\"a\"");
        Assert.Null(await editor.ReferencesAsync("Views/Host.arazor", literal with { Character = literal.Character + 6 }));
        Assert.Null(await editor.HighlightsAsync("Views/Host.arazor", literal with { Character = literal.Character + 6 }));
    }

    // --- what one file writes: the marks the editor makes ---

    [Fact]
    public async Task The_marks_of_one_file_are_the_places_in_that_file()
    {
        using var editor = await Opened();

        // The declaration is in another file here, and is not among the marks.
        Assert.Equal(Written(Host, "Step"), await editor.HighlightsAsync("Views/Host.arazor", On(Host, "Step", 2)));
        Assert.Equal(Written(Host, "item"), await editor.HighlightsAsync("Views/Host.arazor", On(Host, "item", 1)));
    }

    // --- the rules of a @style block ---

    [Fact]
    public async Task A_tag_in_a_rule_of_a_style_block_is_a_use_of_it_too()
    {
        // The page as it is in the other tests, with rules over two of its controls.
        const string ruled = Host + "\n\n@style {\n    <Counter Background=\"Red\" />\n    <Button Padding=\"1,2\" />\n}";
        using var editor = new SessionTests.Editor(_root, null, new ProjectSnapshot(Full("App.csproj"), GeneratorTests.ReferencePaths(), [Full("Models/Item.cs"), Full("Reader.cs")],
            [Full("Views/Counter.arazor")], new ProjectOptions("App", "latest", "enable", ["DEBUG", "TRACE"])));
        editor.Open("Views/Host.arazor", ruled);
        await editor.SettleAsync();
        Assert.Empty(editor.Last("Views/Host.arazor").Diagnostics);

        // The tag of the rule is among the tags; what a rule selects by, Classes and Name, names no property.
        var counters = await editor.ReferencesAsync("Views/Host.arazor", On(ruled, "Counter"), true);
        Assert.Equal([.. In("Reader.cs", Reader, "Counter"), Component, .. In("Views/Host.arazor", ruled, "Counter")], counters!.Where(place => !place.Declaration || place == Component));
        var padding = await editor.ReferencesAsync("Views/Host.arazor", On(ruled, "Padding"), false);
        Assert.Equal(Written(ruled, "Padding").Select(range => In("Views/Host.arazor", range)), padding);
    }

}
