using System.Linq;
using Arazor.Generator;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// A file as an editor has it at every keystroke: a call not closed yet, a block or a tag not closed yet. The build
/// fails on it as before (ARZ0001 is an error); what the file says up to there, and behind it, is read all the same,
/// for the editor to answer of it. Where the reading really stops, what was read before is kept.
/// </summary>
public sealed class ParserRecoveryTests
{
    private const string File = "/src/Page.arazor";

    private static ArzOutput Emitted(string source)
    {
        var compilation = CSharpCompilation.Create("ArazorRecoveryTest",
            new[] { CSharpSyntaxTree.ParseText("// anchor: gives the compilation parse options", GeneratorTests.ParseOptions) }, GeneratorTests.References());
        return ArzCompiler.Run(new[] { ArzFile.Parse(File, source, null) }, compilation, TestContext.Current.CancellationToken).Outputs.Single();
    }

    /// <summary>The one thing said of a file, with the line it is said on.</summary>
    private static (string Id, string Message, int Line) Only(string source)
    {
        var (_, diagnostics) = ArzParser.Parse(source, File);
        var said = Assert.Single(diagnostics);
        return (said.Id, said.Message, source.Substring(0, said.Offset).Count('\n'));
    }

    private static string Generated(string source) => Emitted(source).Source!;

    [Fact]
    public void A_call_not_closed_yet_in_an_attribute_value_keeps_the_rest_of_the_file()
    {
        const string page = "<StackPanel>\n    <TextBlock Text=\"@Worker.Add(1,\" />\n    <TextBlock Text=\"@count\" />\n</StackPanel>\n\n@code {\n    [State] private int count = 0;\n}\n";

        Assert.Equal(("ARZ0001", "属性值里的表达式没有闭合", 1), Only(page));
        var output = Emitted(page);
        // The call as typed, the element behind it, the code block behind that.
        Assert.Contains("Worker.Add(1,", output.Source!, StringComparison.Ordinal);
        Assert.Contains("__sig_count", output.Source!, StringComparison.Ordinal);
        Assert.Equal("Worker.Add(1,", output.Fragments.Select(fragment => output.Source!.Substring(fragment.Start, fragment.Length)).Single(code => code.StartsWith("Worker.Add", StringComparison.Ordinal)));
    }

    [Fact]
    public void A_call_not_closed_yet_in_markup_ends_with_its_line()
    {
        const string page = "<TextBlock>剩余 @Worker.Add(1,\n项 @count</TextBlock>\n";

        Assert.Equal(("ARZ0001", "表达式没有闭合", 0), Only(page));
        var root = ArzFile.Parse(File, page, null).Document!.Root!;
        Assert.Equal("Worker.Add(1,", root.Children.OfType<ArzExpression>().First().Code);
        Assert.Contains(root.Children.OfType<ArzText>(), text => text.Value.Contains("项 ", StringComparison.Ordinal));
        Assert.Equal("count", root.Children.OfType<ArzExpression>().Last().Code);
    }

    [Theory]
    [InlineData("@if (Ok) {", "模板块没有闭合的 '}'")]
    [InlineData("@if (Ok) { <TextBlock Text=\"a\" /> } else {", "模板块没有闭合的 '}'")]
    [InlineData("@foreach (var item in Items) {", "模板块没有闭合的 '}'")]
    [InlineData("@switch (Ok) {\n        case 1:", "@switch 块没有闭合的 '}'")]
    [InlineData("@if (Ok", "括号没有闭合")]
    public void A_block_not_closed_yet_keeps_what_was_read(string open, string message)
    {
        var page = "<StackPanel>\n    <TextBlock Text=\"before\" />\n    " + open + "\n        <TextBlock Text=\"@count\" />\n";

        Assert.Equal(("ARZ0001", message, 2), Only(page));
        Assert.Contains("\"before\"", Generated(page), StringComparison.Ordinal);
    }

    [Fact]
    public void A_code_block_not_closed_yet_is_code_all_the_same()
    {
        const string page = "<TextBlock Text=\"@count\" />\n\n@code {\n    [State] private int count = 0;\n";

        Assert.Equal(("ARZ0001", "@code 块没有闭合的 '}'", 2), Only(page));
        // Between the "{" and the end of the file, as it is written.
        Assert.Equal("\n    [State] private int count = 0;\n", ArzFile.Parse(File, page, null).Document!.Code);
        Assert.Contains("__sig_count", Generated(page), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("<StackPanel>\n    <TextBlock Text=\"x\" />\n", "标签 <StackPanel> 没有闭合")]
    [InlineData("<StackPanel>\n    <TextBlock Text=\"x\"", "<TextBlock> 的属性区域没有结束（缺少 '>'）")]
    [InlineData("<StackPanel>\n    <Grid>\n        <Border", "<Border> 的属性区域没有结束（缺少 '>'）")]
    [InlineData("<StackPanel>\n    @if (Ok) {\n        <TextBlock Text=\"x\" />\n", "模板块没有闭合的 '}'")]
    public void A_tag_not_closed_yet_is_said_once_of_the_innermost_thing_the_file_ends_in(string page, string message)
    {
        var said = Only(page);
        Assert.Equal(("ARZ0001", message), (said.Id, said.Message));
        var generated = Generated(page);
        Assert.Contains("Controls.StackPanel()", generated, StringComparison.Ordinal);
        // Nothing of what is in it is lost with the end of the file.
        Assert.Contains(page.Contains("Grid", StringComparison.Ordinal) ? "Controls.Grid()" : "\"x\"", generated, StringComparison.Ordinal);
    }

    [Fact]
    public void A_style_sheet_or_theme_not_closed_yet_keeps_what_is_in_it()
    {
        const string sheet = "@style {\n    <Button Classes=\"primary\" />\n";
        Assert.Equal(("ARZ0001", "@style 块没有闭合的 '}'", 0), Only(sheet));
        var styleDocument = ArzFile.Parse(File, sheet, null).Document!;
        Assert.True(styleDocument.IsStyleSheet);
        Assert.Single(styleDocument.Styles);

        const string theme = "@theme {\n    Brand: #2563EB;\n    @dark {\n        Brand: #60A5FA;\n";
        Assert.Equal(("ARZ0001", "@dark 块没有闭合的 '}'", 2), Only(theme));
        var themeDocument = ArzFile.Parse(File, theme, null).Document!;
        Assert.True(themeDocument.IsStyleSheet);
        Assert.Equal([false, true], themeDocument.Theme!.Variables.Select(variable => variable.Dark));
    }

    [Fact]
    public void A_close_tag_that_does_not_match_keeps_the_file_and_says_what_follows_from_it()
    {
        const string page = "<StackPanel>\n    <Button>oops\n</StackPanel>";

        var (document, diagnostics) = ArzParser.Parse(page, File);
        Assert.Equal("StackPanel", document.Root?.Tag);
        // The tag that is not the one waited for, where it is; and then the one that stays open because of it.
        Assert.Equal(2, diagnostics.Count);
        var mismatch = Assert.Single(diagnostics, said => said.Id == "ARZ0003");
        Assert.Equal(2, page.Substring(0, mismatch.Offset).Count('\n'));
        var open = Assert.Single(diagnostics, said => said.Id == "ARZ0001");
        Assert.Equal(("标签 <StackPanel> 没有闭合", 0), (open.Message, page.Substring(0, open.Offset).Count('\n')));
        // And what is made of it compiles: under dotnet watch it is what the running app is given while the file is still being written.
        Assert.Contains("oops", Generated(page), StringComparison.Ordinal);
        Assert.DoesNotContain("__arzUnparsed", Generated(page), StringComparison.Ordinal);
    }

    [Fact]
    public void Where_the_reading_stops_what_was_read_before_is_kept()
    {
        const string page = "<TextBlock Text=\"@count\" />\n@for (var i = 0; i < 3; i++) { }\n<TextBlock Text=\"later\" />\n";

        // Said of where it stopped, and of nothing else: that the top is not one element is not the matter.
        var (document, diagnostics) = ArzParser.Parse(page, File);
        var said = Assert.Single(diagnostics);
        Assert.Equal("ARZ0001", said.Id);
        Assert.Equal(1, page.Substring(0, said.Offset).Count('\n'));
        Assert.Equal("TextBlock", document.Root?.Tag);
        var generated = Generated(page);
        Assert.Contains("ToText(count)", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("later", generated, StringComparison.Ordinal);

        // Nothing read before: a class that says so of itself, as before.
        const string first = "<TextBlock Text=\"oops\n</TextBlock>\n";
        Assert.Contains("could not be parsed", Generated(first), StringComparison.Ordinal);
        Assert.Contains("private const bool __arzUnparsed = true;", Generated(first), StringComparison.Ordinal);
        Assert.Equal(("ARZ0001", "属性值缺少结束引号", 0), Only(first));
    }
}
