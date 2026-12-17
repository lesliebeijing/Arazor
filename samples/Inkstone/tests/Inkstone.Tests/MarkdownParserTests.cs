using Inkstone.Models;
using Inkstone.Services;
using Xunit;

namespace Inkstone.Tests;

public sealed class MarkdownParserTests
{
    [Fact]
    public void Parses_headings_paragraphs_code_quotes_lists_and_rules()
    {
        var blocks = MarkdownParser.Parse("""
            # Heading

            Hello *world*.

            ```csharp
            var x = 1;
            ```

            > a quote

            - one
            - two

            1. first
            2. second

            ---
            """);

        Assert.Collection(blocks,
            b => Assert.Equal(1, Assert.IsType<MdHeading>(b).Level),
            b => Assert.IsType<MdParagraph>(b),
            b =>
            {
                var code = Assert.IsType<MdCode>(b);
                Assert.Equal("csharp", code.Language);
                Assert.Equal("var x = 1;", code.Code);
            },
            b => Assert.IsType<MdQuote>(b),
            b =>
            {
                var list = Assert.IsType<MdList>(b);
                Assert.False(list.Ordered);
                Assert.Equal(2, list.Items.Count);
                Assert.Equal("•", list.Items[0].Marker);
            },
            b =>
            {
                var list = Assert.IsType<MdList>(b);
                Assert.True(list.Ordered);
                Assert.Equal("1.", list.Items[0].Marker);
                Assert.Equal("2.", list.Items[1].Marker);
            },
            b => Assert.IsType<MdRule>(b));
        Assert.All(blocks, b => Assert.NotEqual("", b.Key));
    }

    [Fact]
    public void Parses_emphasis_code_links_escapes_and_unmatched_delimiters()
    {
        var paragraph = Assert.IsType<MdParagraph>(MarkdownParser.Parse("A **bold** *em* `code` [site](https://example.com) \\*no\\*").Single());
        var inlines = paragraph.Inlines;

        Assert.Equal("A ", Assert.IsType<MdText>(inlines[0]).Text);
        Assert.Equal("bold", Assert.IsType<MdText>(Assert.Single(inlines.OfType<MdStrong>().Single().Inlines)).Text);
        Assert.Equal("em", Assert.IsType<MdText>(Assert.Single(inlines.OfType<MdEmphasis>().Single().Inlines)).Text);
        Assert.Equal("code", inlines.OfType<MdCodeSpan>().Single().Code);
        var link = inlines.OfType<MdLink>().Single();
        Assert.Equal("https://example.com", link.Url);
        Assert.Equal("site", Assert.IsType<MdText>(Assert.Single(link.Inlines)).Text);
        Assert.Contains(inlines.OfType<MdText>(), text => text.Text.Contains("*no*"));

        var unmatched = Assert.IsType<MdParagraph>(MarkdownParser.Parse("**open `unfinished").Single());
        Assert.DoesNotContain(unmatched.Inlines, inline => inline is MdStrong or MdCodeSpan);
        Assert.Contains(unmatched.Inlines, inline => inline is MdText text && text.Text.Contains("**open"));
    }

    [Fact]
    public void Parses_hard_and_soft_line_breaks()
    {
        var soft = Assert.IsType<MdParagraph>(MarkdownParser.Parse("one\ntwo").Single());
        Assert.DoesNotContain(soft.Inlines, inline => inline is MdHardBreak);
        Assert.Contains("one two", string.Concat(soft.Inlines.OfType<MdText>().Select(text => text.Text)));

        var hard = Assert.IsType<MdParagraph>(MarkdownParser.Parse("one  \ntwo").Single());
        Assert.Single(hard.Inlines.OfType<MdHardBreak>());
        Assert.Equal("one", Assert.IsType<MdText>(hard.Inlines[0]).Text);
        Assert.Equal("two", Assert.IsType<MdText>(hard.Inlines[^1]).Text);

        var slash = Assert.IsType<MdParagraph>(MarkdownParser.Parse("one\\\ntwo").Single());
        Assert.Single(slash.Inlines.OfType<MdHardBreak>());
    }

    [Fact]
    public void Recognizes_image_blocks_and_resolves_relative_paths()
    {
        var directory = TestData.NewDirectory();
        var blocks = MarkdownParser.Parse("![A caption](images/cover.png \"Cover\")\n\nText ![inline](x.png) here", directory);

        var image = Assert.IsType<MdImageBlock>(blocks[0]);
        Assert.Equal("A caption", image.Alt);
        Assert.Equal("Cover", image.Title);
        Assert.False(image.IsRemote);
        Assert.Equal(Path.Combine(directory, "images", "cover.png"), image.ResolvedPath);

        var paragraph = Assert.IsType<MdParagraph>(blocks[1]);
        var inlineImage = Assert.Single(paragraph.Inlines.OfType<MdImageInline>());
        Assert.Equal(Path.Combine(directory, "x.png"), inlineImage.ResolvedPath);

        var remote = Assert.IsType<MdImageBlock>(MarkdownParser.Parse("![remote](https://example.com/a.png)", directory).Single());
        Assert.True(remote.IsRemote);
        Assert.Null(remote.ResolvedPath);
        var unsaved = Assert.IsType<MdImageBlock>(MarkdownParser.Parse("![local](cover.png)").Single());
        Assert.Null(unsaved.ResolvedPath);
        Assert.False(unsaved.IsRemote);
    }

    [Fact]
    public void Unclosed_fences_run_to_the_end_and_CRLF_and_BOM_are_normalized()
    {
        var blocks = MarkdownParser.Parse("\uFEFF# H\r\n\r\n```js\r\nalpha\r\nbeta");
        Assert.Equal(2, blocks.Count);
        Assert.Equal(1, Assert.IsType<MdHeading>(blocks[0]).Level);
        var code = Assert.IsType<MdCode>(blocks[1]);
        Assert.Equal("js", code.Language);
        Assert.Equal("alpha\nbeta", code.Code);
    }
}
