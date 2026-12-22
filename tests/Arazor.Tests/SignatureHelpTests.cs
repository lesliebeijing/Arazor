using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Arazor.Generator;
using Arazor.LanguageServer;
using Arazor.LanguageServer.Projects;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// The signatures of the call the cursor is in the arguments of — in an expression of the markup, in the code block, in a
/// C# file — and which parameter the cursor is writing. The projects are made up here, as in the session tests.
/// </summary>
public sealed class SignatureHelpTests : IDisposable
{
    // A small project on disk, as a real one: its C# files are read from it.
    private readonly string _root = Path.Combine(Path.GetTempPath(), "arazor-signatures-" + Guid.NewGuid().ToString("N"), "App");

    private const string Worker = """
        namespace App;

        public static class Worker
        {
            public static int Add(int first, int second) => first + second;

            /// <summary>三个数相加。</summary>
            /// <param name="third">加在最前面的数。</param>
            public static int Add(int first, int second, int third) => third + first + second;

            public static int Run()
            {
                var total = Add(1, 2);
                return total;
            }
        }
        """;

    private const string Page = """
        <StackPanel>
            <TextBlock Text="@Math.Max(count, 2)" />
            <TextBlock Text="@Worker.Add(1, 2)" />
            <TextBlock Text="@Worker.Add(first: 1, second: 2)" />
            <TextBlock Text="@Worker.Add(second: 2, first: 1)" />
            <TextBlock Text="@Worker.Add("x", 2)" />
            <TextBlock Text="@Worker.Add("x", 2, 3)" />
            <TextBlock Text="@Worker.Add(1, 2, 3)" />
            <TextBlock Text="@Worker.Add(Math.Max(1, 2), 3)" />
            <TextBlock Text="@Scale(count)" />
            <TextBlock Text="@Mul(2)" />
        </StackPanel>

        @code {
            [State] private int count = 1;
            private Func<int, int> Mul = x => x * 2;

            /// <summary>按倍数放大。</summary>
            /// <param name="by">乘几倍。</param>
            private int Scale(int by) => count * by;

            private Thickness Frame() => new Thickness(1, 2, 3, 4);

            private void Make()
            {
                var scaled = Scale(1);
                var frame = new Border();
            }
        }
        """;

    public SignatureHelpTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Views"));
        Directory.CreateDirectory(Path.Combine(_root, "Services"));
        File.WriteAllText(Full("App.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        Write("Services/Worker.cs", Worker);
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

    private void Write(string path, string text) => File.WriteAllText(Full(path), text);

    private SessionTests.Editor Editor()
        => new(_root, null, new ProjectSnapshot(Full("App.csproj"), GeneratorTests.ReferencePaths(), [Full("Services/Worker.cs")], [Full("Views/Page.arazor")],
            new ProjectOptions("App", "latest", "enable", ["DEBUG", "TRACE"]), null));

    /// <summary>The position right after a piece of text: the cursor, just after a "(" or a ",".</summary>
    private static TextPosition After(string text, string piece) => On(text, piece, piece.Length);

    /// <summary>The position of the n-th character of a piece of text: where the cursor is.</summary>
    private static TextPosition On(string text, string piece, int into = 0)
    {
        var at = SessionTests.At(text, piece);
        return new TextPosition(at.Line, at.Character + into);
    }

    private async Task<SessionTests.Editor> Opened()
    {
        var editor = Editor();
        editor.Open("Views/Page.arazor", Page);
        await editor.SettleAsync();
        // What is wrong in the page is what two tests need to be wrong: arguments that fit no way of Add.
        Assert.Equal(2, editor.Last("Views/Page.arazor").Diagnostics.Count(diagnostic => diagnostic.Id == "CS1503"));
        Assert.DoesNotContain(editor.Last("Views/Page.arazor").Diagnostics, diagnostic => diagnostic.Id != "CS1503");
        return editor;
    }

    private static Task<SignatureHelpResult?> In(SessionTests.Editor editor, string piece, int into = 0)
        => editor.SignatureHelpAsync("Views/Page.arazor", On(Page, piece, into));

    private static Task<SignatureHelpResult?> RightAfter(SessionTests.Editor editor, string piece)
        => editor.SignatureHelpAsync("Views/Page.arazor", After(Page, piece));

    [Fact]
    public async Task In_an_expression_the_signature_of_what_is_called_is_given_with_the_parameter_the_cursor_is_in()
    {
        using var editor = await Opened();

        // The cursor right after "(": in the first parameter. Right after ",": in the second.
        var first = (await RightAfter(editor, "@Math.Max("))!;
        var second = (await RightAfter(editor, "@Math.Max(count,"))!;
        Assert.Equal(first.Signatures.Select(signature => signature.Label), second.Signatures.Select(signature => signature.Label));
        var signature = Assert.Single(first.Signatures);
        Assert.Equal("int Math.Max(int val1, int val2)", signature.Label);
        Assert.Equal(0, first.ActiveSignature);
        Assert.Equal(0, first.ActiveParameter);
        Assert.Equal(1, second.ActiveParameter);
        // Each parameter's place in the signature: the editor underlines that part of it.
        Assert.Equal([("val1", "int val1".Length), ("val2", "int val2".Length)], signature.Parameters.Select(parameter => (parameter.Name, parameter.End - parameter.Start)));
        Assert.All(signature.Parameters, parameter => Assert.Equal(parameter.Name, signature.Label.Substring(parameter.Start, parameter.End - parameter.Start).Split(' ').Last()));
    }

    [Fact]
    public async Task A_named_argument_names_the_parameter_it_is_for()
    {
        using var editor = await Opened();

        var help = (await RightAfter(editor, "@Worker.Add(first:"))!;
        var signature = Assert.Single(help.Signatures);
        Assert.Equal("int Worker.Add(int first, int second)", signature.Label);
        Assert.Equal(0, help.ActiveParameter);
        Assert.Equal(1, (await RightAfter(editor, "@Worker.Add(first: 1, second:"))!.ActiveParameter);
        // Named in the other order than they are declared: still the one it is for.
        Assert.Equal(1, (await RightAfter(editor, "@Worker.Add(second:"))!.ActiveParameter);
        Assert.Equal(0, (await RightAfter(editor, "@Worker.Add(second: 2, first:"))!.ActiveParameter);
    }

    [Fact]
    public async Task Where_the_arguments_fit_no_way_every_way_is_given_and_the_one_that_takes_what_is_typed_is_chosen()
    {
        using var editor = await Opened();

        // "x" fits neither: both ways are shown, the one that takes two (what is typed so far) first.
        var help = (await RightAfter(editor, "@Worker.Add(\"x\","))!;
        Assert.Equal(["int Worker.Add(int first, int second)", "int Worker.Add(int first, int second, int third)"], help.Signatures.Select(signature => signature.Label));
        Assert.Equal(0, help.ActiveSignature);
        Assert.Equal(1, help.ActiveParameter);
        // With a third argument on the way, the way that takes three is the one shown.
        var three = (await RightAfter(editor, "@Worker.Add(\"x\", 2,"))!;
        Assert.Equal(2, three.Signatures.Count);
        Assert.Equal(1, three.ActiveSignature);
        Assert.Equal(2, three.ActiveParameter);
        // Where they fit one way, that one is given.
        var fits = (await RightAfter(editor, "@Worker.Add(1, 2,"))!;
        Assert.Equal("int Worker.Add(int first, int second, int third)", Assert.Single(fits.Signatures).Label);
        Assert.Equal(0, fits.ActiveSignature);
        Assert.Equal(2, fits.ActiveParameter);
    }

    [Fact]
    public async Task In_a_call_inside_a_call_the_inner_one_is_shown_until_its_bracket_closes()
    {
        using var editor = await Opened();

        var inner = (await RightAfter(editor, "@Worker.Add(Math.Max(1,"))!;
        Assert.Equal("int Math.Max(int val1, int val2)", Assert.Single(inner.Signatures).Label);
        Assert.Equal(1, inner.ActiveParameter);
        // Right after the ")" of the inner call: the one around it, still in its first argument; behind its ",": in the second.
        var outer = (await RightAfter(editor, "@Worker.Add(Math.Max(1, 2)"))!;
        Assert.Equal("int Worker.Add(int first, int second)", Assert.Single(outer.Signatures).Label);
        Assert.Equal(0, outer.ActiveParameter);
        Assert.Equal(1, (await RightAfter(editor, "@Worker.Add(Math.Max(1, 2),"))!.ActiveParameter);
    }

    [Fact]
    public async Task A_list_that_is_not_closed_yet_is_still_where_the_cursor_is()
    {
        // While "(" or "," is typed, the call is not finished: what is asked for is what comes next.
        const string typing = "<StackPanel>\n    <TextBlock Text=\"@Worker.Add(1,\" />\n</StackPanel>\n";
        using var editor = Editor();
        editor.Open("Views/Page.arazor", typing);
        await editor.SettleAsync();

        // Said of the attribute all the same (the build fails on it), and answered from what was read.
        Assert.Equal("ARZ0001", Assert.Single(editor.Last("Views/Page.arazor").Diagnostics).Id);
        var help = (await editor.SignatureHelpAsync("Views/Page.arazor", After(typing, "@Worker.Add(1,")))!;
        Assert.Equal(["int Worker.Add(int first, int second)", "int Worker.Add(int first, int second, int third)"], help.Signatures.Select(signature => signature.Label));
        Assert.Equal(0, help.ActiveSignature);
        Assert.Equal(1, help.ActiveParameter);
    }

    [Fact]
    public async Task What_the_documentation_says_of_the_method_and_of_its_parameters_is_given_with_it()
    {
        using var editor = await Opened();

        var help = (await RightAfter(editor, "@Worker.Add(\"x\","))!;
        var signature = help.Signatures[1];
        Assert.Equal("三个数相加。", signature.Documentation);
        Assert.Equal([null, null, "加在最前面的数。"], signature.ParameterDocumentation);
        // The compiler's way of the two-parameter one: what it says of nothing.
        Assert.Null(help.Signatures[0].Documentation);
        Assert.All(help.Signatures[0].ParameterDocumentation, parameter => Assert.Null(parameter));
    }

    [Fact]
    public async Task In_the_code_block_the_signature_is_given_as_in_an_expression()
    {
        using var editor = await Opened();

        var help = (await RightAfter(editor, "= Scale("))!;
        var signature = Assert.Single(help.Signatures);
        Assert.Equal("int Scale(int by)", signature.Label);
        Assert.Equal("按倍数放大。", signature.Documentation);
        Assert.Equal(["乘几倍。"], signature.ParameterDocumentation);
        Assert.Equal(0, help.ActiveParameter);

        // A constructor, an indexer, and nothing where there are no arguments.
        var frame = (await RightAfter(editor, "new Thickness(1, 2,"))!;
        Assert.Equal("Thickness(double left, double top, double right, double bottom)", Assert.Single(frame.Signatures).Label);
        Assert.Equal(2, frame.ActiveParameter);
        var border = (await RightAfter(editor, "new Border("))!;
        Assert.Equal("Border()", Assert.Single(border.Signatures).Label);
        Assert.Empty(border.Signatures[0].Parameters);
        Assert.Equal(0, border.ActiveParameter);
    }

    [Fact]
    public async Task What_is_called_through_a_delegate_is_given_its_signature()
    {
        using var editor = await Opened();

        var help = (await RightAfter(editor, "@Mul("))!;
        Assert.Equal("int Func<int, int>.Invoke(int arg)", Assert.Single(help.Signatures).Label);
        Assert.Equal(0, help.ActiveParameter);
    }

    [Fact]
    public async Task In_a_C_sharp_document_the_signature_is_given_in_the_files_own_characters()
    {
        using var editor = Editor();
        editor.Open("Services/Worker.cs", Worker);
        await editor.SettleAsync();
        Task<SignatureHelpResult?> After(string piece) => editor.SignatureHelpAsync("Services/Worker.cs", SignatureHelpTests.After(Worker, piece));

        var help = (await After("var total = Add("))!;
        var signature = Assert.Single(help.Signatures);
        // Called from the class it is a method of: named without the class.
        Assert.Equal("int Add(int first, int second)", signature.Label);
        Assert.Equal(0, help.ActiveParameter);
        Assert.Equal(1, (await After("Add(1,"))!.ActiveParameter);
    }

    [Fact]
    public async Task There_is_nothing_where_the_cursor_is_in_no_arguments()
    {
        using var editor = await Opened();

        // On a tag, in the name of what is called, on the method's own declaration.
        Assert.Null(await editor.SignatureHelpAsync("Views/Page.arazor", On(Page, "<StackPanel", 3)));
        Assert.Null(await editor.SignatureHelpAsync("Views/Page.arazor", On(Page, "@Worker.Ad", 8)));
        Assert.Null(await editor.SignatureHelpAsync("Views/Page.arazor", On(Page, "private int Scale(int by)", "private int Sc".Length)));
        // Past the ")" of a call that is closed.
        Assert.Null(await RightAfter(editor, "@Mul(2)"));
    }
}
