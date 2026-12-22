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
/// The language service where a component is given a template with a context: what <c>@template</c> means on a child of
/// a component, and the name of the item of a row inside it — where it is declared, where it is written, what it offers.
/// </summary>
public sealed class TemplateLanguageTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "arazor-template-" + Guid.NewGuid().ToString("N"), "App");

    private const string Item = """
        namespace App.Models;

        public record Item(string Key, string Title);
        """;

    private const string Card = """
        @using App.Models

        <StackPanel>
            @foreach (var one in Items)
            {
                @Row(one)
            }
        </StackPanel>

        @code {
            [Param] public System.Collections.Generic.IList<Item>? Items { get; set; }
            [Param] public Template<Item>? Row { get; set; }
        }
        """;

    private const string Host = """
        @using App.Models

        <StackPanel>
            <Card>
                <TextBlock @slot="Row" @template="item" Text="@item.Title" />
            </Card>
            <ListBox ItemsSource="@Items" @template="row">
                <TextBlock Text="@row.Title" />
            </ListBox>
        </StackPanel>

        @code {
            public System.Collections.Generic.List<Item> Items { get; } = [];
        }
        """;

    private static readonly TextRange FileStart = TextRange.Of(new TextPosition(0, 0));

    public TemplateLanguageTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Views"));
        Directory.CreateDirectory(Path.Combine(_root, "Models"));
        File.WriteAllText(Path.Combine(_root, "App.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        File.WriteAllText(Path.Combine(_root, "Models", "Item.cs"), Item);
        File.WriteAllText(Path.Combine(_root, "Views", "Card.arazor"), Card);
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

    private static TextPosition On(string text, string piece, int occurrence = 1, int into = 0)
    {
        var at = SessionTests.At(text, piece, occurrence);
        return new TextPosition(at.Line, at.Character + into);
    }

    private static TextRange Written(string text, string name, int occurrence = 1) => SessionTests.Written(text, name)[occurrence - 1];

    private async Task<SessionTests.Editor> Opened()
    {
        var editor = new SessionTests.Editor(_root, null, new ProjectSnapshot(Full("App.csproj"), GeneratorTests.ReferencePaths(), [Full("Models/Item.cs")],
            [Full("Views/Card.arazor")], new ProjectOptions("App", "latest", "enable", ["DEBUG", "TRACE"])));
        editor.Open("Views/Host.arazor", Host);
        editor.Open("Views/Card.arazor", Card);
        await editor.SettleAsync();
        Assert.Empty(editor.Last("Views/Host.arazor").Diagnostics);
        Assert.Empty(editor.Last("Views/Card.arazor").Diagnostics);
        return editor;
    }

    private static string[] Labels(System.Collections.Generic.IReadOnlyList<CompletionItem> items) => items.Select(item => item.Label).ToArray();

    private static CompletionItem One(System.Collections.Generic.IReadOnlyList<CompletionItem> items, string label)
        => Assert.Single(items, item => item.Label == label);

    [Fact]
    public async Task Hovering_template_says_which_of_its_meanings_is_written_here()
    {
        using var editor = await Opened();
        const string page = "Views/Host.arazor";

        var inSlot = (await editor.HoverAsync(page, On(Host, "@template", 1).Line, On(Host, "@template", 1).Character))!;
        Assert.Contains("模板参数", inSlot.Markdown, StringComparison.Ordinal);
        Assert.Contains("@Row(item)", inSlot.Markdown, StringComparison.Ordinal);
        var ofList = (await editor.HoverAsync(page, On(Host, "@template", 2).Line, On(Host, "@template", 2).Character))!;
        Assert.Contains("行模板", ofList.Markdown, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Template_is_offered_where_a_component_s_template_parameter_takes_the_content()
    {
        using var editor = await Opened();
        const string page = "Views/Page.arazor";
        async Task<System.Collections.Generic.IReadOnlyList<CompletionItem>> Offered(string marked)
        {
            var cursor = marked.IndexOf('|');
            var text = marked.Remove(cursor, 1);
            editor.Open(page, text);
            await editor.SettleAsync();
            return (await editor.CompleteAsync(page, DocumentText.Create(text).PositionAt(cursor))) ?? [];
        }

        var offered = One(await Offered("<Card>\n    <TextBlock @slot=\"Row\" @|"), "@template");
        Assert.StartsWith("**`@template`**：给组件的模板参数的内容", offered.Documentation, StringComparison.Ordinal);
        Assert.Contains("@slot", Labels(await Offered("<Card>\n    <TextBlock @template=\"item\" @|")));
        // Only directly in the component: inside a control of its content, the content is the control's.
        Assert.DoesNotContain("@template", Labels(await Offered("<Card>\n    <StackPanel>\n        <TextBlock @|")));
        // An items control takes it as its rows; a control in a control does not take it.
        Assert.Contains("@template", Labels(await Offered("<ListBox @|")));
        Assert.DoesNotContain("@template", Labels(await Offered("<StackPanel>\n    <TextBlock @|")));
        Assert.StartsWith("**`@template`**：行模板", One(await Offered("<ListBox @tem|"), "@template").Documentation, StringComparison.Ordinal);
        // The parameter the content goes to is among the slots.
        Assert.Contains("Row", Labels(await Offered("<Card>\n    <TextBlock @slot=\"|\" />")));
    }

    [Fact]
    public async Task The_item_of_the_template_is_declared_where_template_names_it()
    {
        using var editor = await Opened();
        const string page = "Views/Host.arazor";
        var declared = new DefinitionPlace(Full(page), Written(Host, "item", 1));

        Assert.Equal<DefinitionPlace>([declared], await editor.DefinitionAsync(page, On(Host, "@item.", 1, 1)));
        // On the declaration itself.
        Assert.Equal<DefinitionPlace>([declared], await editor.DefinitionAsync(page, On(Host, "@template=\"item", 1, 11)));
        // Written once more inside the content; and nowhere else.
        Assert.Equal(2, (await editor.ReferencesAsync(page, On(Host, "@item.", 1, 1)))!.Count);
        Assert.Single((await editor.ReferencesAsync(page, On(Host, "@item.", 1, 1), includeDeclaration: false))!);
        Assert.Equal(2, (await editor.HighlightsAsync(page, On(Host, "@item.", 1, 1)))!.Count);
    }

    [Fact]
    public async Task The_item_of_the_template_is_written_anew_where_it_is_declared_and_in_its_content()
    {
        using var editor = await Opened();

        var edits = (await editor.RenameAsync("Views/Host.arazor", On(Host, "@item.", 1, 1), "entry"))!;
        var change = Assert.Single(edits.Files);
        var at = DocumentText.Create(Host);
        var host = Host;
        foreach (var edit in change.Edits.OrderByDescending(edit => at.OffsetAt(edit.Range?.Start ?? default)))
        {
            var from = at.OffsetAt(edit.Range?.Start ?? default);
            host = host.Remove(from, at.OffsetAt(edit.Range?.End ?? default) - from).Insert(from, edit.Text);
        }
        Assert.Contains("@template=\"entry\" Text=\"@entry.Title\"", host, StringComparison.Ordinal);
        Assert.Equal(2, change.Edits.Count);
    }

    [Fact]
    public async Task What_the_item_is_is_what_the_template_is_for()
    {
        using var editor = await Opened();

        // The parameter of the component: where the component calls it, it is that parameter.
        Assert.Equal<DefinitionPlace>([new(Full("Views/Card.arazor"), Written(Card, "Row", 2))],
            await editor.DefinitionAsync("Views/Card.arazor", On(Card, "@Row(one)", 1, 1)));
    }
}
