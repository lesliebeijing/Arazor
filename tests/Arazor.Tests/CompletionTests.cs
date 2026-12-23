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
/// Where the cursor is in markup that is still being written. The cursor stands where "|" does in the text of each
/// case; it is not part of the text.
/// </summary>
public sealed class SpotterTests
{
    private static (string Text, Spot? Spot) Read(string marked)
    {
        var at = Cursor(marked);
        Assert.True(at >= 0, "The text says nowhere where the cursor is.");
        var text = marked.Remove(at, 1);
        return (text, Spotter.Find(text, at));
    }

    private static int Cursor(string marked) => marked.IndexOf('|');

    private static void IsSpot(string marked, SpotKind kind, string replaced, string prefix)
    {
        var (text, spot) = Read(marked);
        Assert.NotNull(spot);
        Assert.Equal(kind, spot.Kind);
        Assert.Equal(prefix, spot.Prefix);
        Assert.Equal(prefix, text.Substring(spot.Start, Cursor(marked) - spot.Start));
        Assert.Equal(replaced, text.Substring(spot.Start, spot.End - spot.Start));
        Assert.StartsWith(prefix, replaced, StringComparison.Ordinal);
    }

    private static void IsNothing(string marked) => Assert.Null(Read(marked).Spot);

    [Theory]
    [InlineData("<Lis|", "Lis", "Lis")]
    [InlineData("<|", "", "")]
    [InlineData("<|>", "", "")]
    [InlineData("<StackPanel>\n    <|", "", "")]
    [InlineData("<StackPanel>\n    <Bu|", "Bu", "Bu")]
    [InlineData("<List|Box Height=\"10\" />", "ListBox", "List")]
    [InlineData("<StackPanel>\n    😀 中文 <Bo|rder />\n</StackPanel>", "Border", "Bo")]
    [InlineData("<StackPanel>\n    a@@b <|", "", "")]
    [InlineData("@* 注释 <a b *@\n<Stack|Panel />", "StackPanel", "Stack")]
    [InlineData("剩余 <| 项", "", "")]
    [InlineData("<StackPanel>\n    or else <|", "", "")]
    public void After_a_bracket_the_cursor_is_in_the_name_of_a_tag(string marked, string replaced, string prefix)
        => IsSpot(marked, SpotKind.TagName, replaced, prefix);

    [Theory]
    [InlineData("<Lis|", false)]
    [InlineData("<StackPanel>\n    <|\n</StackPanel>", false)]
    [InlineData("<StackPanel>\n    <| \n</StackPanel>", false)]
    [InlineData("<But|ton Content=\"a", false)]
    [InlineData("<But|ton Content=\"a\" />", true)]
    [InlineData("<List|Box Height=\"10\" />", true)]
    [InlineData("<|>", true)]
    [InlineData("<StackPanel>\n    <Bu|>\n</StackPanel>", true)]
    // The ">" of an attribute value is not the end of the tag.
    [InlineData("<But|ton Content=\"a>b\" />", true)]
    [InlineData("<But|ton Content='a>b' />", true)]
    [InlineData("<But|ton Content=\"a>b\"", false)]
    public void A_tag_is_closed_only_when_its_own_bracket_is_there(string marked, bool closed)
        => Assert.Equal(closed, Read(marked).Spot!.TagClosed);

    [Theory]
    [InlineData("<ListBox |", "", "")]
    [InlineData("<ListBox Height=\"10\" |", "", "")]
    [InlineData("<ListBox Height=\"10\" |/>", "", "")]
    [InlineData("<ListBox |/>", "", "")]
    [InlineData("<ListBox |>", "", "")]
    [InlineData("<ListBox\n    Height=\"10\"\n    |", "", "")]
    [InlineData("<Button @autofocus |", "", "")]
    [InlineData("<ListBox Hei|", "Hei", "Hei")]
    [InlineData("<ListBox Hei|=\"10\" />", "Hei", "Hei")]
    [InlineData("<ListBox Hei|ght=\"10\" />", "Height", "Hei")]
    [InlineData("<ListBox Hei|ght=\"a>b\" />", "Height", "Hei")]
    [InlineData("<ListBox Hei|ght/>", "Height", "Hei")]
    [InlineData("<ListBox Grid.R|", "Grid.R", "Grid.R")]
    [InlineData("<ListBox Grid.|", "Grid.", "Grid.")]
    [InlineData("<ListBox @|", "@", "@")]
    [InlineData("<ListBox @onDouble|", "@onDouble", "@onDouble")]
    [InlineData("<ListBox @bind-Te|", "@bind-Te", "@bind-Te")]
    public void In_a_start_tag_after_a_space_the_cursor_is_in_the_name_of_an_attribute(string marked, string replaced, string prefix)
        => IsSpot(marked, SpotKind.AttributeName, replaced, prefix);

    [Theory]
    [InlineData("<ListBox Hei|=\"10\" />")]
    [InlineData("<ListBox Hei| = \"10\" />")]
    [InlineData("<ListBox Height|=\"10\" />")]
    public void An_attribute_whose_equals_sign_is_there_gets_no_value_added(string marked)
        => Assert.True(Read(marked).Spot!.ValueFollows);

    [Theory]
    [InlineData("<ListBox |")]
    [InlineData("<ListBox Hei|")]
    [InlineData("<ListBox @|")]
    public void An_attribute_that_is_only_a_name_so_far_gets_a_value(string marked)
        => Assert.False(Read(marked).Spot!.ValueFollows);

    [Theory]
    [InlineData("<ListBox HorizontalAlignment=\"Cen|ter\"", "HorizontalAlignment", "Center", "Cen")]
    [InlineData("<ListBox HorizontalAlignment=\"Cen|", "HorizontalAlignment", "Cen", "Cen")]
    [InlineData("<ListBox HorizontalAlignment=\"|", "HorizontalAlignment", "", "")]
    [InlineData("<ListBox HorizontalAlignment=\"|\"", "HorizontalAlignment", "", "")]
    [InlineData("<ListBox HorizontalAlignment=|", "HorizontalAlignment", "", "")]
    [InlineData("<ListBox HorizontalAlignment=| />", "HorizontalAlignment", "", "")]
    [InlineData("<ListBox HorizontalAlignment=|/>", "HorizontalAlignment", "", "")]
    [InlineData("<TextBlock Text='中|文' />", "Text", "中文", "中")]
    [InlineData("<Button Content=ok| />", "Content", "ok", "ok")]
    [InlineData("<TextBlock Foreground=\"#1E|293B\" />", "Foreground", "#1E293B", "#1E")]
    [InlineData("<Button Content=\"@(a|b)\" />", "Content", "@(a", "@(a")]
    [InlineData("<TextBlock Text=\"a @(x | y) b\" />", "Text", "a @(x ", "a @(x ")]
    public void After_an_equals_sign_or_an_opening_quote_the_cursor_is_in_the_value_of_that_attribute(string marked, string attribute, string replaced, string prefix)
    {
        IsSpot(marked, SpotKind.AttributeValue, replaced, prefix);
        Assert.Equal(attribute, Read(marked).Spot!.Attribute);
    }

    [Theory]
    [InlineData("<ListBox HorizontalAlignment=\"Cen|ter\"", true)]
    [InlineData("<ListBox HorizontalAlignment=|", false)]
    [InlineData("<ListBox HorizontalAlignment=| />", false)]
    public void A_value_is_quoted_when_the_cursor_is_inside_quotes_already(string marked, bool quoted)
        => Assert.Equal(quoted, Read(marked).Spot!.Quoted);

    [Theory]
    [InlineData("<ListBox Height=\"10\" Grid.Row=\"1\" |", new[] { "Height", "Grid.Row" })]
    [InlineData("<ListBox Height=\"10\" Hei|", new[] { "Height" })]
    [InlineData("<ListBox Height=\"10\" Grid.|", new[] { "Height" })]
    [InlineData("<Button @autofocus |", new[] { "@autofocus" })]
    [InlineData("<TextBox @bind-Text=\"Draft\" @bind:event=\"TextChanged\" |", new[] { "@bind-Text", "@bind:event" })]
    [InlineData("<ListBox\n    Height=\"10\"\n    |", new[] { "Height" })]
    [InlineData("<ListBox |", new string[0])]
    public void What_is_written_in_the_start_tag_already_is_known(string marked, string[] written)
        => Assert.Equal(written, Read(marked).Spot!.Written);

    [Theory]
    [InlineData("@foreach (var item in Rows) {\n    <|")]
    [InlineData("@foreach (var item in Rows) {\n    <CheckBox |")]
    [InlineData("@foreach (var item in Rows) {\n    文本 <|")]
    [InlineData("@foreach (var item in Rows) {\n    <CheckBox />\n    <|")]
    [InlineData("<StackPanel>\n    @foreach (var i in xs) {\n        <CheckBox |")]
    [InlineData("@foreach (var item in Rows) {\n    <CheckBox @|")]
    public void The_root_element_of_a_foreach_body_is_where_a_key_goes(string marked)
        => Assert.True(Read(marked).Spot!.RowRoot);

    [Theory]
    [InlineData("<StackPanel>\n    <CheckBox |")]
    [InlineData("@if (x) {\n    <CheckBox |")]
    [InlineData("@foreach (var item in Rows) {\n    @if (x) {\n        <CheckBox |")]
    [InlineData("@foreach (var item in Rows) {\n    <StackPanel>\n        <CheckBox |")]
    [InlineData("@foreach (var item in Rows) {\n    <CheckBox />\n}\n<|")]
    [InlineData("@if (a) {\n    <CheckBox />\n} else {\n    <|")]
    [InlineData("@foreach (var item in Rows) {\n    @if (x) {\n        <CheckBox />\n    } else {\n        <CheckBox |")]
    public void Anywhere_else_a_key_is_not_offered(string marked)
        => Assert.False(Read(marked).Spot!.RowRoot);

    [Theory]
    [InlineData("<Counter>\n    <|", "Counter")]
    [InlineData("<Counter>\n    <TextBlock |", "Counter")]
    [InlineData("<Counter>\n    <StackPanel />\n    <|", "Counter")]
    [InlineData("<Counter>\n    @if (x) { }\n    <|", "Counter")]
    [InlineData("<Counter>\n    @foreach (var i in xs) { <Button /> }\n    <|", "Counter")]
    [InlineData("<Counter>\n    <TextBlock Text=\"}\" />\n    @if (x) { <Button Tag=\"{}\" /> }\n    <|", "Counter")]
    [InlineData("<Counter>\n    <StackPanel>\n        <TextBlock |", "StackPanel")]
    [InlineData("<Counter>\n    <StackPanel>\n        <StackPanel />\n        <|", "StackPanel")]
    [InlineData("<Counter>\n    @if (x) {\n        <|", null)]
    [InlineData("<Counter>\n    <TextBlock />\n</Counter>\n<|", null)]
    public void The_element_this_one_lies_directly_in_is_known(string marked, string? parent)
        => Assert.Equal(parent, Read(marked).Spot!.Parent);

    [Theory]
    [InlineData("@if (x) {\n    <TextBlock />\n} else {\n    <CheckBox |")]
    [InlineData("@if (x) {\n    <TextBlock />\n}\nelse if (y) {\n    <CheckBox |")]
    [InlineData("@if (x) {\n    <TextBlock />\n}\n@else if (y) {\n    <CheckBox |")]
    [InlineData("@switch (x) {\n    case 1:\n        <CheckBox |")]
    [InlineData("@switch (x) {\n    case 1:\n        <TextBlock />\n    break;\n    default:\n        <CheckBox |")]
    [InlineData("<StackPanel>\n    @if (x) {\n        <TextBlock Text=\"a } b\" />\n    }\n    <CheckBox |")]
    [InlineData("<StackPanel>\n    @if (x) {\n        <TextBlock />\n    }\n}\n<CheckBox |")]
    [InlineData("<StackPanel>\n    @* <b> *@\n    <!-- <i> -->\n    <CheckBox |")]
    [InlineData("<StackPanel>\n    @(f(x < y)) <CheckBox |")]
    [InlineData("<StackPanel>\n    <Button Content=\"@(a < b)\" />\n    <CheckBox |")]
    public void What_is_passed_over_does_not_hide_what_is_after_it(string marked)
        => IsSpot(marked, SpotKind.AttributeName, "", "");

    [Theory]
    [InlineData("<StackPanel>\n    <|", "<StackPanel>")]
    [InlineData("@using Avalonia.Controls.Shapes\n\n<StackPanel>\n    <|", "<StackPanel>")]
    [InlineData("@namespace App\n\n@* 注释 *@\n<Stack|Panel />", "<StackPanel")]
    [InlineData("@using A;\n<Grid />\n<StackPanel>\n    <|", "<Grid")]
    [InlineData("@code { int x; }\n\n<StackPanel| />", "<StackPanel")]
    public void What_comes_before_the_first_tag_is_the_directives_of_the_file(string marked, string firstTag)
    {
        var (text, spot) = Read(marked);
        Assert.Equal(text.IndexOf(firstTag, StringComparison.Ordinal), spot!.PreambleEnd);
    }

    [Theory]
    [InlineData("<StackPanel>|")]
    [InlineData("<StackPanel />|")]
    [InlineData("<StackPanel>\n</Stack|Panel>")]
    [InlineData("<StackPanel>\n</StackPanel>|")]
    [InlineData("<ListBox Height=\"10\"| />")]
    [InlineData("<ListBox Height=\"10\"|")]
    [InlineData("<ListBox Height=\"10\"| Width=\"5\" />")]
    [InlineData("<ListBox |Height=\"10\" />")]
    [InlineData("<ListBox Height=\"10\" |Width=\"5\" />")]
    [InlineData("<ListBox /|>")]
    [InlineData("<ListBox Height |=\"10\">")]
    [InlineData("<ListBox Height= |\"10\">")]
    [InlineData("<ListBox HorizontalAlignment=|\"Left\" />")]
    [InlineData("<ListBox HorizontalAlignment=|Left />")]
    [InlineData("@if (a <| b) {\n    <TextBlock />\n}")]
    [InlineData("@foreach (var i in |xs) {\n    <TextBlock />\n}")]
    [InlineData("@foreach (var i in xs) |{\n    <TextBlock />\n}")]
    [InlineData("@if (x) {|\n    <TextBlock />\n}")]
    [InlineData("@if (x) {\n    <TextBlock />\n}|")]
    [InlineData("@if (x) {\n    <TextBlock />\n} else |")]
    [InlineData("@if (x) {\n    <TextBlock />\n} else if (|y) {\n}")]
    [InlineData("@code {\n    int x = 1; <|")]
    [InlineData("@code {\n    int x = \"{\"; <|")]
    [InlineData("@using Avalonia.Controls|.Shapes\n\n<StackPanel />")]
    [InlineData("@namespace App|\n\n<StackPanel />")]
    [InlineData("<StackPanel>\n    剩余 | 项\n</StackPanel>")]
    [InlineData("<StackPanel>\n    剩余 @Rows.Count| 项\n</StackPanel>")]
    [InlineData("<StackPanel>\n    剩余 @Rows|.Count 项\n</StackPanel>")]
    [InlineData("<StackPanel>\n    剩余 @(Rows.Count |) 项\n</StackPanel>")]
    [InlineData("<StackPanel>\n    剩余 @(Rows.Count |")]
    [InlineData("<StackPanel>\n    @* 注释 | *@\n</StackPanel>")]
    [InlineData("<StackPanel>\n    @* 注释 |\n</StackPanel>")]
    [InlineData("<StackPanel>\n    <!-- 注释 | -->\n</StackPanel>")]
    [InlineData("<StackPanel>\n    <!-- 注释 |\n</StackPanel>")]
    [InlineData("@switch (x) {\n    case |1:\n        <TextBlock />\n}")]
    [InlineData("@switch (x) {\n    case \"a:b\":\n        <TextBlock />\n    default|:\n        <Button />\n}")]
    [InlineData("@switch (x) {\n    case 1:\n        <TextBlock />\n    break|;\n}")]
    [InlineData("|")]
    [InlineData("|<StackPanel />")]
    public void Where_no_name_or_value_is_written_there_is_no_spot(string marked) => IsNothing(marked);

    [Fact]
    public void A_cursor_outside_the_text_is_the_nearest_one_inside()
    {
        Assert.Null(Spotter.Find("", 0));
        Assert.Null(Spotter.Find("", 5));
        Assert.Null(Spotter.Find("<StackPanel />", -1));
        Assert.Null(Spotter.Find("<StackPanel />", 1000));
        // Beyond the end: as at the end, where the whole of the word written there is what is being written.
        Assert.Equal(SpotKind.TagName, Spotter.Find("<Stack", 1000)!.Kind);
        Assert.Equal("Stack", Spotter.Find("<Stack", 1000)!.Prefix);
        Assert.Equal("StackPanel", Spotter.Find("<StackPanel", 1000)!.Prefix);
        Assert.Equal(SpotKind.AttributeName, Spotter.Find("<StackPanel ", 1000)!.Kind);
    }

    // --- where the cursor is in C#, and what closes what it leaves open ---

    private static (string Text, CodePlace? Code) ReadCode(string marked)
    {
        var at = Cursor(marked);
        Assert.True(at >= 0, "The text says nowhere where the cursor is.");
        var text = marked.Remove(at, 1);
        return (text, Spotter.Read(text, at).Code);
    }

    private static void IsCode(string marked, CodeKind kind, string closers)
    {
        var (text, code) = ReadCode(marked);
        Assert.NotNull(code);
        Assert.Equal(kind, code.Kind);
        Assert.Equal(closers, code.Closers);
        // On a line that names a namespace nothing is open at the cursor, and the file is whole as far as it.
        if (kind == CodeKind.Using) return;
        // Put behind the cursor — after a name put where the cursor is — what comes before it reads as a whole file.
        var whole = text[..Cursor(marked)] + "x" + code.Closers;
        Assert.True(ArzFile.Parse(Path.Combine(Path.GetTempPath(), "Page.arazor"), whole, "App").Document is { Root: not null }, whole);
    }

    [Theory]
    // In the value of an attribute: the brackets the C# leaves open, the quote, the tag, what is around it.
    [InlineData("<StackPanel>\n    <TextBlock Text=\"@|\" />", "Value", "\"/></StackPanel>")]
    [InlineData("<StackPanel>\n    <TextBlock Text=\"@cou|\" />", "Value", "\"/></StackPanel>")]
    [InlineData("<StackPanel>\n    <Button Content=\"@(a + (b|", "Value", "))\"/></StackPanel>")]
    [InlineData("<StackPanel>\n    <Button Content=\"@(new[] { 1, 2|", "Value", "})\"/></StackPanel>")]
    [InlineData("<StackPanel>\n    <Button Content=\"@(names[0|", "Value", "])\"/></StackPanel>")]
    // What is in a comment of the C# is not read.
    [InlineData("<StackPanel>\n    <Button Content=\"@(a /* ( */ + (b|", "Value", "))\"/></StackPanel>")]
    // What is in a string of it is not either.
    [InlineData("<StackPanel>\n    @if (names.Contains(\"(x\") && (a|", "Condition", ")) {}</StackPanel>")]
    [InlineData("<StackPanel>\n    <Button @onClick=\"Ent|", "Value", "\"/></StackPanel>")]
    // A literal is left the same way; whether it is C# is for the one asking to say.
    [InlineData("<StackPanel>\n    <TextBlock Text=\"Hel|\" />", "Value", "\"/></StackPanel>")]
    [InlineData("<StackPanel>\n    <ListBox HorizontalAlignment=Cen| />", "Value", "/></StackPanel>")]
    [InlineData("<StackPanel>\n    <Border>\n        <TextBlock Text=\"@(a|", "Value", ")\"/></Border></StackPanel>")]
    [InlineData("<StackPanel>\n    @foreach (var row in Rows) {\n        <TextBlock Text=\"@row.|", "Value", "\"/>}</StackPanel>")]
    // In text, after an "@": an expression on its own, or one in brackets.
    [InlineData("<StackPanel>\n    @cou|", "Text", "</StackPanel>")]
    [InlineData("<StackPanel>\n    剩余 @Rows.Count| 项", "Text", "</StackPanel>")]
    [InlineData("<StackPanel>\n    @(cou|", "Text", ")</StackPanel>")]
    [InlineData("<StackPanel>\n    @(Rows.Count|", "Text", ")</StackPanel>")]
    // In the condition of a block.
    [InlineData("<StackPanel>\n    @if (a <| b) {\n        <TextBlock />\n    }", "Condition", ") {}</StackPanel>")]
    [InlineData("<StackPanel>\n    @foreach (var i in |xs) {\n        <TextBlock />\n    }", "Condition", ") {}</StackPanel>")]
    [InlineData("<StackPanel>\n    @switch (x|", "Condition", ") {}</StackPanel>")]
    [InlineData("<StackPanel>\n    @if (rows.Any(r => (r.Key|", "Condition", "))) {}</StackPanel>")]
    // In the C# of a file: the brackets of what is open there, and the block itself.
    [InlineData("<StackPanel />\n\n@code {\n    int x = <|", "Code", "}")]
    [InlineData("<StackPanel />\n\n@code {\n    void M() {|", "Code", "}}")]
    [InlineData("<StackPanel />\n\n@code {\n    int x = 1;\n    if (x > 0) {\n        |", "Code", "}}")]
    [InlineData("<StackPanel />\n\n@code {\n    var a = new[] {\n        |", "Code", "}}")]
    [InlineData("<StackPanel />\n\n@code {\n    var s = \"{\";\n    |", "Code", "}")]
    [InlineData("<StackPanel />\n\n@code {\n    // ( {\n    int x = <|", "Code", "}")]
    // What a @using or a @namespace names, behind its keyword up to its ";" or its line break: nothing is open there.
    // What a case is on: the ":" ends it and a "break" the branch.
    [InlineData("<StackPanel>\n    @switch (x) {\n        case Cou|", "Condition", ":break;}</StackPanel>")]
    [InlineData("<StackPanel>\n    @switch (x) {\n        case |", "Condition", ":break;}</StackPanel>")]
    [InlineData("@using Avalonia.Controls|.Shapes\n\n<StackPanel />", "Using", "")]
    [InlineData("@namespace App|\n\n<StackPanel />", "Using", "")]
    [InlineData("@using |\n\n<StackPanel />", "Using", "")]
    [InlineData("@using static System.Math|\n\n<StackPanel />", "Using", "")]
    [InlineData("<StackPanel />\n@using System.|", "Using", "")]
    public void Where_C_sharp_is_written_the_place_says_what_kind_it_is_and_what_closes_it(string marked, string kind, string closers)
        => IsCode(marked, Enum.Parse<CodeKind>(kind), closers);

    [Theory]
    [InlineData("|")]
    [InlineData("剩余 | 项")]
    [InlineData("<StackPanel>|")]
    // Behind the ";" of a @using line, and what an @accessibility names.
    [InlineData("@using System.Linq;|\n\n<StackPanel />")]
    [InlineData("@accessibility |public\n\n<StackPanel />")]
    [InlineData("@* 注释 | *@\n<StackPanel />")]
    [InlineData("<StackPanel>\n    <!-- 注释 | -->\n</StackPanel>")]
    public void Where_no_C_sharp_is_written_there_is_no_place_in_it(string marked) => Assert.Null(ReadCode(marked).Code);

    [Fact]
    public void Inside_a_string_that_is_not_closed_yet_nothing_can_be_made_of_what_comes_before_the_cursor()
    {
        // The brackets in the string are not open ones, but the string itself is not whole: the file as it stands
        // does not read (said of its "("), and nothing is offered there — which is right, nothing is written in it
        // but text.
        var (text, code) = ReadCode("<StackPanel>\n    @if (names.Contains(\"(x|\") {\n    }");
        var whole = text[..Cursor("<StackPanel>\n    @if (names.Contains(\"(x|\") {\n    }")] + "x" + code!.Closers;
        Assert.Contains(ArzFile.Parse(Path.Combine(Path.GetTempPath(), "Page.arazor"), whole, "App").Diagnostics, diagnostic => diagnostic.Id == "ARZ0001");
    }

    [Theory]
    [InlineData("<StackPanel>\n    <Lis|")]
    [InlineData("<StackPanel>\n    <ListBox Height=\"10\" Wid|")]
    [InlineData("<StackPanel>\n    <ListBox HorizontalAlignment=\"Cen|\" />")]
    [InlineData("@foreach (var item in Rows) {\n    <CheckBox @|")]
    [InlineData("<Counter>\n    <TextBlock @slot=\"Hea|\" />")]
    [InlineData("@using Avalonia\n\n<StackPanel>\n    <ListBox Grid.R|")]
    [InlineData("@if (a < b) {\n    <StackPanel>\n        <TextBlock Text=\"a|b\" />")]
    [InlineData("<StackPanel>\n    <!-- 注释 |\n</StackPanel>")]
    [InlineData("<StackPanel>\n    @code {\n        var x = |\n    }\n</StackPanel>")]
    public void The_line_endings_of_Windows_put_the_cursor_in_the_same_place(string marked)
    {
        var (text, spot) = Read(marked);
        var (windows, found) = Read(marked.Replace("\n", "\r\n"));
        if (spot == null)
        {
            Assert.Null(found);
            return;
        }
        Assert.NotNull(found);
        Assert.Equal(spot.Kind, found.Kind);
        Assert.Equal(spot.Tag, found.Tag);
        Assert.Equal(spot.Attribute, found.Attribute);
        Assert.Equal(spot.Prefix, found.Prefix);
        Assert.Equal(spot.Written, found.Written);
        Assert.Equal(spot.TagClosed, found.TagClosed);
        Assert.Equal(spot.ValueFollows, found.ValueFollows);
        Assert.Equal(spot.Quoted, found.Quoted);
        Assert.Equal(spot.RowRoot, found.RowRoot);
        Assert.Equal(spot.Parent, found.Parent);
        Assert.Equal(text.Substring(spot.Start, spot.End - spot.Start), windows.Substring(found.Start, found.End - found.Start));
    }

    // --- @style ---

    [Theory]
    [InlineData("@style {\n    <But|", "TagName", "But", "But")]
    [InlineData("@style {\n    <Button Classes=\"p|", "AttributeValue", "p", "p")]
    [InlineData("@style {\n    <Border>\n        <TextBlock Back|", "AttributeName", "Back", "Back")]
    [InlineData("<StackPanel />\n\n@style {\n    <Button Back|", "AttributeName", "Back", "Back")]
    public void Inside_a_style_block_a_rule_is_read_as_an_element_is(string marked, string kind, string replaced, string prefix)
        => IsSpot(marked, Enum.Parse<SpotKind>(kind), replaced, prefix);

    [Fact]
    public void What_lies_in_a_style_block_is_a_rule_and_what_does_not_is_not()
    {
        Assert.True(Read("@style {\n    <Button Back|").Spot!.InStyle);
        Assert.True(Read("@style {\n    <Border>\n        <Button Back|").Spot!.InStyle);
        Assert.False(Read("@style { <Button /> }\n\n<StackPanel>\n    <Button Back|").Spot!.InStyle);
        // "@style" with no block behind it is an expression, in the value of an attribute.
        Assert.False(Read("<StackPanel>\n    <Button Text=\"@style|\" />\n</StackPanel>").Spot!.InStyle);
    }

    [Fact]
    public void A_style_block_is_passed_over_with_what_comes_before_the_markup()
    {
        const string marked = "@style { <Button /> }\n@using System\n<StackPanel| />";
        Assert.Equal(marked.IndexOf("<StackPanel", StringComparison.Ordinal), Read(marked).Spot!.PreambleEnd); // where it begins
        // Inside the block, where the cursor is: the preamble ends where the block begins, not in it.
        Assert.Equal("@using System\n".Length, Read("@using System\n@style {\n    <Button Back|").Spot!.PreambleEnd);
    }

    [Fact]
    public void The_C_sharp_of_a_rule_is_closed_by_its_brackets_its_quote_its_tag_and_the_block()
    {
        var (text, code) = ReadCode("@style {\n    <Button Background=\"@(a + (b|");
        Assert.Equal(CodeKind.Value, code!.Kind);
        Assert.Equal("))\"/>}", code.Closers);
        Assert.True(ArzFile.Parse(Path.Combine(Path.GetTempPath(), "Page.arazor"), text[..Cursor("@style {\n    <Button Background=\"@(a + (b|")] + "x" + code.Closers + "\n\n<StackPanel />", "App").Document is { Root: not null, Styles.Count: 1 });
    }

}

/// <summary>
/// What the session offers where, as an editor asks it: the same editor the session tests drive, in the middle of
/// markup that does not parse yet. What is offered is held to what the build accepts.
/// </summary>
public sealed class CompletionTests : IDisposable
{
    // A small project on disk, as in the session tests: the generator names a component's namespace by the project
    // file above it.
    private readonly string _root = Path.Combine(Path.GetTempPath(), "arazor-completion-" + Guid.NewGuid().ToString("N"), "App");
    private readonly ITestOutputHelper _output;

    public CompletionTests(ITestOutputHelper output)
    {
        _output = output;
        Directory.CreateDirectory(Path.Combine(_root, "Views"));
        File.WriteAllText(Path.Combine(_root, "App.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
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

    [Fact]
    public async Task The_values_of_a_property_are_offered_after_the_equals_in_a_when()
    {
        Assert.Equal(["True", "False"], Labels(await Offered("@style {\n    <Border @when=\"IsEnabled=|\" />\n}")));
        Assert.Equal(["False"], Labels(await Offered("@style {\n    <Border @when=\"IsEnabled=fa|\" />\n}")));
        // The branch after a pipe is read on its own.
        Assert.Equal(["False"], Labels(await Offered("@style {\n    <Border @when=\"IsEnabled=true|IsVisible=fa^\" />\n}")));
        Assert.Equal(["False"], Labels(await Offered("@style {\n    <Border @when=\"!IsVisible=fa^\" />\n}")));
        Assert.Empty(await Offered("@style {\n    <Border @when=\"IsEnabled=n|\" />\n}"));
    }

    [Fact]
    public async Task The_design_variables_of_the_theme_are_offered_to_a_property_that_can_read_one()
    {
        using var editor = Editor(true, Project("Views/Page.arazor", "AppStyles.arazor"));
        editor.Open("AppStyles.arazor", "@theme {\n    Surface: #FFFFFF;\n\n    @dark {\n        Surface: #0B1120;\n    }\n    Ink: #0F172A;\n}\n");
        editor.Open("Views/Page.arazor", "<StackPanel />\n");
        await editor.SettleAsync();

        async Task<IReadOnlyList<CompletionItem>> Typed(string marked)
        {
            var (text, at) = Cursor(marked);
            editor.Replace("Views/Page.arazor", text);
            await editor.SettleAsync();
            return (await editor.CompleteAsync("Views/Page.arazor", at)) ?? [];
        }

        var items = await Typed("<Border Background=\"va|\" />");
        Assert.Equal(new[] { "var(Surface)", "var(Ink)" }, Labels(items));
        var surface = One(items, "var(Surface)");
        Assert.Equal(6, surface.Kind);
        Assert.Equal("@theme", surface.Detail);
        Assert.Equal("#FFFFFF / #0B1120", surface.Documentation);
        // Inside quotes that are typed already the value alone goes; after a "=" the quotes come with it.
        Assert.Equal("var(Surface)", surface.Text);
        Assert.Equal("\"var(Ink)\"", One(await Typed("<TextBlock Foreground=var| />"), "var(Ink)").Text);

        // A number and a text can read a variable too; a property that takes a control cannot.
        Assert.Equal(2, (await Typed("<Border Width=\"va|\" />")).Count);
        Assert.Equal(2, (await Typed("<TextBlock Text=\"va|\" />")).Count);
        Assert.Empty(await Typed("<Border Child=\"va|\" />"));
    }

    private SessionTests.Editor? _editor;

    private const string Counter = """
        <TextBlock Text="@Step" />

        @code {
            [Param] public int Step { get; set; } = 1;
            [Param] public Action? OnTick { get; set; }
            public Func<Control>? Header { get; set; }
        }
        """;

    private string Full(string path) => Path.Combine(_root, path);

    private ProjectSnapshot Project(params string[] markup) => SessionTests.Project(Full("App.csproj"), markup);

    private SessionTests.Editor Editor(bool diagnostics = true, params ProjectSnapshot[] projects)
        => new(_root, diagnostics ? null : new ArazorSessionOptions { Diagnostics = false }, projects);

    /// <summary>The text without its cursor ("|"), and where the cursor was.</summary>
    private static (string Text, TextPosition At) Cursor(string marked)
    {
        // "^" is the cursor where the text itself has a "|" (an OR of @when conditions).
        var offset = marked.IndexOf('^');
        if (offset < 0) offset = marked.IndexOf('|');
        Assert.True(offset >= 0, "The text says nowhere where the cursor is.");
        var text = marked.Remove(offset, 1);
        return (text, DocumentText.Create(text).PositionAt(offset));
    }

    private static async Task<IReadOnlyList<CompletionItem>> Ask(SessionTests.Editor editor, string path, string marked)
    {
        var (text, at) = Cursor(marked);
        editor.Session.DidOpen(path, text, 1);
        await editor.SettleAsync();
        return (await editor.CompleteAsync(path, at)) ?? [];
    }

    /// <summary>
    /// The page as it is being written, with the component of the project next to it. One editor for them all: the
    /// types are bound once, and what is asked after that is answered the way an editor's typing is, without waiting
    /// for the project to be looked at again.
    /// </summary>
    private async Task<IReadOnlyList<CompletionItem>> Offered(string marked, bool diagnostics = true)
    {
        var (text, at) = Cursor(marked);
        if (_editor == null)
        {
            _editor = Editor(diagnostics, Project("Views/Counter.arazor"));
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

    private static string[] Labels(IReadOnlyList<CompletionItem> items) => items.Select(item => item.Label).ToArray();

    private static CompletionItem One(IReadOnlyList<CompletionItem> items, string label) => Assert.Single(items, item => item.Label == label);

    [Fact]
    public async Task After_a_bracket_the_tags_are_the_components_of_the_project_and_the_controls()
    {
        var items = await Offered("<StackPanel>\n    <Lis|");
        var listBox = One(items, "ListBox");
        Assert.Equal(7, listBox.Kind);
        Assert.Equal("Avalonia.Controls", listBox.Detail);
        // The ">" is not typed yet: the tag comes as a pair, the cursor between the two. Nothing is asked for after it:
        // between the two is content, where no name is written.
        Assert.Equal("ListBox>$0</ListBox>", listBox.Text);
        Assert.True(listBox.Snippet);
        Assert.False(listBox.Suggest);
        Assert.Equal(new TextRange(new TextPosition(1, 5), new TextPosition(1, 8)), listBox.Range);
        Assert.Contains("class Avalonia.Controls.ListBox", listBox.Documentation, StringComparison.Ordinal);

        // The ">" is there already: the name is replaced, and nothing else is touched.
        listBox = One(await Offered("<StackPanel>\n    <Lis| />"), "ListBox");
        Assert.Equal("ListBox", listBox.Text);
        Assert.False(listBox.Snippet);
        Assert.Equal(new TextRange(new TextPosition(1, 5), new TextPosition(1, 8)), listBox.Range);

        // Whatever the case it was typed in.
        Assert.Equal("ListBox", One(await Offered("<StackPanel>\n    <lis|"), "ListBox").Label);

        // Nothing typed yet: the components of the project come first, then the controls; none of what cannot be a tag.
        items = await Offered("<StackPanel>\n    <|");
        var counter = One(items, "Counter");
        Assert.Equal("Counter.arazor", counter.Detail);
        Assert.Contains("class App.Views.Counter", counter.Documentation, StringComparison.Ordinal);
        Assert.Equal("1Counter", counter.SortText);
        Assert.Equal("2ListBox", One(items, "ListBox").SortText);
        Assert.DoesNotContain(items, item => item.Label is "TopLevel" or "AdornerLayer" or "ArazorHost" or "Bounds");
    }

    [Fact]
    public async Task In_a_tag_the_attributes_are_what_an_attribute_can_set()
    {
        var items = await Offered("<ListBox Hei|");
        var height = One(items, "Height");
        Assert.Equal(10, height.Kind);
        Assert.Equal("double", height.Detail);
        // The value comes with the name, in quotes, the cursor inside them. A size is typed: "Auto" alone is no list to
        // pick from, so nothing is asked for after it.
        Assert.Equal("Height=\"$1\"$0", height.Text);
        Assert.True(height.Snippet);
        Assert.False(height.Suggest);
        Assert.Equal(new TextRange(new TextPosition(0, 9), new TextPosition(0, 12)), height.Range);
        Assert.Contains("double Height { get; set; }", height.Documentation, StringComparison.Ordinal);

        // Where the value is picked from a list (the members of an enum, the brushes), the editor asks for it at once.
        Assert.True(One(await Offered("<ListBox HorizontalAli|"), "HorizontalAlignment").Suggest);
        Assert.True(One(await Offered("<TextBlock Foregrou|"), "Foreground").Suggest);
        Assert.True(One(await Offered("<CheckBox IsCheck|"), "IsChecked").Suggest);
        // Not where it is written: a name, an expression, a handler.
        Assert.False(One(await Offered("<ListBox Nam|"), "Name").Suggest);
        Assert.False(One(await Offered("<Button @onDou|"), "@onDoubleTapped").Suggest);
        Assert.False(One(await Offered("<ListBox @bin|"), "@bind-SelectedIndex").Suggest);
        // Of the directives: those whose value is one of the project's names.
        Assert.True(One(await Offered("<ListBox @cont|"), "@content").Suggest);
        Assert.True(One(await Offered("<TextBox @bind-Text=\"Draft\" @bind:e|"), "@bind:event").Suggest);
        Assert.True(One(await Offered("<Counter>\n    <TextBlock @sl|"), "@slot").Suggest);

        // Behind an "=" that is there already, the name is replaced alone, and nothing more is asked for.
        height = One(await Offered("<ListBox Hei|=\"10\" />"), "Height");
        Assert.Equal("Height", height.Text);
        Assert.False(height.Snippet);
        Assert.False(height.Suggest);
        Assert.False(One(await Offered("<ListBox HorizontalAlignment|=\"Left\" />"), "HorizontalAlignment").Suggest);
        Assert.Equal(new TextRange(new TextPosition(0, 9), new TextPosition(0, 12)), height.Range);

        // What is written already is not offered again; what has no setter to assign is not offered at all.
        const string text = "<ListBox Height=\"10\" |";
        items = await Offered(text);
        Assert.DoesNotContain(items, item => item.Label == "Height");
        Assert.Contains(items, item => item.Label is "Width" or "Classes" or "ItemsSource");
        Assert.DoesNotContain(items, item => item.Label is "Bounds" or "Parent" or "TemplatedParent");

        // Every property offered is one the build accepts an attribute for.
        var project = Project("Views/Counter.arazor");
        var snapshot = new SnapshotBuilder().Build(project, new Dictionary<string, string>
        {
            [Full("Views/Page.arazor")] = text,
            [Full("Views/Counter.arazor")] = Counter,
        }, TestContext.Current.CancellationToken);
        var page = snapshot.File(Full("Views/Page.arazor"))!;
        var tag = snapshot.Compilation.Binder!.ResolveTag(page, "ListBox");
        Assert.All(items.Where(item => !item.Label.StartsWith('@')), item => Assert.NotNull(snapshot.Compilation.Binder.ResolveProperty(page, tag, item.Label, out _)));

        // A tag that is not resolved has nothing but the directives.
        Assert.All(await Offered("<NoSuchControl |"), item => Assert.StartsWith("@", item.Label, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Events_bindings_and_directives_are_offered_where_the_build_takes_them()
    {
        // The events of the type: "Click" is a Button's, not a Border's.
        var items = await Offered("<Button @on|");
        var click = One(items, "@onClick");
        Assert.Equal(23, click.Kind);
        Assert.Contains("event EventHandler<RoutedEventArgs>? Click", click.Documentation, StringComparison.Ordinal);
        Assert.Equal("@onClick=\"$1\"$0", click.Text);
        Assert.Contains(items, item => item.Label is "@onKeyDown" or "@onPointerPressed");
        Assert.Empty(await Offered("<Border @onCli|"));

        // Binding: what has a Changed event, and what the control binds by default. "DataContext" has a Changed
        // event too, and is not something typed in: it is not offered for binding.
        items = await Offered("<TextBox @|");
        Assert.Equal(new[] { "@autofocus", "@bind", "@bind-Text", "@content", "@ref" }, items.Where(item => !item.Label.StartsWith("@on", StringComparison.Ordinal)).Select(item => item.Label).ToArray());
        Assert.Equal("默认属性 Text", One(items, "@bind").Detail);
        Assert.Contains("string? Text { get; set; }", One(items, "@bind-Text").Documentation, StringComparison.Ordinal);
        Assert.Contains("@onTextChanged", Labels(items));

        // @key on the root element of a @foreach body, and nowhere else.
        Assert.Contains("@key", Labels(await Offered("@foreach (var item in Rows) {\n    <CheckBox @|")));
        Assert.DoesNotContain("@key", Labels(await Offered("<StackPanel>\n    <CheckBox @|")));
        Assert.DoesNotContain("@key", Labels(await Offered("@foreach (var item in Rows) {\n    @if (ok) {\n        <CheckBox @|")));
        // ... and on the root element of a @template row, and nowhere deeper.
        Assert.Contains("@key", Labels(await Offered("<ListBox ItemsSource=\"@Rows\" @template=\"row\">\n    <CheckBox @|")));
        Assert.DoesNotContain("@key", Labels(await Offered("<ListBox ItemsSource=\"@Rows\" @template=\"row\">\n    <StackPanel>\n        <CheckBox @|")));
        Assert.DoesNotContain("@key", Labels(await Offered("<ListBox ItemsSource=\"@Rows\">\n    <CheckBox @|")));

        // @slot directly in a component, and nowhere else.
        Assert.Contains("@slot", Labels(await Offered("<Counter>\n    <TextBlock @|")));
        Assert.DoesNotContain("@slot", Labels(await Offered("<StackPanel>\n    <TextBlock @|")));
        Assert.DoesNotContain("@slot", Labels(await Offered("<Counter>\n    <StackPanel>\n        <TextBlock @|")));

        // @template on an items control.
        Assert.Contains("@template", Labels(await Offered("<ListBox @|")));
        Assert.DoesNotContain("@template", Labels(await Offered("<TextBlock @|")));

        // @bind:event goes with a binding written on the same element.
        Assert.Contains("@bind:event", Labels(await Offered("<TextBox @bind-Text=\"Draft\" @|")));
        Assert.DoesNotContain("@bind:event", Labels(await Offered("<TextBox @|")));

        // A flag is written without a value, and nothing is asked for after it.
        var autofocus = One(await Offered("<Button @au|"), "@autofocus");
        Assert.Equal("@autofocus", autofocus.Text);
        Assert.False(autofocus.Snippet);
        Assert.False(autofocus.Suggest);
    }

    [Fact]
    public async Task On_a_component_the_callbacks_are_its_properties_and_nothing_is_bound_where_no_parameter_has_a_callback()
    {
        var items = await Offered("<Counter @|");
        var tick = One(items, "@onTick");
        Assert.Equal("@onTick=\"$1\"$0", tick.Text);
        Assert.Contains("Action? OnTick { get; set; }", tick.Documentation, StringComparison.Ordinal);
        Assert.Equal("Func<Control>?", One(items, "@onHeader").Detail);
        Assert.Contains("Step", Labels(await Offered("<Counter |")));

        // Not the events of the Control it is, and no binding: no parameter has a callback handing its value back.
        Assert.DoesNotContain(items, item => item.Label.StartsWith("@on", StringComparison.Ordinal) && item.Label is not ("@onTick" or "@onHeader"));
        Assert.DoesNotContain(items, item => item.Label is "@bind" || item.Label.StartsWith("@bind-", StringComparison.Ordinal));
    }

    private const string Input = """
        <TextBox Text="@Value" />

        @code {
            [Param] public string? Value { get; set; }
            [Param] public Action<string?>? ValueChanged { get; set; }
            [Param] public string? Hint { get; set; }
        }
        """;

    [Fact]
    public async Task On_a_component_binding_is_written_for_a_parameter_that_has_a_callback_handing_its_value_back()
    {
        // Its own editor: the project has an input component next to the page.
        using var editor = Editor(true, Project("Views/Counter.arazor", "Views/Input.arazor"));
        editor.Open("Views/Counter.arazor", Counter);
        editor.Open("Views/Input.arazor", Input);
        editor.Open("Views/Page.arazor", string.Empty);
        var version = 1;
        async Task<IReadOnlyList<CompletionItem>> Offered(string marked)
        {
            var (text, at) = Cursor(marked);
            editor.Replace("Views/Page.arazor", text, ++version);
            await editor.SettleAsync();
            return (await editor.CompleteAsync("Views/Page.arazor", at)) ?? [];
        }

        var items = await Offered("<Input @|");
        var bound = One(items, "@bind-Value");
        Assert.Contains("string? Value { get; set; }", bound.Documentation, StringComparison.Ordinal);
        Assert.Contains("ValueChanged", bound.Documentation, StringComparison.Ordinal);
        // Not for a parameter nothing hands back.
        Assert.DoesNotContain("@bind-Hint", Labels(items));
        // @bind alone where it is the one parameter to bind.
        Assert.Equal("默认参数 Value", One(items, "@bind").Detail);
        // @bind:after goes with a binding, on a component and on a control; @bind:event is a control's.
        Assert.Contains("@bind:after", Labels(await Offered("<Input @bind-Value=\"Draft\" @|")));
        Assert.Contains("@bind:after", Labels(await Offered("<TextBox @bind-Text=\"Draft\" @|")));
        Assert.DoesNotContain("@bind:after", Labels(await Offered("<Input @|")));
        Assert.DoesNotContain("@bind:event", Labels(await Offered("<Input @bind-Value=\"Draft\" @|")));
        Assert.Contains("@bind:event", Labels(await Offered("<TextBox @bind-Text=\"Draft\" @|")));
        // ...and across text: what shape it is written in, and what converts it.
        Assert.Contains("@bind:format", Labels(await Offered("<TextBox @bind-Text=\"Draft\" @|")));
        Assert.Contains("@bind:converter", Labels(await Offered("<TextBox @bind-Text=\"Draft\" @|")));
        Assert.Contains("@bind:format", Labels(await Offered("<Input @bind-Value=\"Draft\" @|")));
        Assert.Contains("@bind:converter", Labels(await Offered("<Input @bind-Value=\"Draft\" @|")));
        Assert.DoesNotContain("@bind:format", Labels(await Offered("<TextBox @|")));
        Assert.DoesNotContain("@bind:converter", Labels(await Offered("<TextBox @|")));

        // What it says of itself.
        editor.Replace("Views/Page.arazor", "<Input @bind-Value=\"Draft\" @bind:after=\"Recount()\" />", ++version);
        await editor.SettleAsync();
        const string page = "<Input @bind-Value=\"Draft\" @bind:after=\"Recount()\" />";
        var on = SessionTests.At(page, "@bind:after");
        var hover = await editor.HoverAsync("Views/Page.arazor", on.Line, on.Character + 2);
        Assert.Contains("写回目标之后", hover!.Markdown, StringComparison.Ordinal);

        // And the two that say how the two sides are written: their words, on the name itself.
        const string conversion = "<TextBox @bind-Text=\"Draft\" @bind:format=\"N0\" @bind:converter=\"Converter\" />";
        editor.Replace("Views/Page.arazor", conversion, ++version);
        await editor.SettleAsync();
        foreach (var directive in new[] { "@bind:format", "@bind:converter" })
        {
            var at = SessionTests.At(conversion, directive);
            var said = await editor.HoverAsync("Views/Page.arazor", at.Line, at.Character + 2);
            Assert.NotNull(said);
            Assert.Contains(directive, said.Markdown, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task After_an_owner_and_a_dot_come_its_attached_properties()
    {
        var items = await Offered("<ListBox Grid.R|");
        Assert.Equal(new[] { "Grid.Row", "Grid.RowSpan" }, Labels(items));
        var row = One(items, "Grid.Row");
        Assert.Equal("Grid.Row=\"$1\"$0", row.Text);
        Assert.False(row.Suggest);
        Assert.Equal(new TextRange(new TextPosition(0, 9), new TextPosition(0, 15)), row.Range);
        Assert.Contains("static void Grid.SetRow(Control element, int value)", row.Documentation, StringComparison.Ordinal);
        // An attached property whose value is one of an enum is picked from the list too.
        Assert.True(One(await Offered("<ListBox ScrollViewer.HorizontalScrollBarVisibi|"), "ScrollViewer.HorizontalScrollBarVisibility").Suggest);

        Assert.Contains("ScrollViewer.VerticalScrollBarVisibility", Labels(await Offered("<ListBox ScrollViewer.|")));
        Assert.Empty(await Offered("<ListBox NoSuchType.|"));
    }

    [Fact]
    public async Task In_a_value_comes_what_a_literal_of_that_type_can_be()
    {
        var items = await Offered("<ListBox HorizontalAlignment=\"Cen|\" />");
        var center = Assert.Single(items);
        Assert.Equal("Center", center.Label);
        Assert.Equal(20, center.Kind);
        Assert.Equal("HorizontalAlignment", center.Detail);
        // Inside quotes that are typed already, the value alone goes; the rest of the word being written goes with it.
        Assert.Equal("Center", center.Text);
        Assert.False(center.Snippet);
        Assert.Equal(new TextRange(new TextPosition(0, 30), new TextPosition(0, 33)), center.Range);
        Assert.Contains("HorizontalAlignment.Center", center.Documentation, StringComparison.Ordinal);

        // In the order they were declared in, which is the order of what they are worth. An editor orders a list by
        // the text it is given for that, so the order goes with the items.
        var members = await Offered("<ListBox HorizontalAlignment=\"|\" />");
        Assert.Equal(new[] { "Stretch", "Left", "Center", "Right" }, Labels(members));
        Assert.Equal(new[] { "0000", "0001", "0002", "0003" }, members.Select(item => item.SortText));
        Assert.Equal("Center", One(await Offered("<ListBox HorizontalAlignment=Cen| />"), "Center").Label);

        // No quotes yet: they come with the value.
        center = One(await Offered("<ListBox HorizontalAlignment=| />"), "Center");
        Assert.Equal("\"Center\"", center.Text);
        Assert.Equal(TextRange.Of(new TextPosition(0, 29)), center.Range);

        // Booleans, a brush, a size.
        Assert.Equal(new[] { "True", "False" }, Labels(await Offered("<CheckBox IsChecked=\"|\" />")));
        var dodger = One(await Offered("<TextBlock Foreground=\"Dodger|\" />"), "DodgerBlue");
        Assert.Equal(16, dodger.Kind);
        Assert.Equal("Brushes.DodgerBlue", dodger.Detail);
        Assert.Equal("Auto", One(await Offered("<ListBox Height=\"Au|\" />"), "Auto").Label);

        // C#, or a list of numbers, is not a name from a list.
        Assert.Empty(await Offered("<TextBlock Text=\"Hel|\" />"));
        // Nor, where the project has no theme, is a design variable.
        Assert.Empty(await Offered("<TextBlock Foreground=\"va|\" />"));
        Assert.Empty(await Offered("<ListBox Margin=\"16|\" />"));
        // What is C# is offered by C#, the names the compiler knows, each with what to tell it by: not from a list.
        var name = One(await Offered("<Button Content=\"@Na|\" />"), "Name");
        Assert.Equal((10, "string?"), (name.Kind, name.Detail));
        Assert.NotNull(name.Key);
        // What is in scope first; behind it what is not, once three letters are typed, with the line that brings it in scope.
        var refs = await Offered("<ListBox @ref=\"Lis|\" />");
        Assert.Equal(new[] { "ListBox", "ListBoxItem" }, Labels(refs).Take(2).ToArray());
        Assert.Equal("@using System.Collections.Generic\n", Assert.Single(One(refs, "List").Additional).Text);
        Assert.Empty(await Offered("<Button @onClick=\"Zzq|\" />"));
    }

    [Fact]
    public async Task The_values_of_the_directives_that_take_names_from_the_project_are_offered()
    {
        Assert.Equal(new[] { "Children", "Items", "Child", "Content", "Text" }, Labels(await Offered("<CheckBox @content=\"|\" />")));
        Assert.Equal(new[] { "TextChanged", "TextChanging" }, Labels(await Offered("<TextBox @bind-Text=\"Draft\" @bind:event=\"TextC|\" />")));

        // A slot is a property of the component the element lies in.
        var slot = Assert.Single(await Offered("<Counter>\n    <TextBlock @slot=\"Hea|\" />"));
        Assert.Equal("Header", slot.Label);
        Assert.Equal("Header", slot.Text);
        Assert.Empty(await Offered("<StackPanel>\n    <TextBlock @slot=\"Hea|\" />"));
        // Which is also what says whether @slot can be written at all.
        Assert.Contains("@slot", Labels(await Offered("<NoSuchComponent>\n    <TextBlock @|")));
        Assert.DoesNotContain("@slot", Labels(await Offered("<StackPanel>\n    <ListBox @|")));
    }

    [Fact]
    public async Task The_line_endings_of_Windows_change_nothing_in_what_is_offered()
    {
        // With a @using in the preamble, which is read again with the line ends of the document.
        const string marked = "@using Avalonia.Controls.Shapes\n\n<StackPanel>\n    <ListBox Height=\"10\" HorizontalAlignment=\"Cen\" />\n    <E|";
        var unix = await Offered(marked);
        var windows = await Offered(marked.Replace("\n", "\r\n"));
        Assert.Contains("Ellipse", Labels(unix));
        Assert.Equal(Labels(unix), Labels(windows));
        // The place the text goes is said in lines and characters, which are the same whatever ends a line.
        Assert.Equal(One(unix, "Ellipse").Range, One(windows, "Ellipse").Range);
        Assert.Equal("Ellipse>$0</Ellipse>", One(windows, "Ellipse").Text);
    }

    [Theory]
    [InlineData("<Lis|", "<StackPanel>\n    <Lis| />\n</StackPanel>")]
    [InlineData("<ListBox Hei|", "<StackPanel>\n    <ListBox Hei|\n</StackPanel>")]
    [InlineData("<ListBox @|", "<StackPanel>\n    <ListBox @|\n</StackPanel>")]
    [InlineData("<ListBox Grid.|", "<StackPanel>\n    <ListBox Grid.|\n</StackPanel>")]
    [InlineData("<ListBox HorizontalAlignment=\"Cen|", "<StackPanel>\n    <ListBox HorizontalAlignment=\"Cen|ter\" />\n</StackPanel>")]
    [InlineData("<ListBox HorizontalAlignment=|", "<StackPanel>\n    <ListBox HorizontalAlignment=| />\n</StackPanel>")]
    public async Task What_is_offered_is_the_same_while_the_markup_is_unfinished(string whileWritten, string finished)
        => Assert.Equal(Labels(await Offered(finished)), Labels(await Offered(whileWritten)));

    [Fact]
    public async Task Without_types_only_what_needs_none_is_offered()
    {
        // A file that is in no project.
        var loose = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(_root))!, "Loose", "Loose.arazor");
        using (var editor = Editor())
        {
            Assert.Equal(new[] { "@autofocus", "@bind", "@content", "@ref" }, Labels(await Ask(editor, loose, "<TextBox @|")));
            Assert.Empty(await Ask(editor, loose, "<Lis|"));
            Assert.Empty(await Ask(editor, loose, "<ListBox Hei|"));
            Assert.Empty(await Ask(editor, loose, "<ListBox HorizontalAlignment=\"C|\""));
        }

        // A project that does not reference Arazor: the same.
        var without = new ProjectSnapshot(Full("Lib.csproj"), GeneratorTests.ReferencePaths().Where(path => Path.GetFileName(path) != "Arazor.Runtime.dll").ToArray(),
            [], [], new ProjectOptions("Lib", "latest", "enable", new[] { "DEBUG", "TRACE" }));
        using (var editor = Editor(true, without))
        {
            Assert.Equal(new[] { "@autofocus", "@bind", "@content", "@ref" }, Labels(await Ask(editor, Full("Views/Page.arazor"), "<TextBox @|")));
            Assert.Empty(await Ask(editor, Full("Views/Page.arazor"), "<Lis|"));
        }
    }

    [Fact]
    public async Task Completion_does_not_depend_on_the_diagnostics_being_on()
        => Assert.Contains("Height", Labels(await Offered("<ListBox Hei|", diagnostics: false)));

    [Fact]
    public async Task Where_nothing_is_written_nothing_is_offered()
    {
        Assert.Empty(await Offered("<StackPanel>|"));
        Assert.Empty(await Offered("<StackPanel>\n    剩余 | 项\n</StackPanel>"));
        // Nor where a name is being declared in the C#, nor in a comment of it.
        Assert.Empty(await Offered("@code {\n    int |step = 1;"));
        Assert.Empty(await Offered("@code {\n    // |\n}"));
        Assert.Empty(await Offered("<StackPanel>\n    <ListBox Height=\"10\"| />\n</StackPanel>"));
    }

    [Fact]
    public async Task The_first_answer_waits_for_the_project_and_the_ones_after_it_do_not()
    {
        using var editor = Editor(true, Project("Views/Page.arazor"));
        var (text, at) = Cursor("<ListBox Hei|");
        // Loading takes a moment: the first answer has the types all the same.
        editor.Loader.Answer = _ =>
        {
            Thread.Sleep(400);
            return new ProjectLoadResult(editor.Loader.Projects[Full("App.csproj")], null);
        };
        editor.Open("Views/Page.arazor", text);
        Assert.Contains("Height", Labels((await editor.CompleteAsync("Views/Page.arazor", at)) ?? []));
        await editor.SettleAsync();

        // The project is looked at again, and that takes long: an answer does not wait for it.
        editor.Loader.Answer = _ =>
        {
            Thread.Sleep(1500);
            return new ProjectLoadResult(editor.Loader.Projects[Full("App.csproj")], null);
        };
        editor.Session.FilesChanged(new[] { Full("App.csproj") });
        await Task.Delay(400, TestContext.Current.CancellationToken);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Contains("Height", Labels((await editor.CompleteAsync("Views/Page.arazor", at)) ?? []));
        watch.Stop();
        _output.WriteLine("Answered while the project was being loaded again: " + watch.ElapsedMilliseconds + " ms");
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), "The answer waited " + watch.ElapsedMilliseconds + " ms.");
    }

    [Fact]
    public async Task Asking_is_quick_enough_to_keep_up_with_typing()
    {
        using var editor = Editor(true, Project("Views/Counter.arazor"));
        editor.Open("Views/Counter.arazor", Counter);
        editor.Open("Views/Page.arazor", "<StackPanel />\n");
        await editor.SettleAsync();

        async Task<(int Count, TimeSpan Took)> Time(string marked)
        {
            var (text, at) = Cursor(marked);
            editor.Replace("Views/Page.arazor", text);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var count = (await editor.CompleteAsync("Views/Page.arazor", at))?.Count ?? 0;
            watch.Stop();
            return (count, watch.Elapsed);
        }

        // The first answer for a document derives what it is answered from, and makes the tags; every one after
        // that picks from what was made.
        const string tags = "<StackPanel>\n    <Lis|\n</StackPanel>";
        var (tagsOffered, coldTags) = await Time(tags);
        Assert.InRange(tagsOffered, 1, 5);
        var (_, warmTags) = await Time(tags);
        var (attributes, coldAttributes) = await Time("<StackPanel>\n    <ListBox |\n</StackPanel>");
        var (_, warmAttributes) = await Time("<StackPanel>\n    <ListBox |\n</StackPanel>");
        var (directives, coldDirectives) = await Time("<StackPanel>\n    <ListBox @|\n</StackPanel>");
        _output.WriteLine($"Tags {coldTags.TotalMilliseconds:F0} ms cold, {warmTags.TotalMilliseconds:F1} ms warm; {attributes} attributes {coldAttributes.TotalMilliseconds:F0} ms cold, " +
                          $"{warmAttributes.TotalMilliseconds:F1} ms warm; {directives} of them directives and events {coldDirectives.TotalMilliseconds:F0} ms.");
        Assert.True(attributes > 100, attributes + " attributes were offered for a ListBox.");
        Assert.InRange(directives, 40, 80);
        // Wide: a machine that is busy may take several times what this one does.
        Assert.True(coldTags < TimeSpan.FromSeconds(2), "The tags took " + coldTags.TotalMilliseconds + " ms.");
        Assert.True(coldAttributes < TimeSpan.FromSeconds(2), "The attributes took " + coldAttributes.TotalMilliseconds + " ms.");
        Assert.True(warmTags < TimeSpan.FromMilliseconds(200), "The tags took " + warmTags.TotalMilliseconds + " ms warm.");
        Assert.True(warmAttributes < TimeSpan.FromMilliseconds(200), "The attributes took " + warmAttributes.TotalMilliseconds + " ms warm.");
    }

    // --- @style ---

    [Fact]
    public async Task Inside_a_style_block_only_what_a_rule_takes_is_offered()
    {
        var ofButton = Labels(await Offered("@style {\n    <Button |"));
        // The classes and the name it selects by, and what a setter can set.
        foreach (var offered in new[] { "Classes", "Name", "Background", "Padding", "@child", "@template", "@when" }) Assert.Contains(offered, ofButton);
        // None of what only a control in a view takes.
        foreach (var notOffered in new[] { "@onClick", "@bind", "@ref", "@autofocus", "@content", "@slot", "@key" }) Assert.DoesNotContain(notOffered, ofButton);

        // A property with no key behind it cannot be set by a selector: the parameter of a component is not offered.
        var ofComponent = Labels(await Offered("@style {\n    <Counter |"));
        Assert.DoesNotContain("Step", ofComponent);
        Assert.Contains("Background", ofComponent);

        // In the view, the flags of a rule are not written.
        var inView = Labels(await Offered("<StackPanel>\n    <Button |"));
        Assert.Contains("@onClick", inView);
        Assert.DoesNotContain("@child", inView);
    }

    [Fact]
    public async Task Classes_is_offered_the_names_the_file_uses_the_other_way_round()
    {
        // Said of the file as the project last parsed it whole: the file is opened, and given time to be parsed.
        async Task<string[]> OfferedOnce(string marked)
        {
            var (text, at) = Cursor(marked);
            using var editor = Editor(true, Project("Views/Counter.arazor"));
            editor.Open("Views/Counter.arazor", Counter);
            editor.Open("Views/Page.arazor", text);
            await editor.SettleAsync();
            return Labels((await editor.CompleteAsync("Views/Page.arazor", at)) ?? []);
        }

        // A control of the view: the names the rules of the file select by.
        var inView = await OfferedOnce("@style { <Button Classes=\"primary\" /> }\n\n<StackPanel>\n    <Button Classes=\"|\" />\n</StackPanel>");
        Assert.Contains("primary", inView);

        // A rule: the names the view gives its controls.
        var inRule = await OfferedOnce("<StackPanel>\n    <Button Classes=\"ghost\" />\n</StackPanel>\n\n@style {\n    <Button Classes=\"|\" />\n}");
        Assert.Contains("ghost", inRule);
        Assert.DoesNotContain("primary", inRule);
    }

}
