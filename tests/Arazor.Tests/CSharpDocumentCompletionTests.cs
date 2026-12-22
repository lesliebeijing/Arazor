using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Arazor.LanguageServer;
using Arazor.LanguageServer.Projects;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// What can be written where the cursor is in a C# file of the project: as what the C# of a component offers
/// (<see cref="CSharpCompletionTests"/>), read from the compilation that has the file as the editor has it. The cursor
/// stands where "|" does in the text of each case; it is not part of the text.
/// </summary>
public sealed class CSharpDocumentCompletionTests : IDisposable
{
    // A small project on disk, as a real one: its C# files are read from it.
    private readonly string _root = Path.Combine(Path.GetTempPath(), "arazor-csharp-document-" + Guid.NewGuid().ToString("N"), "App");
    private SessionTests.Editor? _editor;

    private const string Catalog = """
        using System;

        namespace App;

        public static class Catalog
        {
            public static string Title() => "目录";
            public static int Count { get; }
        }
        """;

    /// <summary>The file's head, as far as the class it declares opens.</summary>
    private const string Head = "using System;\n\nnamespace App;\n\npublic class Page\n{\n";

    public CSharpDocumentCompletionTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Services"));
        Directory.CreateDirectory(Path.Combine(_root, "Views"));
        File.WriteAllText(Full("App.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        File.WriteAllText(Full("Services/Catalog.cs"), Catalog);
        File.WriteAllText(Full("Views/Counter.arazor"), "<TextBlock Text=\"hi\" />\n");
        File.WriteAllText(Full("Views/Page.cs"), Head + "}\n");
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

    private SessionTests.Editor Editor() => new(_root, null, new ProjectSnapshot(Full("App.csproj"), GeneratorTests.ReferencePaths(),
        [Full("Services/Catalog.cs"), Full("Views/Page.cs")], [Full("Views/Counter.arazor")], Options, null));

    /// <summary>
    /// The class with a field and a method whose statements are being written: the cursor is in the statements, in what
    /// is being written there.
    /// </summary>
    private static string In(string statements) => Head + "    private int count = 0;\n\n    public void Enter()\n    {\n" + statements + "\n    }\n}\n";

    /// <summary>The class with what is being written where one of its members is declared.</summary>
    private static string Member(string declared) => Head + "    " + declared + "\n}\n";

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

    /// <summary>
    /// What is typed where the cursor is — the characters before it, as an editor counts lines and characters — and not
    /// where the same letters are written first in the file.
    /// </summary>
    private static TextRange Typed(string marked, int length)
    {
        var (text, at) = Cursor(marked);
        return DocumentText.Create(text).RangeOf(DocumentText.Create(text).OffsetAt(at) - length, length);
    }

    private async Task<IReadOnlyList<CompletionItem>> Offered(string marked)
    {
        var (text, at) = Cursor(marked);
        // One editor for them all: what is asked after the first is answered the way an editor's typing is, without
        // waiting for the project to be looked at again.
        if (_editor == null)
        {
            _editor = Editor();
            _editor.Open("Views/Page.cs", text);
            await _editor.SettleAsync();
        }
        else
        {
            _editor.Replace("Views/Page.cs", text);
        }
        return (await _editor.CompleteAsync("Views/Page.cs", at)) ?? [];
    }

    private static string[] Labels(IReadOnlyList<CompletionItem> items) => items.Select(item => item.Label).ToArray();

    private static CompletionItem One(IReadOnlyList<CompletionItem> items, string label) => Assert.Single(items, item => item.Label == label);

    private static int At(IReadOnlyList<CompletionItem> items, string label) => Labels(items).ToList().IndexOf(label);

    /// <summary>That each of the labels is offered.</summary>
    private static void Has(IReadOnlyList<CompletionItem> items, params string[] labels)
    {
        foreach (var label in labels) Assert.True(Labels(items).Contains(label), label + " is not offered; what is: " + string.Join(", ", Labels(items)));
    }

    /// <summary>That the labels come in the order given, the closest to the cursor first.</summary>
    private static void Order(IReadOnlyList<CompletionItem> items, params string[] closestFirst)
    {
        for (var index = 1; index < closestFirst.Length; index++)
            Assert.True(At(items, closestFirst[index - 1]) < At(items, closestFirst[index]), string.Join(", ", Labels(items)));
    }

    // --- in the statements of a method ---

    [Fact]
    public async Task In_the_statements_of_a_method_come_what_is_around_the_words_and_the_types()
    {
        var items = await Offered(In("        var total = count + 1;\n        |"));

        // The words that begin a statement are there too, where statements are written, and the types in scope.
        Has(items, "if", "foreach", "return", "var", "new", "null", "Console", "Catalog");
        // What is closest first: what the method has, then the class, then the words, then the types.
        Order(items, "total", "count", "if", "Catalog", "Console");
        // What the compiler makes of "var".
        Assert.Equal(("int", 6), (One(items, "total").Detail, One(items, "total").Kind));
    }

    [Fact]
    public async Task After_a_dot_come_the_members_of_what_stands_before_it()
    {
        // Of a value: what a string has, and not what is static.
        var text = await Offered(In("        string name = \"\";\n        name.|"));
        Has(text, "Length");
        Assert.DoesNotContain(text, item => item.Label is "Empty" or "Intern");

        // Of the class itself: what is private too.
        var own = await Offered(In("        this.|"));
        Has(own, "count", "Enter");

        // What is static of a type: of the project's, and of a referenced assembly's.
        Assert.Equal(["Count"], Labels(await Offered(In("        Catalog.Co|"))));
        var integer = await Offered(In("        int.|"));
        Has(integer, "Parse", "MaxValue");

        // Of what "var" was made to be.
        Has(await Offered(In("        var title = Catalog.Title();\n        title.|")), "Length");
    }

    [Fact]
    public async Task What_is_typed_of_the_name_is_what_is_offered_and_it_goes_in_its_place()
    {
        // Only what is typed of the name is the beginning of: the field, and the types that begin the same way, wherever
        // they are — once three letters are typed.
        var typed = In("        cou|");
        var items = await Offered(typed);
        Assert.Equal("count", Labels(items)[0]);
        Assert.All(Labels(items), label => Assert.StartsWith("cou", label, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(Typed(typed, "cou".Length), One(items, "count").Range);
        Assert.Equal("count", One(items, "count").Text);

        // In the middle of the word: the whole word is what the item goes in place of — found by what follows it, the
        // word being declared too in the file.
        var middle = In("        co|unt + 1;");
        var (whole, _) = Cursor(middle);
        var word = DocumentText.Create(whole).RangeOf(whole.IndexOf("count + 1", StringComparison.Ordinal), "count".Length);
        Assert.Equal(word, One(await Offered(middle), "count").Range);
    }

    // --- where a member is declared ---

    [Fact]
    public async Task Where_a_member_is_declared_come_the_types_and_the_words_that_declare_one()
    {
        // After the modifiers of a member: a type, or another modifier; nothing of what is a member or a statement.
        var member = await Offered(Member("private |"));
        Has(member, "int", "Page", "Catalog", "static", "void", "class", "const");
        Assert.Equal(("System.Int32", 22), (One(member, "int").Detail, One(member, "int").Kind));
        Assert.DoesNotContain(member, item => item.Label is "count" or "if" or "return");

        // The word first, and behind it a type of another namespace that begins the same way.
        var typed = await Offered(Member("publi|"));
        Assert.Equal("public", Labels(typed)[0]);
        Assert.All(Labels(typed), label => Assert.StartsWith("publi", label, StringComparison.OrdinalIgnoreCase));
    }

    // --- where nothing is written ---

    [Theory]
    [InlineData("        // |")]
    [InlineData("        // a comment|")]
    [InlineData("        // a comment |")]
    [InlineData("        /* | */")]
    [InlineData("        var text = \"in a string|\";")]
    [InlineData("        var s = $\"in an interpolated string|")]
    public async Task Where_nothing_is_written_nothing_is_offered(string statements) => Assert.Empty(await Offered(In(statements)));

    // --- a type that is not in scope ---

    private const string InItsMethod = "    private void Enter()\n    {\n        Stri|\n    }\n}\n";

    [Fact]
    public async Task A_type_that_is_not_in_scope_is_written_with_the_using_line_that_brings_it_in_scope()
    {
        // After the last of the file's "using" lines, on a line of its own; the empty line after it stays where it is.
        var builder = One(await Offered(Head + InItsMethod), "StringBuilder");
        var line = Assert.Single(builder.Additional);
        Assert.Equal(new TextRange(new TextPosition(1, 0), new TextPosition(1, 0)), line.Range);
        Assert.Equal("using System.Text;\n", line.Text);
        // Said of the item when the editor asks about it: its documentation, and the line choosing it writes.
        Assert.EndsWith("**接受后在本文件顶部加一行** `using System.Text;`。", await _editor!.DescribeAsync(builder.Key!), StringComparison.Ordinal);

        // Where the file has none: before the first thing it declares.
        var bare = "namespace App;\n\npublic class Page\n{\n" + InItsMethod;
        var first = Assert.Single(One(await Offered(bare), "StringBuilder").Additional);
        Assert.Equal(new TextRange(new TextPosition(0, 0), new TextPosition(0, 0)), first.Range);
        Assert.Equal("using System.Text;\n", first.Text);

        // After the last of many, and with the line endings of Windows.
        var windows = "using System;\r\nusing System.Collections.Generic;\r\n\r\nnamespace App;\r\n\r\npublic class Page\r\n{\r\n" + InItsMethod.Replace("\n", "\r\n", StringComparison.Ordinal);
        var last = Assert.Single(One(await Offered(windows), "StringBuilder").Additional);
        Assert.Equal(new TextRange(new TextPosition(2, 0), new TextPosition(2, 0)), last.Range);
        Assert.Equal("using System.Text;\r\n", last.Text);
    }

    [Fact]
    public async Task A_type_that_is_not_in_scope_comes_once_three_letters_of_its_name_are_typed()
    {
        Assert.DoesNotContain(await Offered(In("        St|")), item => item.Label == "StringBuilder");
        Has(await Offered(In("        Str|")), "StringBuilder");
    }
}
