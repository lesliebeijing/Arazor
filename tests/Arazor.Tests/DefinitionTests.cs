using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Arazor.Generator;
using Arazor.LanguageServer;
using Arazor.LanguageServer.Projects;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// Where what the cursor is on is declared: a tag or an attribute from what the file was bound to, a name in the C# the
/// user wrote from the compilation it was checked in. Always said in the files' own characters. The projects are made
/// up here, as in the session tests.
/// </summary>
public sealed class DefinitionTests : IDisposable
{
    // A small project on disk, as a real one: its C# files are read from it.
    private readonly string _root = Path.Combine(Path.GetTempPath(), "arazor-definition-" + Guid.NewGuid().ToString("N"), "App");

    private const string Control = """
        using System;

        namespace App;

        public class MyButton : Avalonia.Controls.Button
        {
            /* 😀 */ public int Presses { get; set; }
            public event EventHandler? Pressed;
        }
        """;

    private const string Catalog = """
        // 😀 on a line of its own, before
        namespace App;

        public static class Catalog
        {
            /* 😀 */ public static string Title() => "目录";
        }
        """;

    private const string Worker = """
        namespace App;

        public static class Worker
        {
            public static int Add(int first, int second)
            {
                var total = first + second;
                return total;
            }
        }
        """;

    private const string Counter = """
        <TextBlock Text="@Step" />

        @code {
            [Param] public int Step { get; set; }
            [Param] public Action? OnTick { get; set; }
        }
        """;

    // A field of a class of the project, read and written from its property: a name in the project's own C# that is
    // neither a local nor a parameter.
    private const string Item = """
        namespace App;

        public class TodoItem
        {
            private string _title;

            // What it is called.
            public string Title
            {
                get => _title;
                set => _title = value;
            }
            public int Id { get; }

            public override string ToString() => "#" + Id + " " + Title;
        }
        """;

    private const string Page = """
        @using App

        <StackPanel>
            <Counter Step="2" @onTick="OnTick" />
            <MyButton Presses="3" @onPressed="OnPressed" />
            <Button @onClick="Enter" />
            <TextBox @bind-Text="name" @ref="box" />
            <TextBlock Text="@count" />
            <TextBlock Text="@(Catalog.Title())" />
            @foreach (var item in Rows) {
                <CheckBox @key="item.Key" Content="@item.Title" />
            }
            <ListBox ItemsSource="@Rows" @template="row">
                <TextBlock Text="@row.Title" />
            </ListBox>
            @switch (Rows.Length)
            {
                case count:
                    <TextBlock Text="空" />
                    break;
            }
        </StackPanel>

        @code {
            [State] private int count = 0;
            private string name = "";
            private TextBox? box;
            public Row[] Rows { get; set; } = [];
            public Row First() => new Row("a", "b");
            private Counter Make() => new Counter();
            private void Enter() { count++; }
            private void OnTick() { }
            private void OnPressed() { }
            public record Row(string Key, string Title);
        }
        """;

    public DefinitionTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Views"));
        Directory.CreateDirectory(Path.Combine(_root, "Controls"));
        Directory.CreateDirectory(Path.Combine(_root, "Services"));
        File.WriteAllText(Full("App.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        Write("Views/Counter.arazor", Counter);
        Write("Controls/MyButton.cs", Control);
        Write("Services/Catalog.cs", Catalog);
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

    private static readonly ProjectOptions Options = new("App", "latest", "enable", ["DEBUG", "TRACE"]);

    private static readonly TextRange FileStart = TextRange.Of(new TextPosition(0, 0));

    private string Full(string path) => Path.GetFullPath(Path.Combine(_root, path));

    private void Write(string path, string text) => File.WriteAllText(Full(path), text);

    private SessionTests.Editor Editor(ProjectOptions? options = null, string[]? analyzers = null, params string[] sources)
        => new(_root, null, new ProjectSnapshot(Full("App.csproj"), GeneratorTests.ReferencePaths(),
            [Full("Controls/MyButton.cs"), Full("Services/Catalog.cs"), .. sources.Select(Full)],
            [Full("Views/Page.arazor"), Full("Views/Counter.arazor")], options ?? Options, analyzers));

    /// <summary>The position of the n-th character of a piece of text: where the cursor is.</summary>
    private static TextPosition On(string text, string piece, int into = 0)
    {
        var at = SessionTests.At(text, piece);
        return new TextPosition(at.Line, at.Character + into);
    }

    /// <summary>The place of the n-th time a name is written as a word of its own (<see cref="SessionTests.Written"/>).</summary>
    private static TextRange Written(string text, string name, int occurrence = 1) => SessionTests.Written(text, name)[occurrence - 1];

    private DefinitionPlace InPage(string name, int occurrence = 1) => new(Full("Views/Page.arazor"), Written(Page, name, occurrence));

    private static async Task<DefinitionPlace> OnePlace(SessionTests.Editor editor, string path, TextPosition position)
        => Assert.Single((await editor.DefinitionAsync(path, position))!);

    private async Task<SessionTests.Editor> Opened(ProjectOptions? options = null, string[]? analyzers = null)
    {
        var editor = Editor(options, analyzers);
        editor.Open("Views/Page.arazor", Page);
        await editor.SettleAsync();
        Assert.Empty(editor.Last("Views/Page.arazor").Diagnostics);
        return editor;
    }

    // --- markup ---

    [Fact]
    public async Task A_component_tag_is_where_its_file_starts()
    {
        using var editor = await Opened();

        Assert.Equal<DefinitionPlace>([new(Full("Views/Counter.arazor"), FileStart)], await editor.DefinitionAsync("Views/Page.arazor", On(Page, "<Counter", 1)));
    }

    [Theory]
    [InlineData("Step=\"2\"", "Step", 2)]
    [InlineData("@onTick=", "OnTick", 1)]
    public async Task An_attribute_of_a_component_is_its_declaration_in_that_file(string attribute, string member, int occurrence)
    {
        using var editor = await Opened();

        var place = await OnePlace(editor, "Views/Page.arazor", On(Page, attribute));
        Assert.Equal(Full("Views/Counter.arazor"), place.Path);
        Assert.Equal(Written(Counter, member, occurrence), place.Range);
    }

    [Theory]
    [InlineData("<MyButton", 1, "MyButton")]
    [InlineData("Presses=\"3\"", 0, "Presses")]
    [InlineData("@onPressed=", 0, "Pressed")]
    public async Task A_control_written_in_the_project_is_where_its_C_sharp_declares_it(string at, int into, string member)
    {
        using var editor = await Opened();

        var place = await OnePlace(editor, "Views/Page.arazor", On(Page, at, into));
        Assert.Equal(Full("Controls/MyButton.cs"), place.Path);
        Assert.Equal(Written(Control, member), place.Range);
    }

    [Fact]
    public async Task What_is_Arazor_s_own_is_nowhere_to_go()
    {
        using var editor = await Opened();

        // A directive: its name is Arazor's, and what it names is written nowhere else. (What a referenced assembly
        // declares is in a document the service makes: MetadataTests.)
        Assert.Null(await editor.DefinitionAsync("Views/Page.arazor", On(Page, "@key=", 1)));
    }

    [Fact]
    public async Task The_name_in_a_closing_tag_goes_where_the_start_tag_does()
    {
        using var editor = await Opened();

        var closing = await OnePlace(editor, "Views/Page.arazor", On(Page, "</StackPanel>", 2));
        Assert.Equal((await OnePlace(editor, "Views/Page.arazor", On(Page, "<StackPanel", 1))).Path, closing.Path);
    }

    // --- the C# the user wrote ---

    public static TheoryData<string, int, string, int> InTheFile => new()
    {
        // Where the cursor is, how far into it; the name, and the n-th time the file writes it as a word of its own.
        { "@count", 1, "count", 3 },
        // What a case is on is C# too.
        { "case count:", 5, "count", 3 },
        { "@onClick=\"Enter", 11, "Enter", 2 },
        { "@bind-Text=\"name", 13, "name", 2 },
        { "@ref=\"box", 7, "box", 2 },
        { "var item in Rows", 4, "item", 1 },
        { "var item in Rows", 13, "Rows", 4 },
        { "@switch (Rows.Length)", 10, "Rows", 4 },
        { "@key=\"item.", 7, "item", 1 },
        { "@item.", 1, "item", 1 },
        { "@item.", 6, "Title", 4 },
        { "@row.", 1, "row", 1 },
        { "@row.", 5, "Title", 4 },
        { "new Row(", 4, "Row", 4 },
        // Where the names are written, which is where they are declared: the item in the header of the loop, the row in the directive.
        { "var item", 4, "item", 1 },
        { "@template=\"row", 11, "row", 1 },
    };

    [Theory]
    [MemberData(nameof(InTheFile))]
    public async Task A_name_in_the_C_sharp_of_the_file_is_where_the_file_declares_it(string at, int into, string name, int occurrence)
    {
        using var editor = await Opened();

        Assert.Equal<DefinitionPlace>([InPage(name, occurrence)], await editor.DefinitionAsync("Views/Page.arazor", On(Page, at, into)));
    }

    [Fact]
    public async Task The_cursor_right_after_a_name_is_on_that_name()
    {
        using var editor = await Opened();

        Assert.Equal<DefinitionPlace>([InPage("count", 3)], await editor.DefinitionAsync("Views/Page.arazor", On(Page, "@count", 6)));
    }

    [Fact]
    public async Task A_declaration_is_where_it_is_declared()
    {
        using var editor = await Opened();

        Assert.Equal<DefinitionPlace>([InPage("count", 3)], await editor.DefinitionAsync("Views/Page.arazor", On(Page, "private int count", 13)));
    }

    [Fact]
    public async Task A_call_into_the_C_sharp_of_the_project_is_at_its_line_and_character()
    {
        using var editor = await Opened();

        var place = await OnePlace(editor, "Views/Page.arazor", On(Page, "Catalog.Title()", "Catalog.".Length));
        Assert.Equal(Full("Services/Catalog.cs"), place.Path);
        // A character is a UTF-16 unit, as the editor counts them: the emoji in the comment before it on the line is
        // two of them, which is why the name does not start one character further left.
        Assert.Equal(new TextRange(new TextPosition(5, 34), new TextPosition(5, 39)), place.Range);
    }

    [Fact]
    public async Task A_variable_in_a_C_sharp_document_hovers_and_goes_to_its_declaration()
    {
        Write("Services/Worker.cs", Worker);
        using var editor = Editor(sources: ["Services/Worker.cs"]);
        editor.Open("Services/Worker.cs", Worker);
        await editor.SettleAsync();
        var usage = On(Worker, "return total;", 7);

        var hover = await editor.HoverAsync("Services/Worker.cs", usage.Line, usage.Character);
        Assert.NotNull(hover);
        Assert.Contains("total", hover!.Markdown, StringComparison.Ordinal);
        Assert.Equal(Written(Worker, "total", 2), hover.Range);

        var place = await OnePlace(editor, "Services/Worker.cs", usage);
        Assert.Equal(Full("Services/Worker.cs"), place.Path);
        Assert.Equal(Written(Worker, "total", 1), place.Range);
    }

    [Fact]
    public async Task A_C_sharp_document_uses_the_text_the_editor_has_for_hover_and_definition()
    {
        Write("Services/Worker.cs", Worker);
        const string edited = """
            namespace App;

            public static class Worker
            {
                public static int Add(int first, int second)
                {
                    var total = first + second;
                    var changed = total + 1;
                    return changed;
                }
            }
            """;
        using var editor = Editor(sources: ["Services/Worker.cs"]);
        editor.Open("Services/Worker.cs", Worker);
        await editor.SettleAsync();
        editor.Replace("Services/Worker.cs", edited);
        await editor.SettleAsync();
        var usage = On(edited, "return changed;", 8);

        var hover = await editor.HoverAsync("Services/Worker.cs", usage.Line, usage.Character);
        Assert.NotNull(hover);
        Assert.Contains("changed", hover!.Markdown, StringComparison.Ordinal);
        var place = await OnePlace(editor, "Services/Worker.cs", usage);
        Assert.Equal(Written(edited, "changed", 1), place.Range);
    }

    [Theory]
    [InlineData("get => _title;", 9, 2)]
    [InlineData("_title = value", 1, 3)]
    public async Task A_field_in_a_C_sharp_document_hovers_and_goes_to_its_declaration(string at, int into, int occurrence)
    {
        Write("Services/TodoItem.cs", Item);
        using var editor = Editor(sources: ["Services/TodoItem.cs"]);
        editor.Open("Services/TodoItem.cs", Item);
        await editor.SettleAsync();

        var usage = On(Item, at, into);
        var hover = await editor.HoverAsync("Services/TodoItem.cs", usage.Line, usage.Character);
        Assert.Contains("_title", hover!.Markdown, StringComparison.Ordinal);
        Assert.Equal(Written(Item, "_title", occurrence), hover.Range);
        var place = await OnePlace(editor, "Services/TodoItem.cs", usage);
        Assert.Equal(Full("Services/TodoItem.cs"), place.Path);
        Assert.Equal(Written(Item, "_title", 1), place.Range);
    }

    // Where nothing is written — a comment, the indentation before a declaration, an empty line — nothing is hovered
    // either: not the declaration that happens to be the next thing the compiler reads.
    [Fact]
    public async Task Nothing_is_hovered_in_a_C_sharp_document_where_nothing_is_written()
    {
        Write("Services/TodoItem.cs", Item);
        using var editor = Editor(sources: ["Services/TodoItem.cs"]);
        editor.Open("Services/TodoItem.cs", Item);
        await editor.SettleAsync();

        var id = SessionTests.At(Item, "public int Id");
        foreach (var position in new[] { On(Item, "// What it is called.", 5), On(Item, "public override string", -10), new TextPosition(id.Line + 1, 0) })
        {
            Assert.Null(await editor.HoverAsync("Services/TodoItem.cs", position.Line, position.Character));
            Assert.Null(await editor.DefinitionAsync("Services/TodoItem.cs", position));
        }
    }

    [Fact]
    public async Task A_component_made_in_C_sharp_is_its_file()
    {
        using var editor = await Opened();

        Assert.Equal<DefinitionPlace>([new(Full("Views/Counter.arazor"), FileStart)], await editor.DefinitionAsync("Views/Page.arazor", On(Page, "new Counter()", 4)));
    }

    [Fact]
    public async Task A_definition_in_C_sharp_is_answered_from_text_the_session_was_not_told_about()
    {
        // The Visual Studio extension asks for a .cs file it has not opened in the language server: Ctrl+Click and
        // F12 in C# are Roslyn's, and the Arazor service is attached to .arazor documents only. What is generated
        // from Counter.arazor is to be found in that file, with the text the editor has, without leaving the file
        // open in the session or showing diagnostics for it.
        const string consumer = "namespace App.Services;\n\npublic sealed class Consumer\n{\n    public object Make() => new global::App.Views.Counter();\n}\n";
        Write("Services/Consumer.cs", consumer);
        using var editor = Editor(sources: ["Services/Consumer.cs"]);

        var places = await editor.DefinitionInCSharpAsync("Services/Consumer.cs", consumer, On(consumer, "Counter()"));
        Assert.Equal<DefinitionPlace>([new(Full("Views/Counter.arazor"), FileStart)], places);
        Assert.Equal(0, editor.Published("Services/Consumer.cs"));

        // An edit the editor has not saved: the declaration is still found, and the file is still not the session's.
        var edited = "// a line the file on disk does not have yet\n" + consumer;
        places = await editor.DefinitionInCSharpAsync("Services/Consumer.cs", edited, On(edited, "Counter()"));
        Assert.Equal<DefinitionPlace>([new(Full("Views/Counter.arazor"), FileStart)], places);
        Assert.Equal(0, editor.Published("Services/Consumer.cs"));
        await editor.SettleAsync();
        Assert.Equal(0, editor.Published("Services/Consumer.cs"));
    }

    [Fact]
    public async Task Both_halves_of_a_class_are_given()
    {
        const string half = """
            namespace App.Views;

            public partial class Counter
            {
                public int Extra { get; set; }
            }
            """;
        Write("Views/Counter.Part.cs", half);
        using var editor = Editor(sources: ["Views/Counter.Part.cs"]);
        editor.Open("Views/Page.arazor", Page);
        await editor.SettleAsync();

        // The class is made of the file, and written once more in the project's C#: both.
        Assert.Equal<DefinitionPlace>([new(Full("Views/Counter.arazor"), FileStart), new(Full("Views/Counter.Part.cs"), Written(half, "Counter"))],
            (await editor.DefinitionAsync("Views/Page.arazor", On(Page, "new Counter()", 4)))!);
    }

    [Fact]
    public async Task What_another_source_generator_declares_is_nowhere_to_go()
    {
        // Its output is in no file the editor could open.
        using var editor = Editor(analyzers: [CSharpDiagnosticsTests.Generator(_root, "Maker", CSharpDiagnosticsTests.Maker)]);
        const string text = "<TextBlock Tag=\"@(MadeByGenerator.Made)\" />\n";
        editor.Open("Views/Page.arazor", text);
        await editor.SettleAsync();

        Assert.Empty(editor.Last("Views/Page.arazor").Diagnostics); // The compiler found it: only the place is missing.
        Assert.Null(await editor.DefinitionAsync("Views/Page.arazor", On(text, "MadeByGenerator", 1)));
        Assert.Null(await editor.DefinitionAsync("Views/Page.arazor", On(text, "MadeByGenerator.Made", 16)));
    }

    // --- when nothing can be said ---

    [Fact]
    public async Task While_the_C_sharp_of_the_project_is_not_compiled_only_a_component_tag_leads_anywhere()
    {
        // A C# newer than the language server's compiler knows.
        var options = new ProjectOptions("App", "15.0", "enable", ["DEBUG", "TRACE"]);
        using (var tooNew = Editor(options))
        {
            tooNew.Open("Views/Page.arazor", Page);
            await tooNew.SettleAsync();
            Assert.Equal<DefinitionPlace>([new(Full("Views/Counter.arazor"), FileStart)], await tooNew.DefinitionAsync("Views/Page.arazor", On(Page, "<Counter", 1)));
            Assert.Null(await tooNew.DefinitionAsync("Views/Page.arazor", On(Page, "@count", 1)));
            Assert.Null(await tooNew.DefinitionAsync("Views/Page.arazor", On(Page, "Step=\"2\"")));
        }

        // A source generator that cannot be loaded.
        Write("Broken.Generator.dll", "This is not an assembly.");
        using var editor = Editor(analyzers: [Full("Broken.Generator.dll")]);
        editor.Open("Views/Page.arazor", Page);
        await editor.SettleAsync();
        Assert.Equal<DefinitionPlace>([new(Full("Views/Counter.arazor"), FileStart)], await editor.DefinitionAsync("Views/Page.arazor", On(Page, "<Counter", 1)));
        Assert.Null(await editor.DefinitionAsync("Views/Page.arazor", On(Page, "@count", 1)));
        Assert.Null(await editor.DefinitionAsync("Views/Page.arazor", On(Page, "Step=\"2\"")));
    }

    [Fact]
    public async Task What_changed_while_the_project_is_looked_at_again_is_waited_for_by_a_definition_and_not_by_a_hover()
    {
        using var editor = await Opened();

        // The project is looked at again, and that takes long; meanwhile the document changes — by a line before the name.
        editor.Loader.Answer = _ =>
        {
            Thread.Sleep(3000);
            return new ProjectLoadResult(editor.Loader.Projects[Full("App.csproj")], null);
        };
        editor.Session.FilesChanged(new[] { Full("App.csproj") });
        await Task.Delay(400, TestContext.Current.CancellationToken);
        var next = "\n" + Page;
        editor.Replace("Views/Page.arazor", next, 2);

        // A hover gives up waiting, and says nothing rather than something of what was looked at before. A definition
        // was asked for: it waits, and is answered of the text as it is now.
        var on = On(next, "@count", 1);
        Assert.Null(await editor.HoverAsync("Views/Page.arazor", on.Line, on.Character));
        Assert.Equal([new(Full("Views/Page.arazor"), Written(next, "count", 3))], await editor.DefinitionAsync("Views/Page.arazor", on));
    }

}
