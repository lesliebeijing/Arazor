using System.Text;
using LogLens.Services;
using Xunit;

namespace LogLens.Tests;

public sealed class LineFramerTests
{
    [Fact]
    public void Splits_lf_and_crlf_lines()
    {
        var framer = new LineFramer();

        var lines = framer.Feed(Encoding.UTF8.GetBytes("one\r\ntwo\nthree\n"));

        Assert.Equal(new[] { "one", "two", "three" }, lines);
        Assert.False(framer.HasPendingLine);
    }

    [Fact]
    public void A_partial_line_waits_for_its_newline()
    {
        var framer = new LineFramer();

        Assert.Empty(framer.Feed(Encoding.UTF8.GetBytes("partial")));
        Assert.True(framer.HasPendingLine);
        Assert.Equal(new[] { "partial" }, framer.Feed(Encoding.UTF8.GetBytes("\n")));
        Assert.False(framer.HasPendingLine);
    }

    [Fact]
    public void A_multibyte_character_can_be_split_between_feeds()
    {
        var bytes = Encoding.UTF8.GetBytes("信息\n");
        for (var split = 1; split < bytes.Length; split++)
        {
            var framer = new LineFramer();
            var lines = new List<string>();
            lines.AddRange(framer.Feed(bytes.AsSpan(0, split)));
            lines.AddRange(framer.Feed(bytes.AsSpan(split)));
            Assert.Equal(new[] { "信息" }, lines);
        }
    }

    [Fact]
    public void A_utf8_bom_is_removed_even_when_split()
    {
        var bytes = Encoding.UTF8.GetBytes("\uFEFFline\n");
        for (var split = 1; split < bytes.Length; split++)
        {
            var framer = new LineFramer();
            var lines = new List<string>();
            lines.AddRange(framer.Feed(bytes.AsSpan(0, split)));
            lines.AddRange(framer.Feed(bytes.AsSpan(split)));
            Assert.Equal(new[] { "line" }, lines);
        }
    }

    [Fact]
    public void Reset_drops_a_pending_line_and_the_decoder_state()
    {
        var framer = new LineFramer();
        framer.Feed(Encoding.UTF8.GetBytes("partial"));

        framer.Reset();

        Assert.False(framer.HasPendingLine);
        Assert.Equal(new[] { "new" }, framer.Feed(Encoding.UTF8.GetBytes("new\n")));
    }

    [Fact]
    public void A_too_long_line_is_cut_and_marked_until_its_newline()
    {
        var framer = new LineFramer(maxLineChars: 5);

        var lines = framer.Feed(Encoding.UTF8.GetBytes("abcdefghij\nnext\n"));

        Assert.Equal(new[] { "abcde" + LineFramer.TruncatedMarker, "next" }, lines);
    }

    [Fact]
    public void A_line_at_the_limit_is_not_marked()
    {
        var framer = new LineFramer(maxLineChars: 5);

        Assert.Equal(new[] { "abcde" }, framer.Feed(Encoding.UTF8.GetBytes("abcde\n")));
    }
}
