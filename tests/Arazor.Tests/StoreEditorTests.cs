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
/// A store in the editor: a file with a <c>@code</c> block and no markup is read like any other file's code — what is
/// said of its code, completion, hover, definition, references and rename all work in it — and it is not offered as a
/// tag. The projects are made up here, as in the session tests.
/// </summary>
public sealed class StoreEditorTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "arazor-store-" + Guid.NewGuid().ToString("N"), "App");

    private const string Store = """
        @code {
            [State] public int Count { get; set; }
            public void Add() => Count++;
        }
        """;

    private const string Page = """
        <StackPanel>
            <TextBlock Text="@Store.Count" />
            <Button Content="+" @onClick="@(() => Store.Add())" />
        </StackPanel>

        @code {
            public CounterStore Store { get; } = new();
        }
        """;

    private const string StoreFile = "Views/CounterStore.arazor";
    private const string PageFile = "Views/Page.arazor";

    private static readonly ProjectOptions Options = new("App", "latest", "enable", ["DEBUG", "TRACE"]);

    public StoreEditorTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Views"));
        File.WriteAllText(Full("App.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        File.WriteAllText(Full(StoreFile), Store);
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

    private static string[] Labels(System.Collections.Generic.IReadOnlyList<CompletionItem> items) => items.Select(item => item.Label).ToArray();

    private SessionTests.Editor Editor() => new(_root, null,
        new ProjectSnapshot(Full("App.csproj"), GeneratorTests.ReferencePaths(), [], [Full(StoreFile)], Options));

    private async Task<SessionTests.Editor> Opened(string page = Page)
    {
        var editor = Editor();
        editor.Open(PageFile, page);
        await editor.SettleAsync();
        return editor;
    }

    [Fact]
    public async Task What_is_wrong_with_a_store_is_said_in_it_as_it_is_in_a_component()
    {
        using var editor = Editor();
        editor.Open(StoreFile, "@code {\n    [Param] public int Step { get; set; }\n    public int Broken => nope;\n}\n");
        await editor.SettleAsync();

        var diagnostics = editor.Last(StoreFile).Diagnostics;
        var parameter = Assert.Single(diagnostics, diagnostic => diagnostic.Id == "ARZ0004");
        Assert.Equal(1, parameter.Range.Start.Line); // said of the member, on its own line
        Assert.Contains("[Param]", parameter.Message, StringComparison.Ordinal);
        // And what the compiler says of the C# is said where it is written.
        Assert.Contains(diagnostics, diagnostic => diagnostic.Id.StartsWith("CS", StringComparison.Ordinal) && diagnostic.Range.Start.Line == 2);
    }

    [Fact]
    public async Task A_name_in_a_page_goes_to_the_store_that_declares_it()
    {
        using var editor = await Opened();

        var add = SessionTests.At(Page, "Store.Add()") with { Character = SessionTests.At(Page, "Store.Add()").Character + 6 };
        Assert.Equal<DefinitionPlace>([new(Full(StoreFile), SessionTests.Written(Store, "Add")[0])], await editor.DefinitionAsync(PageFile, add));

        var count = SessionTests.At(Page, "@Store.Count") with { Character = SessionTests.At(Page, "@Store.Count").Character + 7 };
        Assert.Equal<DefinitionPlace>([new(Full(StoreFile), SessionTests.Written(Store, "Count")[0])], await editor.DefinitionAsync(PageFile, count));
    }

    [Fact]
    public async Task A_using_line_of_a_store_hovers_what_it_names()
    {
        using var editor = await Opened();
        const string withUsing = "@using System.Collections.Generic\n\n" + Store;
        editor.Open(StoreFile, withUsing);
        await editor.SettleAsync();

        // What a @using line names is answered whatever the rest of the file is: a store has no markup to hover.
        var at = SessionTests.At(withUsing, "System.Collections.Generic");
        var hover = await editor.HoverAsync(StoreFile, at.Line, at.Character + 7);

        Assert.NotNull(hover);
        Assert.Contains("namespace", hover.Markdown, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_store_member_is_renamed_where_the_project_writes_it()
    {
        using var editor = await Opened();
        editor.Open(StoreFile, Store);
        await editor.SettleAsync();

        var renamed = await editor.RenameAsync(StoreFile, SessionTests.Written(Store, "Add")[0].Start, "Increase");

        Assert.NotNull(renamed);
        var inStore = renamed.Files.SingleOrDefault(change => change.Path.EndsWith("CounterStore.arazor", StringComparison.Ordinal));
        var inPage = renamed.Files.SingleOrDefault(change => change.Path.EndsWith("Page.arazor", StringComparison.Ordinal));
        Assert.NotNull(inStore);
        Assert.Equal("Increase", Assert.Single(inStore!.Edits).Text);
        Assert.Equal("Increase", Assert.Single(inPage!.Edits).Text);
    }

    [Fact]
    public async Task The_code_of_a_store_completes_and_a_page_completes_what_the_store_has()
    {
        using var editor = await Opened();

        // The store as it is on disk, with a member being written in the editor.
        const string written = "@code {\n    [State] public int Count { get; set; }\n    public void Add() => Count++;\n    public int Twice() => Cou\n}\n";
        editor.Open(StoreFile, written);
        await editor.SettleAsync();
        var typing = SessionTests.At(written, "=> Cou") with { Character = SessionTests.At(written, "=> Cou").Character + 5 };
        Assert.Contains("Count", Labels((await editor.CompleteAsync(StoreFile, typing)) ?? []));

        const string page = "<StackPanel>\n    <TextBlock Text=\"@Store.\" />\n</StackPanel>\n\n@code { public CounterStore Store { get; } = new(); }\n";
        editor.Open(PageFile, page);
        await editor.SettleAsync();
        var at = SessionTests.At(page, "@Store.") with { Character = SessionTests.At(page, "@Store.").Character + 7 };
        var members = Labels((await editor.CompleteAsync(PageFile, at)) ?? []);
        Assert.Contains("Count", members);
        Assert.Contains("Add", members);
    }

    [Fact]
    public async Task What_is_wrong_with_a_shortcut_is_underlined_and_the_attributes_are_offered_in_code()
    {
        const string page = "<StackPanel />\n\n@code {\n    [Provide] public CounterStore Session { get; } = new();\n    [Shortcut(\"Ctrl+Qqq\")] void Save() { }\n}\n";
        using (var editor = await Opened(page))
        {
            // The gesture is read at compile time, in the editor as in the build.
            var said = Assert.Single(editor.Last(PageFile).Diagnostics, diagnostic => diagnostic.Id == "ARZ0007");
            Assert.Equal(4, said.Range.Start.Line);
            Assert.Contains("Qqq", said.Message, StringComparison.Ordinal);
        }

        const string typing = "<StackPanel />\n\n@code {\n    [Pro\n}\n";
        using (var editor = await Opened(typing))
        {
            var at = SessionTests.At(typing, "[Pro") with { Character = SessionTests.At(typing, "[Pro").Character + 4 };
            Assert.Contains(Labels((await editor.CompleteAsync(PageFile, at)) ?? []), label => label.StartsWith("Provide", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task A_store_is_not_offered_as_a_tag_and_is_said_so_when_it_is_written_as_one()
    {
        const string page = "<StackPanel>\n    <CounterStore />\n</StackPanel>\n";
        using var editor = await Opened(page);

        var said = Assert.Single(editor.Last(PageFile).Diagnostics, diagnostic => diagnostic.Id == "ARZ0013");
        Assert.Equal(1, said.Range.Start.Line);
        Assert.Contains("store", said.Message, StringComparison.Ordinal);

        const string typing = "<StackPanel>\n    <\n</StackPanel>\n";
        editor.Open(PageFile, typing);
        await editor.SettleAsync();
        var tags = Labels((await editor.CompleteAsync(PageFile, SessionTests.At(typing, "    <") with { Character = 5 })) ?? []);
        Assert.Contains("TextBlock", tags);
        Assert.DoesNotContain("CounterStore", tags);
    }
}
