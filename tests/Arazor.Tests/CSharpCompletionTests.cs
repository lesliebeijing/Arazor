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
/// What the C# the user writes can be where the cursor is: after a "." the members of what stands before it, and
/// everywhere else the names that mean something there. The cursor stands where "|" does in the text of each case; it
/// is not part of the text. The projects are made up here, as in the session tests.
/// </summary>
public sealed class CSharpCompletionTests : IDisposable
{
    // A small project on disk, as a real one: its C# files are read from it.
    private readonly string _root = Path.Combine(Path.GetTempPath(), "arazor-csharp-" + Guid.NewGuid().ToString("N"), "App");
    private readonly ITestOutputHelper _output;
    private SessionTests.Editor? _editor;

    private const string Counter = """
        <TextBlock Text="@Step" />

        @code {
            [Param] public int Step { get; set; }
            [Param] public Action? OnTick { get; set; }
        }
        """;

    private const string Services = """
        using System;

        namespace App;

        public static class Catalog
        {
            public static string Title() => "目录";
            public static int Count { get; }
        }

        public class MyButton : Avalonia.Controls.Button
        {
            public int Presses { get; set; }
        }
        """;

    /// <summary>The members of the page's <c>@code</c>.</summary>
    private const string Members = """
        /// <summary>进去。</summary>
        private void Enter() { count++; }
        [State] private int count = 0;
        private string name = "";
        private TextBox? box;
        public Row[] Rows { get; set; } = [];
        public record Row(string Key, string Title);

        """;

    /// <summary>The <c>@code</c> of the page: after the markup, where a file keeps it.</summary>
    private static string Code => "@code {\n" + Members + "}\n";

    public CSharpCompletionTests(ITestOutputHelper output)
    {
        _output = output;
        Directory.CreateDirectory(Path.Combine(_root, "Views"));
        Directory.CreateDirectory(Path.Combine(_root, "Services"));
        File.WriteAllText(Full("App.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        File.WriteAllText(Full("Services/Catalog.cs"), Services);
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

    private static readonly ProjectOptions Options = new("App", "latest", "enable", ["DEBUG", "TRACE"]);

    private string Full(string path) => Path.Combine(_root, path);

    private ProjectSnapshot Project(ProjectOptions? options = null, string[]? analyzers = null)
        => new(Full("App.csproj"), GeneratorTests.ReferencePaths(), [Full("Services/Catalog.cs")], [Full("Views/Page.arazor"), Full("Views/Counter.arazor")],
            options ?? Options, analyzers);

    private SessionTests.Editor Editor() => new(_root, null, Project());

    /// <summary>The page with markup in its root element: what comes before the cursor is what is being written.</summary>
    private static string Page(string markup) => "<StackPanel>\n    " + markup + "\n</StackPanel>\n\n" + Code;

    /// <summary>A page whose root element is done, with what is being written in its <c>@code</c>, after its members.</summary>
    private static string In(string code) => "<StackPanel />\n\n@code {\n" + Members + "    " + code + "\n}\n";

    private static (string Text, TextPosition At) Cursor(string marked)
    {
        var offset = marked.IndexOf('|');
        Assert.True(offset >= 0, "The text says nowhere where the cursor is.");
        var text = marked.Remove(offset, 1);
        return (text, DocumentText.Create(text).PositionAt(offset));
    }

    /// <summary>Where a piece of text is written, as an editor counts lines and characters.</summary>
    private static TextRange Written(string marked, string piece)
    {
        var (text, _) = Cursor(marked);
        return DocumentText.Create(text).RangeOf(text.IndexOf(piece, StringComparison.Ordinal), piece.Length);
    }

    private async Task<IReadOnlyList<CompletionItem>> Offered(string marked)
    {
        var (text, at) = Cursor(marked);
        // One editor for them all: what is asked after the first is answered the way an editor's typing is, without
        // waiting for the project to be looked at again.
        if (_editor == null)
        {
            _editor = Editor();
            _editor.Open("Views/Counter.arazor", Counter);
            _editor.Open("Views/Page.arazor", text);
            await _editor.SettleAsync();
        }
        else
        {
            _editor.Replace("Views/Page.arazor", text);
        }
        return (await _editor.CompleteAsync("Views/Page.arazor", at)) ?? [];
    }

    [Fact]
    public async Task Parameter_names_are_offered_in_an_argument_list_as_named_arguments()
    {
        var items = await Offered(In("private void Greet(string who, bool loud) { }\n    private void Run() { Greet(|); }"));
        var who = One(items, "who");
        Assert.Equal("who: $0", who.Text);
        Assert.True(who.Snippet);
        Assert.Equal("string", who.Detail);
        Assert.Contains("loud", Labels(items));

        // Only what is still unnamed: a named argument written before the cursor is not offered again.
        var named = await Offered(In("private void Greet(string who, bool loud) { }\n    private void Run() { Greet(who: \"x\", |); }"));
        Assert.DoesNotContain("who", Labels(named));
        Assert.Contains("loud", Labels(named));

        // What has been typed is the beginning of the name chosen.
        var partial = Labels(await Offered(In("private void Greet(string who, bool loud) { }\n    private void Run() { Greet(wh|); }")));
        Assert.Contains("who", partial);
        Assert.DoesNotContain("loud", partial);
    }

    [Fact]
    public async Task Typing_override_offers_the_overridable_methods_of_the_base_type()
    {
        var items = await Offered(In("over|"));
        var onMount = One(items, "OnMount()");
        Assert.True(onMount.Snippet);
        Assert.Contains("protected override void OnMount()", onMount.Text, StringComparison.Ordinal);
        Assert.Contains("$0", onMount.Text, StringComparison.Ordinal);
        Assert.Contains("OnUnmount()", Labels(items));
        Assert.NotEqual(-1, At(items, "OnMount()"));
    }

    private static string[] Labels(IReadOnlyList<CompletionItem> items) => items.Select(item => item.Label).ToArray();

    private static CompletionItem One(IReadOnlyList<CompletionItem> items, string label) => Assert.Single(items, item => item.Label == label);

    private static int At(IReadOnlyList<CompletionItem> items, string label) => Labels(items).ToList().IndexOf(label);

    private void Write(string path, string text) => File.WriteAllText(Full(path), text);

    // --- the value of an attribute, an expression ---

    [Fact]
    public async Task After_an_at_sign_come_the_names_that_mean_something_there()
    {
        var items = await Offered(Page("<TextBlock Text=\"@|\" />"));

        // The members of the component, as the compiler made them of what was written.
        var count = One(items, "count");
        Assert.Equal(10, count.Kind);
        Assert.Equal("int", count.Detail);
        Assert.Equal(5, One(items, "name").Kind);
        Assert.Equal("string", One(items, "name").Detail);
        var enter = One(items, "Enter");
        Assert.Equal(2, enter.Kind);
        Assert.Equal("void Enter()", enter.Detail);
        // The types in scope: those of the project, with where they come from; those of the language, by their word.
        Assert.Equal(("App.Views.Counter", 7), (One(items, "Counter").Detail, One(items, "Counter").Kind));
        Assert.Equal(("App.Views.Page.Row", 7), (One(items, "Row").Detail, One(items, "Row").Kind));
        Assert.Equal(("System.Math", 7), (One(items, "Math").Detail, One(items, "Math").Kind));
        Assert.Equal(("System.Int32", 22), (One(items, "int").Detail, One(items, "int").Kind));
        Assert.DoesNotContain(items, item => item.Label == "Int32");
        // The words of the language that are written in an expression, and not those that begin a statement; the
        // ones most likely to be written first.
        Assert.Equal(14, One(items, "new").Kind);
        Assert.Equal(new[] { "new", "null", "true" }, Labels(items).Where(label => label is "new" or "null" or "true" or "as" or "base").Take(3).ToArray());
        Assert.DoesNotContain(items, item => item.Label is "if" or "return" or "var");
        // What Arazor made up for the class is not offered, nor what a control's type has for everyone.
        Assert.DoesNotContain(items, item => item.Label.StartsWith("__", StringComparison.Ordinal));
        Assert.DoesNotContain(items, item => item.Label is "TextProperty" or "BackgroundProperty");

        // Nothing is typed yet: the item goes in where the cursor is.
        Assert.Equal(TextRange.Of(Cursor(Page("<TextBlock Text=\"@|\" />")).At), count.Range);
        Assert.Equal("count", count.Text);
        Assert.False(count.Snippet);
    }

    [Fact]
    public async Task What_is_typed_of_the_name_is_what_is_offered_and_it_goes_in_its_place()
    {
        var marked = Page("<TextBlock Text=\"@cou|nt\" />");
        var items = await Offered(marked);
        Assert.Contains("count", Labels(items));
        Assert.All(items, item => Assert.StartsWith("cou", item.Label, StringComparison.OrdinalIgnoreCase));
        // The whole word, written around the cursor: the rest of it goes with what was typed.
        Assert.Equal(Written(marked, "count"), One(items, "count").Range);

        // Whatever the case it was typed in.
        Assert.Contains("count", Labels(await Offered(Page("<TextBlock Text=\"@COU|\" />"))));
        Assert.Empty(await Offered(Page("<TextBlock Text=\"@zzz|\" />")));
        // A number is not a name.
        Assert.Empty(await Offered(Page("<TextBlock Text=\"@12|\" />")));
    }

    [Fact]
    public async Task What_is_closest_to_the_cursor_comes_first()
    {
        var items = await Offered(Page("@foreach (var item in Rows) {\n        <TextBlock Text=\"@|\" />\n    }"));
        var labels = Labels(items);

        // The variable of the loop, then the members of the component, then the words, then the types (those of the
        // project first), then what the base types have.
        Assert.True(At(items, "item") < At(items, "count"), string.Join(", ", labels));
        Assert.True(At(items, "count") < At(items, "new"), string.Join(", ", labels));
        Assert.True(At(items, "new") < At(items, "Counter"), string.Join(", ", labels));
        Assert.True(At(items, "Counter") < At(items, "Math"), string.Join(", ", labels));
        Assert.True(At(items, "Math") < At(items, "ToString"), string.Join(", ", labels));
        Assert.Equal(6, One(items, "item").Kind);
        Assert.Equal("Row", One(items, "item").Detail);
    }

    [Theory]
    [InlineData("<StackPanel>\n    <TextBlock Text=\"@cou", "count")]
    [InlineData("<StackPanel>\n    @cou", "count")]
    [InlineData("<StackPanel>\n    @if (cou", "count")]
    [InlineData("<StackPanel>\n    <Button Content=\"@(a + cou", "count")]
    [InlineData("<StackPanel>\n    @foreach (var item in Rows) {\n        <CheckBox Content=\"@item.", "Title")]
    public async Task What_is_offered_is_the_same_while_what_the_cursor_is_in_is_not_closed(string whileWritten, string offered)
    {
        // Nothing of what closes the expression, the tag or the block is written yet; the rest of the file is.
        using var editor = Editor();
        var (text, at) = Cursor(whileWritten + "|");
        editor.Open("Views/Counter.arazor", Counter);
        editor.Open("Views/Page.arazor", text + "\n    </StackPanel>\n\n" + Code);
        await editor.SettleAsync();

        Assert.Contains(offered, Labels((await editor.CompleteAsync("Views/Page.arazor", at)) ?? []));
    }

    [Fact]
    public async Task After_a_dot_come_the_members_of_what_stands_before_it()
    {
        var marked = Page("@foreach (var item in Rows) {\n        <CheckBox Content=\"@item.|\" />\n    }");
        var items = await Offered(marked);
        var key = One(items, "Key");
        Assert.Equal((10, "string"), (key.Kind, key.Detail));
        Assert.Equal((10, "string"), (One(items, "Title").Kind, One(items, "Title").Detail));
        // What the type itself declares comes before what every type has.
        Assert.True(At(items, "Title") < At(items, "ToString"), string.Join(", ", Labels(items)));
        // Before the methods, which come in alphabetical order among themselves.
        Assert.Equal("11Title", One(items, "Title").SortText);
        Assert.Equal("12ToString", One(items, "ToString").SortText);
        // In place of nothing: the cursor is right behind the dot.
        Assert.Equal(TextRange.Of(Cursor(marked).At), key.Range);
        Assert.Equal("Key", key.Text);

        // A name begun: only what it is the beginning of, in its place.
        var begun = Page("@foreach (var item in Rows) {\n        <CheckBox Content=\"@item.Ti|tle\" />\n    }");
        items = await Offered(begun);
        var title = One(items, "Title");
        Assert.Equal(new[] { "Title" }, Labels(items));
        Assert.Equal(Written(begun, "Title"), title.Range);

        // The row of a @template is a variable too.
        Assert.Contains("Title", Labels(await Offered(Page("<ListBox ItemsSource=\"@Rows\" @template=\"row\">\n        <CheckBox Content=\"@row.|\" />\n    </ListBox>"))));
    }

    [Fact]
    public async Task A_value_gives_what_a_value_has_and_a_type_its_static_members()
    {
        // A control: what it has, not what its type has for everyone.
        var box = await Offered(Page("<TextBlock Text=\"@box.|\" />"));
        Assert.Equal((10, "string?"), (One(box, "Text").Kind, One(box, "Text").Detail));
        Assert.Contains("CaretIndex", Labels(box));
        Assert.DoesNotContain(box, item => item.Label is "TextProperty" or "TextChangedProperty");

        // A type: what is static, and not what only a value has.
        var math = await Offered(Page("<TextBlock Text=\"@Math.|\" />"));
        Assert.Contains("Abs", Labels(math));
        // A constant is said to be one.
        Assert.Equal(21, One(math, "PI").Kind);
        Assert.DoesNotContain(math, item => item.Label is "ToString" or "GetHashCode" or "Equals");

        // The members of an enum, in the order they are declared in. (Here "HorizontalAlignment" is the control's
        // property before it is the type, so what every enum has is offered with them.)
        var alignment = await Offered(Page("<TextBlock Text=\"@HorizontalAlignment.|\" />"));
        Assert.Equal(new[] { "Stretch", "Left", "Center", "Right" }, Labels(alignment.Where(item => item.Kind == 20).ToArray()));
        Assert.All(alignment.Where(item => item.Kind == 20), item => Assert.Equal((20, "HorizontalAlignment"), (item.Kind, item.Detail)));

        // A class of the project's own C#.
        var catalog = await Offered(Page("<TextBlock Text=\"@Catalog.|\" />"));
        Assert.Equal((2, "string Title()"), (One(catalog, "Title").Kind, One(catalog, "Title").Detail));
        Assert.Equal((10, "int"), (One(catalog, "Count").Kind, One(catalog, "Count").Detail));

        // Of the words that are types: "string" is one, and "int" is one.
        var text = await Offered(Page("<TextBlock Text=\"@string.|\" />"));
        Assert.Contains("Empty", Labels(text));
        Assert.Contains("IsNullOrEmpty", Labels(text));
        Assert.DoesNotContain(text, item => item.Label == "Length");
        Assert.Contains("MaxValue", Labels(await Offered(Page("<TextBlock Text=\"@int.|\" />"))));
    }

    [Fact]
    public async Task What_another_name_is_for_is_what_comes_after_its_dot()
    {
        // "using TheMath = System.Math; TheMath.Abs": what the name is another name for.
        var alias = await Offered("@using TheMath = System.Math\n\n" + Page("<TextBlock Text=\"@TheMath.|\" />"));
        Assert.Contains("Abs", Labels(alias));
        Assert.DoesNotContain(alias, item => item.Label == "ToString");

        // The parameter of a lambda is a variable, as the compiler says of it.
        var lambda = await Offered("@using System.Linq\n\n" + Page("<TextBlock Text=\"@string.Join(\", \", Rows.Select(r => r.|))\" />"));
        Assert.Equal(new[] { "Key", "Title" }, Labels(lambda)[..2]);
    }

    [Fact]
    public async Task What_a_namespace_holds_comes_after_its_dot()
    {
        var system = await Offered(Page("<TextBlock Text=\"@(System.|)\" />"));
        Assert.Contains("Math", Labels(system));
        Assert.Equal("System", One(system, "Math").Detail![..^".Math".Length]);
        Assert.Contains("Collections", Labels(system));

        // A namespace is offered where a name is, to be written before a dot.
        Assert.Equal(9, One(await Offered(Page("<TextBlock Text=\"@|\" />")), "System").Kind);
    }

    [Fact]
    public async Task What_is_added_to_a_type_from_outside_is_offered_after_a_dot_once_it_is_in_scope()
    {
        const string markup = "<TextBlock Text=\"@Rows.|\" />";
        Assert.DoesNotContain(await Offered(Page(markup)), item => item.Label is "Where" or "Select" or "ToList");

        var withLinq = await Offered("@using System.Linq\n\n" + Page(markup));
        Assert.Contains("ToList", Labels(withLinq));
        Assert.Equal("Where", One(withLinq, "Where").Text);
        // What the type declares comes before what is added to it.
        Assert.True(At(withLinq, "Length") < At(withLinq, "Where"), string.Join(", ", Labels(withLinq)));
    }

    // --- elsewhere in the template ---

    [Fact]
    public async Task In_text_after_an_at_sign_come_the_names_and_the_blocks_that_begin_there()
    {
        var items = await Offered(Page("@|"));
        Assert.Contains("count", Labels(items));
        // After an "@" in text a block of Arazor begins too, with the cursor where the first thing to write is.
        var block = One(items, "if");
        Assert.Equal((14, "if ($1) {$0}"), (block.Kind, block.Text));
        Assert.True(block.Snippet);
        Assert.Equal("foreach (var $1 in $2) {$0}", One(items, "foreach").Text);
        Assert.Equal("switch ($1) {$0}", One(items, "switch").Text);
        Assert.True(At(items, "if") < At(items, "count"), string.Join(", ", Labels(items)));

        // Not right after a name, nor in the value of an attribute: there a block does not go.
        Assert.DoesNotContain(await Offered(Page("@count|")), item => item.Label == "if");
        Assert.DoesNotContain(await Offered(Page("<TextBlock Text=\"@|\" />")), item => item.Label is "if" or "foreach" or "switch");

        // An expression that is written out, and the condition of a block.
        var writtenOut = await Offered(Page("@(Rows.|)"));
        Assert.Contains("Length", Labels(writtenOut));
        var condition = await Offered(Page("@if (count > 0) {\n        <TextBlock />\n    }\n    @if (cou|)"));
        // What is in scope, and behind it — once three letters are typed — the types that are not (said of in the using tests).
        Assert.Equal(new[] { "count", "Counter" }, Labels(condition).Take(2).ToArray());
        Assert.StartsWith("8", condition[2].SortText, StringComparison.Ordinal);
        // In what a case of a @switch is on, the same names.
        var on = await Offered(Page("@switch (count) {\n        case cou|"));
        Assert.Equal(new[] { "count", "Counter" }, Labels(on).Take(2).ToArray());
        Assert.Empty(await Offered(Page("@switch (count) {\n        case 0:|")));
        Assert.Empty(await Offered(Page("@switch (count) {\n        |")));
    }

    [Fact]
    public async Task A_handler_a_binding_and_a_key_are_C_sharp_as_well()
    {
        Assert.Contains("Enter", Labels(await Offered(Page("<Button @onClick=\"Ent|\" />"))));
        Assert.Contains("name", Labels(await Offered(Page("<TextBox @bind-Text=\"nam|\" />"))));
        Assert.Contains("Key", Labels(await Offered(Page("@foreach (var row in Rows) {\n        <CheckBox @key=\"row.|\" />\n    }"))));
        // In a value that is text and an expression, the expression is what the cursor is in.
        Assert.Contains("name", Labels(await Offered(Page("<TextBlock Text=\"Hi @nam|!\" />"))));
    }

    [Fact]
    public async Task A_name_inside_a_hole_of_an_interpolated_string_is_completed()
    {
        // The C# is an expression in a value; the cursor is in the hole of an interpolated string in it. What is
        // open there is the hole and the string, then the expression's ")".
        var items = await Offered(Page("<TextBlock Text=\"@($\"Count: {C|}\")\" />"));
        Assert.Contains("count", Labels(items));
    }

    [Fact]
    public async Task A_literal_is_not_C_sharp()
    {
        // A value without an "@" is a literal: what it can be is picked for its type, or nothing.
        Assert.Empty(await Offered(Page("<TextBlock Text=\"Hel|\" />")));
        Assert.Equal(20, One(await Offered(Page("<ListBox HorizontalAlignment=\"Cen|\" />")), "Center").Kind);
        // A literal "@" is text.
        Assert.Empty(await Offered(Page("<TextBlock Text=\"a@@b|\" />")));
    }

    // --- in @code ---

    [Fact]
    public async Task In_the_statements_of_the_code_come_what_is_around_the_words_and_the_types()
    {
        const string body = """
            private void Enter() {
                var row = Rows[0];
                |
            }
            """;
        var items = await Offered(In(body));
        var labels = Labels(items);

        // The words that begin a statement are there too, where statements are written.
        foreach (var word in new[] { "if", "else", "foreach", "switch", "return", "throw", "var", "new", "true", "null" }) Assert.Contains(word, labels);
        // What is closest first.
        Assert.True(At(items, "row") < At(items, "count"), string.Join(", ", labels));
        Assert.True(At(items, "count") < At(items, "if"), string.Join(", ", labels));
        // What the compiler makes of "var": an element of an array may be null, as it counts.
        Assert.Equal(("Row?", 6), (One(items, "row").Detail, One(items, "row").Kind));
        // The words of the language come in the order they are likely to be written in, not alphabetically: the ones
        // that begin a statement before the ones that go in an expression.
        Assert.Equal(new[] { "if", "foreach", "return", "var", "new", "null" }, Labels(items).Where(label => label is "if" or "foreach" or "return" or "var" or "new" or "null").ToArray());
        Assert.True(At(items, "if") < At(items, "as"), string.Join(", ", labels));
    }

    [Fact]
    public async Task The_words_that_begin_a_statement_come_where_statements_are_written_and_nowhere_else()
    {
        // In the initializer of a member an expression is written, and not a statement: it is in @code all the same.
        var initializer = await Offered(In("private int Step = |"));
        foreach (var name in new[] { "count", "Rows", "new", "int" }) Assert.Contains(name, Labels(initializer));
        Assert.DoesNotContain(initializer, item => item.Label is "if" or "return" or "var" or "foreach");

        // In the body of a method, of a lambda, of a local function.
        Assert.Contains("return", Labels(await Offered(In("private void Enter() { |"))));
        Assert.Contains("return", Labels(await Offered(In("private Func<int> Make = () => { return |"))));
        Assert.Contains("return", Labels(await Offered(In("private int Count() { int Local() { return |"))));
        // In the template too, in a lambda of the user's own.
        Assert.Contains("return", Labels(await Offered(Page("<TextBlock Text=\"@Rows.Count(r => { return |\" />"))));
        // In the value of an attribute an expression is written.
        Assert.DoesNotContain(await Offered(Page("<TextBlock Text=\"@|\" />")), item => item.Label is "if" or "return");
    }

    [Fact]
    public async Task After_a_dot_in_the_code_come_the_members_of_what_stands_before_it()
    {
        const string body = """
            private void Enter() {
                var row = Rows[0];
                row.|
            }
            """;
        Assert.Equal(new[] { "Key", "Title" }, Labels(await Offered(In(body)))[..2]);

        // Of the component itself: what is private too, and nothing of what Arazor made up for it.
        var own = await Offered(In("private void Enter() {\n        this.|\n    }"));
        Assert.Contains("Enter", Labels(own));
        Assert.Contains("Rows", Labels(own));
        Assert.DoesNotContain(own, item => item.Label.StartsWith("__", StringComparison.Ordinal));

        // What is static of a type, and what a value has.
        var integer = await Offered(In("private void Enter() {\n        int.|\n    }"));
        Assert.Contains("Parse", Labels(integer));
        Assert.Contains("MaxValue", Labels(integer));
        var text = await Offered(In("private void Enter() {\n        name.|\n    }"));
        Assert.Contains("Length", Labels(text));
        Assert.DoesNotContain(text, item => item.Label is "Empty" or "Intern");

        // Through a "?".
        Assert.Contains("CaretIndex", Labels(await Offered(In("private void Enter() {\n        box?.|\n    }"))));
    }

    [Fact]
    public async Task Where_a_type_is_written_come_the_types()
    {
        // After the modifiers of a member: a type, or another modifier.
        var member = await Offered(In("private |"));
        Assert.Equal(("System.Int32", 22), (One(member, "int").Detail, One(member, "int").Kind));
        Assert.Equal(("App.Views.Page.Row", 7), (One(member, "Row").Detail, One(member, "Row").Kind));
        Assert.Contains("Counter", Labels(member));
        foreach (var word in new[] { "static", "void", "class", "record", "event", "const" }) Assert.Contains(word, Labels(member));
        // "new" is there for what it is there, a modifier; and nothing of what is a member or a statement.
        Assert.Equal(14, One(member, "new").Kind);
        Assert.DoesNotContain(member, item => item.Label is "count" or "if");

        // The type of a parameter.
        var parameter = await Offered(In("private void Enter(int step, |"));
        Assert.Contains("Row", Labels(parameter));
        Assert.DoesNotContain(parameter, item => item.Label is "static" or "count");

        // After "new": what can be made.
        var made = await Offered(In("private void Enter() {\n        var x = new |"));
        Assert.Contains("Row", Labels(made));
        Assert.Contains("int", Labels(made));
        Assert.DoesNotContain(made, item => item.Label is "IDisposable" or "HorizontalAlignment" or "Math");

        // Where a statement is written "var" is one, as the word that begins one; in "foreach" as what takes the
        // place of the type.
        Assert.Contains("var", Labels(await Offered(In("private void Enter() {\n        | x = 1;"))));
        Assert.Contains("var", Labels(await Offered(In("private void Enter() {\n        foreach (|"))));
        Assert.DoesNotContain(await Offered(In("private | x = 1;")), item => item.Label == "var");

        // In a cast.
        Assert.Contains("Row", Labels(await Offered(In("private void Enter() {\n        var x = (|"))));
    }

    [Fact]
    public async Task Where_an_attribute_is_written_come_the_attributes_by_the_name_they_are_written_with()
    {
        var items = await Offered(In("[|"));
        var labels = Labels(items);
        foreach (var name in new[] { "State", "Param", "Derived", "Effect", "Obsolete" }) Assert.Contains(name, labels);
        Assert.All(items, item => Assert.False(item.Label.EndsWith("Attribute", StringComparison.Ordinal), item.Label));
        Assert.DoesNotContain(items, item => item.Label is "count" or "int" or "static");
        // And only what is typed of the name.
        var derived = One(await Offered(In("[Deri|")), "Derived");
        Assert.Equal(("Arazor.DerivedAttribute", 7), (derived.Detail, derived.Kind));
    }

    [Fact]
    public async Task The_properties_of_what_is_made_come_in_its_initializer()
    {
        Assert.Equal(new[] { "Key", "Title" }, Labels(await Offered(In("private void Enter() {\n        var r = new Row {\n            |\n        };"))));
        // Only what is typed of the name.
        Assert.Equal(new[] { "Title" }, Labels(await Offered(In("private void Enter() {\n        var r = new Row { Key = \"a\", Ti|"))));

        // Of a control: what can be set, and not what only reads, nor an event, nor a method, nor what is static.
        var box = await Offered(In("private void Enter() {\n        box = new TextBox {\n            |\n        };"));
        foreach (var name in new[] { "Text", "FontFamily", "IsReadOnly", "CaretIndex" }) Assert.Contains(name, Labels(box));
        Assert.DoesNotContain(box, item => item.Label is "TextChanged" or "Focus" or "TextProperty" or "Bounds" or "IsFocused");

        // Without the type written at the "new": it is what was written before.
        Assert.Equal(new[] { "Key", "Title" }, Labels(await Offered(In("private void Enter() {\n        Row r = new() {\n            |\n        };"))));
    }

    [Fact]
    public async Task In_the_braces_of_a_list_its_elements_are_written_which_are_expressions()
    {
        var list = await Offered("@using System.Collections.Generic\n\n" + In("private void Enter() {\n        var all = new List<Row> {\n            |\n        };"));
        foreach (var name in new[] { "new", "Rows", "Row" }) Assert.Contains(name, Labels(list));
        Assert.DoesNotContain(list, item => item.Label is "Count" or "Capacity" or "Add");
    }

    [Theory]
    [InlineData("private int |count = 0;")]
    [InlineData("private Row |row;")]
    [InlineData("private void Enter(int |step) { }")]
    [InlineData("private void Enter() {\n        var |x = 1;\n    }")]
    [InlineData("public class |Inner { }")]
    [InlineData("private void Enter() {\n        foreach (var |r in Rows) {\n        }\n    }")]
    public async Task Where_a_name_is_declared_nothing_is_offered(string code) => Assert.Empty(await Offered(In(code)));

    [Theory]
    [InlineData("private void Enter() {\n        var s = \"abc|\";\n    }")]
    [InlineData("private void Enter() {\n        var s = $\"abc|")]
    [InlineData("private void Enter() {\n        // |\n    }")]
    [InlineData("private void Enter() {\n        /* | */\n    }")]
    public async Task Inside_a_string_or_a_comment_nothing_is_offered(string code) => Assert.Empty(await Offered(In(code)));

    [Fact]
    public async Task While_the_diagnostics_are_off_the_C_sharp_is_offered_all_the_same()
    {
        using var editor = new SessionTests.Editor(_root, new ArazorSessionOptions { Diagnostics = false }, Project());
        editor.Open("Views/Counter.arazor", Counter);
        var (text, at) = Cursor(Page("<TextBlock Text=\"@cou|nt\" />"));
        // A file opened once the project is loaded, and one typed in after a change.
        editor.Open("Views/Page.arazor", "<StackPanel />\n");
        await editor.SettleAsync();
        editor.Open("Views/Another.arazor", "<StackPanel />\n");
        await editor.SettleAsync();
        editor.Replace("Views/Page.arazor", text);
        Assert.Contains("count", Labels((await editor.CompleteAsync("Views/Page.arazor", at)) ?? []));
    }

    // --- what an item is about ---

    [Fact]
    public void A_document_is_told_by_a_number_that_stays_its_own()
    {
        // A list of completion says its document in every item, by a number: the path would be said a thousand times.
        using var editor = Editor();
        var page = editor.Session.NumberOf(Full("Views/Page.arazor"));
        Assert.Equal(page, editor.Session.NumberOf(Full("Views/Page.arazor")));
        Assert.NotEqual(page, editor.Session.NumberOf(Full("Views/Counter.arazor")));
        Assert.Equal(Full("Views/Page.arazor"), editor.Session.PathOf(page));
        Assert.Null(editor.Session.PathOf(-1));
        Assert.Null(editor.Session.PathOf(100000));
    }

    [Fact]
    public async Task An_item_of_C_sharp_comes_without_what_it_is_about_and_is_described_when_asked()
    {
        var items = await Offered(Page("<TextBlock Text=\"@|\" />"));
        var enter = One(items, "Enter");
        // The list comes without it, with what to tell the item by.
        Assert.Null(enter.Documentation);
        Assert.NotNull(enter.Key);
        Assert.Equal(Full("Views/Page.arazor"), enter.Key!.Path);
        Assert.InRange(enter.Key.Number, 0, items.Count - 1);

        // Asked about, it is: as declared, and what its documentation says.
        Assert.Equal("```csharp\nprivate void App.Views.Page.Enter()\n```\n\n进去。", await _editor!.DescribeAsync(enter.Key));
        Assert.StartsWith("```csharp\nclass System.Math\n```", await _editor.DescribeAsync(One(items, "Math").Key!), StringComparison.Ordinal);
        Assert.StartsWith("```csharp\nprivate int App.Views.Page.count { get; set; }", await _editor.DescribeAsync(One(items, "count").Key!), StringComparison.Ordinal);
        // Each way there is to write it.
        var ways = (await _editor.DescribeAsync(One(items, "OnPropertyChanged").Key!))!;
        Assert.True(ways.Split("```csharp").Length - 1 >= 2, ways);

        // An item of the markup's is said whole, and needs nothing to be told by.
        var listBox = One(await Offered("<StackPanel>\n    <Lis|"), "ListBox");
        Assert.Null(listBox.Key);
        Assert.Contains("class Avalonia.Controls.ListBox", listBox.Documentation, StringComparison.Ordinal);
        // Nor a word of the language.
        Assert.Null(One(items, "new").Key);
        Assert.Null(One(items, "new").Documentation);
    }

    [Fact]
    public async Task What_an_item_was_is_not_known_after_nothing_asked_for_it()
    {
        var items = await Offered(Page("<TextBlock Text=\"@|\" />"));
        var key = One(items, "count").Key!;

        // Not a number of the list, not a document anything was offered for.
        Assert.Null(await _editor!.DescribeAsync(key with { Number = 100000 }));
        Assert.Null(await _editor.DescribeAsync(key with { Number = -1 }));
        Assert.Null(await _editor.DescribeAsync(key with { Path = Full("Views/Nowhere.arazor") }));
    }

    // --- when nothing can be said ---

    [Fact]
    public async Task While_the_C_sharp_of_the_project_is_not_compiled_no_C_sharp_is_offered()
    {
        async Task<string[]> Of(ProjectSnapshot project, string marked)
        {
            using var editor = new SessionTests.Editor(_root, null, project);
            editor.Open("Views/Counter.arazor", Counter);
            var (text, at) = Cursor(marked);
            editor.Open("Views/Page.arazor", text);
            await editor.SettleAsync();
            return Labels((await editor.CompleteAsync("Views/Page.arazor", at)) ?? []);
        }

        // A C# newer than the language server's compiler knows: the markup is offered all the same.
        var newer = Project(new ProjectOptions("App", "15.0", "enable", ["DEBUG", "TRACE"]));
        Assert.Empty(await Of(newer, Page("<TextBlock Text=\"@|\" />")));
        Assert.Empty(await Of(newer, In("private void Enter() {\n        |")));
        Assert.Contains("ListBox", await Of(newer, "<StackPanel>\n    <Lis|"));

        // A source generator that cannot be loaded.
        Write("Broken.Generator.dll", "This is not an assembly.");
        var broken = Project(analyzers: [Full("Broken.Generator.dll")]);
        Assert.Empty(await Of(broken, Page("<TextBlock Text=\"@count|\" />")));
        Assert.Empty(await Of(broken, In("private int x = |")));
        Assert.Contains("ListBox", await Of(broken, "<StackPanel>\n    <Lis|"));
    }

    [Fact]
    public async Task A_file_that_is_in_no_project_is_offered_no_C_sharp()
    {
        var loose = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(_root))!, "Loose", "Loose.arazor");
        using var editor = Editor();
        var (text, at) = Cursor("<StackPanel>\n    <TextBlock Text=\"@|");
        editor.Session.DidOpen(loose, text, 1);
        await editor.SettleAsync();
        Assert.Null(await editor.CompleteAsync(loose, at));
        Assert.Null(await editor.Session.DescribeCompletionAsync(new CompletionKey(loose, 0), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Asking_is_quick_enough_to_keep_up_with_typing()
    {
        async Task<(int Count, TimeSpan Took)> Time(string marked)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var count = (await Offered(marked)).Count;
            watch.Stop();
            return (count, watch.Elapsed);
        }

        var (names, cold) = await Time(Page("<TextBlock Text=\"@|\" />"));
        var (_, warm) = await Time(Page("<TextBlock Text=\"@nam|\" />"));
        var (members, afterDot) = await Time(Page("<TextBlock Text=\"@box.|\" />"));
        var (types, inCode) = await Time(In("private |"));
        _output.WriteLine($"{names} names in {cold.TotalMilliseconds:F0} ms, a word of them {warm.TotalMilliseconds:F0} ms; {members} members {afterDot.TotalMilliseconds:F0} ms; {types} types {inCode.TotalMilliseconds:F0} ms");
        // Wide: a machine that is busy may take several times what this one does.
        Assert.True(cold < TimeSpan.FromSeconds(2), "The names took " + cold.TotalMilliseconds + " ms.");
        Assert.True(warm < TimeSpan.FromSeconds(1), "The word took " + warm.TotalMilliseconds + " ms.");
        Assert.True(afterDot < TimeSpan.FromSeconds(1), "The members took " + afterDot.TotalMilliseconds + " ms.");
    }

    // --- @style ---

    [Fact]
    public async Task The_expression_of_a_rule_is_C_sharp_as_the_value_of_an_attribute_is()
    {
        // What the rule's value may name: the members of the component, as anywhere in its markup; and behind a dot,
        // the members of what stands before it.
        Assert.Contains("name", Labels(await Offered("<StackPanel />\n\n@style {\n    <Button Background=\"@(nam|)\" />\n}\n\n" + Code)));
        Assert.Contains("Title", Labels(await Offered("<StackPanel />\n\n@style {\n    <Button Background=\"@(Rows[0].|)\" />\n}\n\n" + Code)));
    }
}
