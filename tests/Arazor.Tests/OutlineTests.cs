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
/// The outline of a document — what the editor's outline and breadcrumbs are made of: the blocks of the markup, the
/// rules, the members of the code, the declarations of a C# file — each with where it is and where its name is. Read
/// from what is written alone, so that it is there at every keystroke. The projects are made up here, as in the
/// session tests.
/// </summary>
public sealed class OutlineTests : IDisposable
{
    // A small project on disk, as a real one: its C# files are read from it.
    private readonly string _root = Path.Combine(Path.GetTempPath(), "arazor-outline-" + Guid.NewGuid().ToString("N"), "App");

    private const string Page = """
        @using System

        <StackPanel>
            <TextBlock Text="@Title" />
            @if (Show)
            {
                <Border>
                    @foreach (var item in Items)
                    {
                        <TextBlock Text="@item" />
                    }
                </Border>
            }
            else
            {
                <TextBlock Text="none" />
            }
            @switch (count)
            {
                case 1:
                    <TextBlock Text="one" />
                    break;
                default:
                    <TextBlock Text="other" />
                    break;
            }
        </StackPanel>

        @style {
            <Button Classes="primary" Background="#2563EB" />
        }

        @code {
            [State] private int count = 0;
            [Param] public string Title { get; set; } = "";
            [Derived] public bool Show => count > 0;
            [Effect] private void Watch() { }
            private void OnClick(object? sender, RoutedEventArgs e) { }
            public enum Kind { One, Two }
        }
        """;

    private const string Sheet = """
        @style {
            <Button Classes="primary" Background="#2563EB" />
        }

        @theme {
            Brand: #2563EB;
            @dark {
                Brand: #60A5FA;
            }
        }
        """;

    private const string Catalog = """
        namespace App;

        public static class Catalog
        {
            /// <summary>What it is called.</summary>
            public static string Title() => "目录";
            public static int Count { get; set; }
            public static event EventHandler? Changed;
        }

        public enum Level { Low, High }

        public record Row(string Key, string Title);
        """;

    public OutlineTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Views"));
        Directory.CreateDirectory(Path.Combine(_root, "Services"));
        File.WriteAllText(Full("App.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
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

    private string Full(string path) => Path.Combine(_root, path);

    private void Write(string path, string text) => File.WriteAllText(Full(path), text);

    private SessionTests.Editor Editor()
        => new(_root, null, new ProjectSnapshot(Full("App.csproj"), GeneratorTests.ReferencePaths(), [Full("Services/Catalog.cs")], [Full("Views/Page.arazor")],
            new ProjectOptions("App", "latest", "enable", ["DEBUG", "TRACE"]), null));

    /// <summary>The text of a document a range covers.</summary>
    private static string Cut(string text, TextRange range)
    {
        var document = DocumentText.Create(text);
        var from = document.OffsetAt(range.Start);
        return text.Substring(from, document.OffsetAt(range.End) - from);
    }

    private static DocumentSymbolItem Child(DocumentSymbolItem parent, string name) => Assert.Single(parent.Children, child => child.Name == name);

    [Fact]
    public async Task A_view_is_outlined_by_its_blocks_its_rules_and_the_members_of_its_code()
    {
        using var editor = Editor();
        editor.Open("Views/Page.arazor", Page);
        await editor.SettleAsync();

        var page = Assert.Single((await editor.DocumentSymbolsAsync("Views/Page.arazor"))!);
        Assert.Equal("Page", page.Name);
        Assert.Equal(OutlineKind.Class, page.Kind);
        Assert.Null(page.Detail);
        Assert.Equal(Page, Cut(Page, page.Range));
        Assert.Equal("StackPanel", Cut(Page, page.SelectionRange));

        // In the order of the file: the blocks of the markup, then the rules, then the members. Elements are not listed.
        Assert.Equal(["@if (Show)", "@switch (count)", "@style", "count", "Title", "Show", "Watch", "OnClick", "Kind"], page.Children.Select(child => child.Name));

        // A branch each: from its keyword to its "}", the whole from the "@if" to the last of them; the blocks in a
        // branch are in the branch (an element around them is not listed).
        var branchy = Child(page, "@if (Show)");
        Assert.Equal("2 个分支", branchy.Detail);
        Assert.Equal(OutlineKind.Object, branchy.Kind);
        Assert.Equal("if", Cut(Page, branchy.SelectionRange));
        Assert.StartsWith("@if (Show)", Cut(Page, branchy.Range));
        Assert.EndsWith("}", Cut(Page, branchy.Range));
        Assert.Equal(["@if (Show)", "@else"], branchy.Children.Select(child => child.Name));
        var first = Child(branchy, "@if (Show)");
        Assert.Equal("@if (Show)\n    {\n        <Border>\n            @foreach (var item in Items)\n            {\n                <TextBlock Text=\"@item\" />\n            }\n        </Border>\n    }", Cut(Page, first.Range));
        Assert.Equal("else", Cut(Page, Child(branchy, "@else").SelectionRange));
        var loop = Child(first, "@foreach (var item in Items)");
        Assert.Equal("foreach", Cut(Page, loop.SelectionRange));
        Assert.Equal("@foreach (var item in Items)\n            {\n                <TextBlock Text=\"@item\" />\n            }", Cut(Page, loop.Range));
        Assert.Empty(loop.Children);

        // A switch by its labels; the first label of a branch is where its name is.
        var switched = Child(page, "@switch (count)");
        Assert.Equal("switch", Cut(Page, switched.SelectionRange));
        Assert.StartsWith("@switch (count)", Cut(Page, switched.Range));
        Assert.Equal(["case 1:", "default:"], switched.Children.Select(child => child.Name));
        Assert.Equal("1", Cut(Page, Child(switched, "case 1:").SelectionRange));
        Assert.Equal("default", Cut(Page, Child(switched, "default:").SelectionRange));
        Assert.Contains("<TextBlock Text=\"other\" />", Cut(Page, Child(switched, "default:").Range));

        // The rules of @style, named by what they select and said by what they set.
        var style = Child(page, "@style");
        Assert.Equal("样式规则", style.Detail);
        Assert.Equal("style", Cut(Page, style.SelectionRange));
        Assert.Equal("@style {\n    <Button Classes=\"primary\" Background=\"#2563EB\" />\n}", Cut(Page, style.Range));
        var rule = Assert.Single(style.Children);
        Assert.Equal(("Button.primary", "Background=\"#2563EB\"", OutlineKind.Property), (rule.Name, rule.Detail, rule.Kind));
        Assert.Equal("<Button Classes=\"primary\" Background=\"#2563EB\" />", Cut(Page, rule.Range));

        // The members of the code as they are declared: said by their attributes and their signature.
        var count = Child(page, "count");
        Assert.Equal(("[State] int", OutlineKind.Field), (count.Detail, count.Kind));
        Assert.Equal("[State] private int count = 0;", Cut(Page, count.Range));
        Assert.Equal("count", Cut(Page, count.SelectionRange));
        var title = Child(page, "Title");
        Assert.Equal(("[Param] string Title", OutlineKind.Property), (title.Detail, title.Kind));
        Assert.Equal("[Param] public string Title { get; set; } = \"\";", Cut(Page, title.Range));
        Assert.Equal(("[Derived] bool Show", OutlineKind.Property), (Child(page, "Show").Detail, Child(page, "Show").Kind));
        var watch = Child(page, "Watch");
        Assert.Equal(("[Effect] void Watch()", OutlineKind.Method), (watch.Detail, watch.Kind));
        Assert.Equal("void OnClick(object? sender, RoutedEventArgs e)", Child(page, "OnClick").Detail);
        var kind = Child(page, "Kind");
        Assert.Equal(("enum Kind", OutlineKind.Enum), (kind.Detail, kind.Kind));
        Assert.Equal(["One", "Two"], kind.Children.Select(member => member.Name));
        Assert.All(kind.Children, member => Assert.Equal(OutlineKind.EnumMember, member.Kind));
    }

    [Fact]
    public async Task A_style_sheet_is_outlined_by_its_rules_and_variables_and_a_store_by_its_members()
    {
        using var editor = Editor();
        editor.Open("Views/AppStyles.arazor", Sheet);
        editor.Open("Views/Counter.arazor", "@code {\n    [State] private int count = 0;\n    public int Count => count;\n}\n");
        await editor.SettleAsync();

        var sheet = Assert.Single((await editor.DocumentSymbolsAsync("Views/AppStyles.arazor"))!);
        Assert.Equal(("AppStyles", "样式表", OutlineKind.Class), (sheet.Name, sheet.Detail, sheet.Kind));
        Assert.Equal(["@style", "@theme"], sheet.Children.Select(child => child.Name));
        Assert.Equal("Button.primary", Assert.Single(Child(sheet, "@style").Children).Name);
        var theme = Child(sheet, "@theme");
        Assert.Equal("设计变量", theme.Detail);
        Assert.Equal("@theme {\n    Brand: #2563EB;\n    @dark {\n        Brand: #60A5FA;\n    }\n}", Cut(Sheet, theme.Range));
        Assert.Equal([("Brand", "#2563EB"), ("Brand", "#60A5FA（深色）")], theme.Children.Select(variable => (variable.Name, variable.Detail)));
        Assert.Equal("Brand: #2563EB;", Cut(Sheet, theme.Children[0].Range));
        Assert.Equal("Brand", Cut(Sheet, theme.Children[1].SelectionRange));

        var store = Assert.Single((await editor.DocumentSymbolsAsync("Views/Counter.arazor"))!);
        Assert.Equal(("Counter", "store"), (store.Name, store.Detail));
        Assert.Equal([("count", "[State] int", OutlineKind.Field), ("Count", "int Count", OutlineKind.Property)],
            store.Children.Select(member => (member.Name, member.Detail, member.Kind)));
    }

    [Fact]
    public async Task A_C_sharp_file_is_outlined_by_what_it_declares()
    {
        using var editor = Editor();
        editor.Open("Services/Catalog.cs", Catalog);
        await editor.SettleAsync();

        var outline = (await editor.DocumentSymbolsAsync("Services/Catalog.cs"))!;
        var app = Assert.Single(outline);
        Assert.Equal(("App", OutlineKind.Namespace), (app.Name, app.Kind));
        Assert.Equal("App", Cut(Catalog, app.SelectionRange));
        Assert.Equal(["Catalog", "Level", "Row"], app.Children.Select(child => child.Name));

        var catalog = Child(app, "Catalog");
        Assert.Equal(OutlineKind.Class, catalog.Kind);
        Assert.Equal("public static class Catalog\n{\n    /// <summary>What it is called.</summary>\n    public static string Title() => \"目录\";\n    public static int Count { get; set; }\n    public static event EventHandler? Changed;\n}", Cut(Catalog, catalog.Range));
        Assert.Equal([("Title", "string Title()", OutlineKind.Method), ("Count", "int Count", OutlineKind.Property), ("Changed", "event EventHandler? Changed", OutlineKind.Event)],
            catalog.Children.Select(member => (member.Name, member.Detail, member.Kind)));
        // From what is declared, not from the documentation above it.
        Assert.Equal("public static string Title() => \"目录\";", Cut(Catalog, Child(catalog, "Title").Range));

        var level = Child(app, "Level");
        Assert.Equal(OutlineKind.Enum, level.Kind);
        Assert.Equal(["Low", "High"], level.Children.Select(member => member.Name));
        Assert.Equal(("Row", OutlineKind.Class), (Child(app, "Row").Name, Child(app, "Row").Kind));
    }

    [Fact]
    public async Task While_a_block_or_the_code_is_not_closed_yet_the_outline_is_there_and_follows_what_is_typed()
    {
        using var editor = Editor();
        // A block not closed, in a tag not closed: the block is there, to the end of the file.
        const string typing = "<StackPanel>\n    @if (Ok) {\n        <TextBlock Text=\"@count\" />\n";
        editor.Open("Views/Page.arazor", typing);
        await editor.SettleAsync();
        var page = Assert.Single((await editor.DocumentSymbolsAsync("Views/Page.arazor"))!);
        var block = Assert.Single(page.Children);
        Assert.Equal("@if (Ok)", block.Name);
        Assert.Equal(Cut(typing, block.Range), typing.Substring(typing.IndexOf("@if", StringComparison.Ordinal)));

        // The code not closed: its members are there, and the ones typed later join them.
        const string code = "<TextBlock Text=\"@count\" />\n\n@code {\n    [State] private int count = 0;\n";
        editor.Replace("Views/Page.arazor", code);
        await editor.SettleAsync();
        page = Assert.Single((await editor.DocumentSymbolsAsync("Views/Page.arazor"))!);
        Assert.Equal(["count"], page.Children.Select(member => member.Name));
        editor.Replace("Views/Page.arazor", code + "    private void Reset() { count = 0; }\n", 3);
        await editor.SettleAsync();
        page = Assert.Single((await editor.DocumentSymbolsAsync("Views/Page.arazor"))!);
        Assert.Equal([("count", "[State] int", OutlineKind.Field), ("Reset", "void Reset()", OutlineKind.Method)],
            page.Children.Select(member => (member.Name, member.Detail, member.Kind)));
    }
}
