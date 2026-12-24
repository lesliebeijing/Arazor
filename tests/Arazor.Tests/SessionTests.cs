using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Arazor.Generator;
using Arazor.LanguageServer;
using Arazor.LanguageServer.Projects;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// The language service with no editor in it: documents come in, diagnostics and hovers come out (completion
/// has its own tests, on the same editor). The projects are made up here (one that answers at once, with the references the generator tests use); the loader that
/// asks MSBuild has its own tests.
/// </summary>
public sealed class SessionTests : IDisposable
{
    // A small project on disk, as a real one: the generator looks for the project file above a .arazor file
    // when it names the component's namespace. Nothing else of it is needed, every file is opened before it is looked at.
    // Root is the folder of the project; the files are below it, as in a real one.
    private readonly string _root = Path.Combine(Path.GetTempPath(), "arazor-session-" + Guid.NewGuid().ToString("N"), "App");

    public SessionTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Views"));
        File.WriteAllText(Path.Combine(_root, "App.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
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

    private string Root => _root;

    private const string Counter = """
        <TextBlock Text="@Step" />

        @code {
            [Param] public int Step { get; set; } = 1;
            [Param] public Action? OnTick { get; set; }
        }
        """;

    private const string Page = """
        @using Arazor.Demo.Models

        <StackPanel Spacing="4">
            <ListBox Grid.Row="1" ItemsSource="@Rows" @template="row" @ref="List">
                <TextBlock Text="@row.Title" />
            </ListBox>
            <Counter Step="2" @onTick="OnTick" />
            @foreach (var item in Rows) {
                <CheckBox @key="item.Id" Content="@item.Title" />
            }
            剩余 @Rows.Count 项
        </StackPanel>

        @code {
            public System.Collections.Generic.List<int> Rows { get; } = new();
            private void OnTick() { }
        }
        """;

    private string Full(string path) => Path.Combine(Root, path);

    internal static ProjectSnapshot Project(string path, params string[] markup)
        => new(path, GeneratorTests.ReferencePaths(), Array.Empty<string>(),
            markup.Select(file => Path.Combine(Path.GetDirectoryName(path)!, file)).ToArray(),
            new ProjectOptions(Path.GetFileNameWithoutExtension(path), "latest", "enable", new[] { "DEBUG", "TRACE" }));

    internal sealed class FakeLoader : IProjectLoader
    {
        public readonly Dictionary<string, ProjectSnapshot> Projects = new(Paths.Comparison);
        public readonly List<string> Loads = new();
        public Func<string, ProjectLoadResult>? Answer;

        public string? FindProject(string documentPath)
            // The project file, as the real loader gives it: the nearest one above the document.
            => Projects.Values.Where(project => project.Contains(documentPath))
                .OrderByDescending(project => project.Directory.Length).Select(project => project.Path).FirstOrDefault();

        public Task<ProjectLoadResult> LoadAsync(string projectPath, CancellationToken cancellation)
        {
            Loads.Add(projectPath);
            return Task.FromResult(Answer?.Invoke(projectPath) ?? new ProjectLoadResult(Projects[projectPath], null));
        }
    }

    /// <summary>What an editor does with the session, and what it gets. The completion tests drive it the same way.</summary>
    internal sealed class Editor : IDisposable
    {
        public readonly FakeLoader Loader = new();
        public readonly List<DocumentDiagnostics> PublishedAll = new();
        public readonly List<ServerMessage> Messages = new();
        public readonly ArazorSession Session;

        private readonly string _root;

        private string PathOf(string path) => Path.GetFullPath(Path.Combine(_root, path));

        public Editor(string root, ArazorSessionOptions? options = null, params ProjectSnapshot[] projects)
        {
            _root = root;
            foreach (var project in projects) Loader.Projects[project.Path] = project;
            Session = new ArazorSession(Loader, options);
            Session.Diagnostics += diagnostics => { lock (PublishedAll) PublishedAll.Add(diagnostics); };
            Session.Message += message => { lock (Messages) Messages.Add(message); };
        }


        public void Open(string path, string text) => Session.DidOpen(PathOf(path), text, 1);

        public void Replace(string path, string text, int version = 2) => Session.DidChange(PathOf(path), version, new[] { new TextChange(null, text) });

        public Task SettleAsync() => Session.WhenSettledAsync(TestContext.Current.CancellationToken);

        public int Published(string path)
        {
            lock (PublishedAll) return PublishedAll.Count(diagnostics => Paths.Comparison.Equals(diagnostics.Path, PathOf(path)));
        }

        /// <summary>What was published last for a document.</summary>
        public DocumentDiagnostics Last(string path)
        {
            lock (PublishedAll) return PublishedAll.Last(diagnostics => Paths.Comparison.Equals(diagnostics.Path, PathOf(path)));
        }

        public Task<SignatureHelpResult?> SignatureHelpAsync(string path, TextPosition position)
            => Session.SignatureHelpAsync(PathOf(path), position, TestContext.Current.CancellationToken);

        public Task<IReadOnlyList<DocumentSymbolItem>?> DocumentSymbolsAsync(string path)
            => Session.DocumentSymbolsAsync(PathOf(path), TestContext.Current.CancellationToken);

        public Task<HoverResult?> HoverAsync(string path, int line, int character)
            => Session.HoverAsync(PathOf(path), new TextPosition(line, character), TestContext.Current.CancellationToken);

        public Task<IReadOnlyList<DefinitionPlace>?> DefinitionAsync(string path, TextPosition position)
            => Session.DefinitionAsync(PathOf(path), position, TestContext.Current.CancellationToken);

        public Task<IReadOnlyList<DefinitionPlace>?> DefinitionInCSharpAsync(string path, string text, TextPosition position)
            => Session.DefinitionInCSharpAsync(PathOf(path), text, position, TestContext.Current.CancellationToken);

        public Task<IReadOnlyList<ReferencePlace>?> ReferencesAsync(string path, TextPosition position, bool includeDeclaration = true)
            => Session.ReferencesAsync(PathOf(path), position, includeDeclaration, TestContext.Current.CancellationToken);

        public Task<IReadOnlyList<TextRange>?> HighlightsAsync(string path, TextPosition position)
            => Session.HighlightsAsync(PathOf(path), position, TestContext.Current.CancellationToken);

        public Task<string?> MetadataTextAsync(string address) => Session.MetadataTextAsync(address, TestContext.Current.CancellationToken);

        public Task<RenameSpot?> PrepareRenameAsync(string path, TextPosition position)
            => Session.PrepareRenameAsync(PathOf(path), position, TestContext.Current.CancellationToken);

        public Task<RenameEdits?> RenameAsync(string path, TextPosition position, string newName)
            => Session.RenameAsync(PathOf(path), position, newName, TestContext.Current.CancellationToken);

        public Task<RenameEdits?> FileRenamedAsync(string oldPath, string newPath)
            => Session.FileRenamedAsync(PathOf(oldPath), PathOf(newPath), TestContext.Current.CancellationToken);

        public int VersionOf(string path) => Session.VersionOf(PathOf(path));

        public Task<IReadOnlyList<CompletionItem>?> CompleteAsync(string path, TextPosition position)
            => Session.CompleteAsync(PathOf(path), position, TestContext.Current.CancellationToken);

        public Task<string?> DescribeAsync(CompletionKey key) => Session.DescribeCompletionAsync(key, TestContext.Current.CancellationToken);

        public void Dispose() => Session.Dispose();
    }

    /// <summary>The zero-based line and character of a piece of text.</summary>
    internal static TextPosition At(string text, string needle, int occurrence = 1)
    {
        var offset = -1;
        for (var i = 0; i < occurrence; i++) offset = text.IndexOf(needle, offset + 1, StringComparison.Ordinal);
        Assert.True(offset >= 0, needle + " is not in the text");
        var line = text.AsSpan(0, offset).Count('\n');
        return new TextPosition(line, offset - text.LastIndexOf('\n', offset) - 1);
    }

    /// <summary>
    /// The exact places a name is written in a text, as an editor counts lines and characters: every time it is there as
    /// a word of its own (not inside a longer name), in the order the text has them.
    /// </summary>
    internal static List<TextRange> Written(string text, string name)
    {
        var found = new List<TextRange>();
        for (var at = text.IndexOf(name, StringComparison.Ordinal); at >= 0; at = text.IndexOf(name, at + 1, StringComparison.Ordinal))
        {
            var before = at == 0 || !(char.IsLetterOrDigit(text[at - 1]) || text[at - 1] == '_');
            var after = at + name.Length == text.Length || !(char.IsLetterOrDigit(text[at + name.Length]) || text[at + name.Length] == '_');
            if (before && after) found.Add(DocumentText.Create(text).RangeOf(at, name.Length));
        }
        Assert.NotEmpty(found);
        return found;
    }

    [Fact]
    public async Task An_open_document_is_underlined_at_once_for_what_parsing_finds_and_then_for_what_binding_finds()
    {
        using var editor = new Editor(Root, null, Project(Full("App.csproj"), "Views/List.arazor"));
        editor.Open("Views/List.arazor", "<StackPanel>\n    <ListBox NoSuch=\"1\" />\n</StackPanel>\n");

        // Right away: nothing wrong with the markup itself.
        Assert.Empty(editor.Last("Views/List.arazor").Diagnostics);
        await editor.SettleAsync();

        // Then what the type says: "NoSuch" is not a property of ListBox, underlined where the name is.
        var diagnostic = Assert.Single(editor.Last("Views/List.arazor").Diagnostics);
        Assert.Equal("ARZ0006", diagnostic.Id);
        Assert.Equal(new TextRange(new TextPosition(1, 13), new TextPosition(1, 19)), diagnostic.Range);
    }

    [Fact]
    public async Task Ranges_are_counted_in_utf16_units_like_the_editor_counts_them()
    {
        using var editor = new Editor(Root, null, Project(Full("App.csproj"), "Views/List.arazor"));
        const string text = "<TextBlock Text=\"中文😀\" NoSuch=\"1\" />\n";
        editor.Open("Views/List.arazor", text);
        await editor.SettleAsync();

        var diagnostic = Assert.Single(editor.Last("Views/List.arazor").Diagnostics);
        Assert.Equal(new TextRange(At(text, "NoSuch"), At(text, "NoSuch") with { Character = At(text, "NoSuch").Character + 6 }), diagnostic.Range);
    }

    [Fact]
    public async Task A_change_in_one_file_reaches_the_documents_that_use_it()
    {
        using var editor = new Editor(Root, null, Project(Full("App.csproj"), "Views/Counter.arazor", "Views/Host.arazor"));
        editor.Open("Views/Counter.arazor", Counter);
        editor.Open("Views/Host.arazor", "<Counter Step=\"2\" NoSuch=\"3\" />\n");
        await editor.SettleAsync();
        Assert.Contains(editor.Last("Views/Host.arazor").Diagnostics, diagnostic => diagnostic.Message.Contains("NoSuch", StringComparison.Ordinal));

        // The component gets the property; the document that uses it did not change.
        editor.Replace("Views/Counter.arazor", Counter.Replace("[Param] public int Step", "[Param] public int NoSuch { get; set; }\n            [Param] public int Step", StringComparison.Ordinal));
        await editor.SettleAsync();

        Assert.Empty(editor.Last("Views/Host.arazor").Diagnostics);
    }

    [Fact]
    public async Task Changes_are_applied_where_the_editor_says_they_are()
    {
        using var editor = new Editor(Root, null, Project(Full("App.csproj"), "Views/List.arazor"));
        editor.Open("Views/List.arazor", "<ListBox ItemsSource=\"@Rows\" />\n\n@code {\n    public int[] Rows { get; } = new[] { 1, 2 };\n}\n");
        await editor.SettleAsync();
        Assert.Empty(editor.Last("Views/List.arazor").Diagnostics);

        // A typed "1" at the end of the attribute name.
        editor.Session.DidChange(Full("Views/List.arazor"), 2, new[] { new TextChange(TextRange.Of(new TextPosition(0, 20)), "1") });
        await editor.SettleAsync();

        var diagnostic = Assert.Single(editor.Last("Views/List.arazor").Diagnostics);
        Assert.Equal("ARZ0006", diagnostic.Id);
        Assert.Equal(new TextRange(new TextPosition(0, 9), new TextPosition(0, 21)), diagnostic.Range);
    }

    [Fact]
    public async Task Typing_in_a_burst_ends_with_the_diagnostics_of_the_last_text()
    {
        using var editor = new Editor(Root, null, Project(Full("App.csproj"), "Views/List.arazor"));
        editor.Open("Views/List.arazor", "<ListBox />\n");
        for (var i = 0; i < 20; i++) editor.Replace("Views/List.arazor", i % 2 == 1 ? "<ListBox NoSuch" + i + "=\"1\" />\n" : "<ListBox />\n", 2 + i);

        await editor.SettleAsync();

        var diagnostic = Assert.Single(editor.Last("Views/List.arazor").Diagnostics);
        Assert.Contains("NoSuch19", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Closing_a_document_clears_what_was_underlined()
    {
        using var editor = new Editor(Root, null, Project(Full("App.csproj"), "Views/List.arazor"));
        editor.Open("Views/List.arazor", "<ListBox NoSuch=\"1\" />\n");
        await editor.SettleAsync();
        Assert.NotEmpty(editor.Last("Views/List.arazor").Diagnostics);

        editor.Session.DidClose(Full("Views/List.arazor"));

        Assert.Empty(editor.Last("Views/List.arazor").Diagnostics);
        Assert.Equal(-1, editor.Last("Views/List.arazor").Version);
    }

    [Fact]
    public async Task An_effect_method_of_another_shape_is_underlined_with_what_the_build_says()
    {
        using var editor = new Editor(Root, null, Project(Full("App.csproj"), "Views/List.arazor"));
        editor.Open("Views/List.arazor", "<StackPanel />\n\n@code {\n    [Effect] private int Count() => 1;\n}\n");
        await editor.SettleAsync();

        // The language service and the build say it with the same code: the emitter's.
        var diagnostic = Assert.Single(editor.Last("Views/List.arazor").Diagnostics, item => item.Id == "ARZ0004");
        Assert.Contains("返回类型", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Hovering_a_tag_shows_the_type_it_resolves_to()
    {
        using var editor = new Editor(Root, null, Project(Full("App.csproj"), "Views/Page.arazor"));
        editor.Open("Views/Page.arazor", Page);
        await editor.SettleAsync();

        var hover = await editor.HoverAsync("Views/Page.arazor", At(Page, "<ListBox").Line, At(Page, "<ListBox").Character + 3);

        Assert.NotNull(hover);
        Assert.Contains("class Avalonia.Controls.ListBox", hover.Markdown, StringComparison.Ordinal);
        Assert.Equal(new TextRange(At(Page, "ListBox"), At(Page, "ListBox") with { Character = At(Page, "ListBox").Character + 7 }), hover.Range);
    }

    [Fact]
    public async Task Hovering_a_component_tag_says_which_file_it_comes_from()
    {
        using var editor = new Editor(Root, null, Project(Full("App.csproj"), "Views/Page.arazor", "Views/Counter.arazor"));
        editor.Open("Views/Counter.arazor", Counter);
        editor.Open("Views/Page.arazor", Page);
        await editor.SettleAsync();

        var hover = await editor.HoverAsync("Views/Page.arazor", At(Page, "<Counter").Line, At(Page, "<Counter").Character + 2);

        Assert.NotNull(hover);
        Assert.Contains("class App.Views.Counter", hover.Markdown, StringComparison.Ordinal);
        Assert.Contains("Counter.arazor", hover.Markdown, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Hovering_an_attribute_shows_the_property_or_the_event_behind_it()
    {
        using var editor = new Editor(Root, null, Project(Full("App.csproj"), "Views/Page.arazor", "Views/Counter.arazor"));
        editor.Open("Views/Counter.arazor", Counter);
        editor.Open("Views/Page.arazor", Page);
        await editor.SettleAsync();

        Task<HoverResult?> On(string needle) => editor.HoverAsync("Views/Page.arazor", At(Page, needle).Line, At(Page, needle).Character);

        var property = await On("ItemsSource=\"");
        Assert.NotNull(property);
        Assert.Contains("ItemsSource { get; set; }", property.Markdown, StringComparison.Ordinal);
        Assert.Equal(new TextRange(At(Page, "ItemsSource"), At(Page, "ItemsSource") with { Character = At(Page, "ItemsSource").Character + 11 }), property.Range);

        // An attached property is a static method that sets it for another control.
        Assert.Contains("static void Grid.SetRow(", (await On("Grid.Row"))!.Markdown, StringComparison.Ordinal);

        // A callback of a component is one of its properties.
        Assert.Contains("Action? OnTick { get; set; }", (await On("@onTick"))!.Markdown, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Hovering_a_directive_says_what_it_does()
    {
        using var editor = new Editor(Root, null, Project(Full("App.csproj"), "Views/Page.arazor"));
        editor.Open("Views/Page.arazor", Page);
        await editor.SettleAsync();

        Task<HoverResult?> On(string needle) => editor.HoverAsync("Views/Page.arazor", At(Page, needle).Line, At(Page, needle).Character);

        Assert.Contains("行模板", (await On("@template"))!.Markdown, StringComparison.Ordinal);
        // "@key" is taken out of the document when it is read (it belongs to the loop); it is still explained.
        var key = await On("@key");
        Assert.NotNull(key);
        Assert.Contains("@key", key.Markdown, StringComparison.Ordinal);
        Assert.Equal(new TextRange(At(Page, "@key"), At(Page, "@key") with { Character = At(Page, "@key").Character + 4 }), key.Range);
    }

    [Fact]
    public async Task There_is_no_hover_on_text_and_the_C_sharp_is_said_by_what_it_is_bound_to()
    {
        using var editor = new Editor(Root, null, Project(Full("App.csproj"), "Views/Page.arazor"));
        editor.Open("Views/Page.arazor", Page);
        await editor.SettleAsync();
        Task<HoverResult?> On(string needle, int into = 0) => editor.HoverAsync("Views/Page.arazor", At(Page, needle).Line, At(Page, needle).Character + into);

        Assert.Null(await On("剩余"));
        // In an expression: what the compiler bound the name to, over the name and nothing else.
        var rows = (await On("@Rows.Count", 2))!;
        Assert.Contains("List<int>", rows.Markdown, StringComparison.Ordinal);
        Assert.Equal(At(Page, "@Rows.Count") with { Character = At(Page, "@Rows.Count").Character + 1 }, rows.Range.Start);
        Assert.Equal(At(Page, "@Rows.Count") with { Character = At(Page, "@Rows.Count").Character + 5 }, rows.Range.End);
        Assert.Null(await On("@Rows.Count", 0));   // the "@" is not a name
        // The item of a loop: Arazor's own, said in the user's words.
        var item = (await On("@item.Title", 2))!;
        Assert.Contains("int item", item.Markdown, StringComparison.Ordinal);
        Assert.Equal(At(Page, "@item.Title") with { Character = At(Page, "@item.Title").Character + 1 }, item.Range.Start);
        // In the code block: a method, the type of a member, a keyword's name in its declaration.
        Assert.Contains("private void App.Views.Page.OnTick()", (await On("private void OnTick()", 13))!.Markdown, StringComparison.Ordinal);
        Assert.Null(await On("void OnTick()"));   // a keyword is no name
        Assert.Contains("class System.Collections.Generic.List", (await On("List<int> Rows"))!.Markdown, StringComparison.Ordinal);
        Assert.Contains("List<int> App.Views.Page.Rows { get; }", (await On("Rows { get; }"))!.Markdown, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Hovering_a_state_or_a_derived_value_in_the_code_says_it_is_one()
    {
        using var editor = new Editor(Root, null, Project(Full("App.csproj"), "Views/Page.arazor"));
        const string page = """
            <StackPanel>
                <TextBlock Text="@_count" />
                <TextBlock Text="@Twice" />
            </StackPanel>

            @code {
                [State] private int _count;
                [Derived] public int Twice => _count * 2;
            }
            """;
        editor.Open("Views/Page.arazor", page);
        await editor.SettleAsync();
        Task<HoverResult?> On(string needle, int into = 0) => editor.HoverAsync("Views/Page.arazor", At(page, needle).Line, At(page, needle).Character + into);

        var state = (await On("@_count", 1))!;
        Assert.StartsWith("Arazor 的状态", state.Markdown, StringComparison.Ordinal);
        Assert.Contains("private int App.Views.Page._count { get; set; }", state.Markdown, StringComparison.Ordinal);
        // Where it is declared too.
        Assert.StartsWith("Arazor 的状态", (await On("_count;", 0))!.Markdown, StringComparison.Ordinal);
        Assert.StartsWith("Arazor 的派生值", (await On("@Twice", 1))!.Markdown, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_project_that_cannot_be_loaded_leaves_the_parse_and_says_why_once()
    {
        using var editor = new Editor(Root, null, Project(Full("App.csproj"), "Views/List.arazor"));
        editor.Loader.Answer = _ => ProjectLoadResult.Failed("dotnet 不在 PATH 上");
        editor.Open("Views/List.arazor", "<StackPanel>\n    <ListBox NoSuch=\"1\" />\n</StackPanel>\n");

        await editor.SettleAsync();
        Assert.Empty(editor.Last("Views/List.arazor").Diagnostics);
        Assert.Single(editor.Messages, message => message.Kind == MessageKind.Warning && message.Text.Contains("dotnet 不在", StringComparison.Ordinal));

        // With no types to check against, every change is answered by the parse alone.
        editor.Replace("Views/List.arazor", "<StackPanel>\n    <TextBlock Text=\"x\"\n</StackPanel>\n");
        Assert.Contains(editor.Last("Views/List.arazor").Diagnostics, diagnostic => diagnostic.Id == "ARZ0001");
        Assert.Single(editor.Messages);
    }

    [Fact]
    public async Task A_comment_of_C_sharp_in_markup_comes_as_a_warning_and_the_rest_of_the_file_is_said_all_the_same()
    {
        using var editor = new Editor(Root, null, Project(Full("App.csproj"), "Views/List.arazor"));
        const string page = "<StackPanel>\n    // 这里是说明\n    <ListBox NoSuch=\"1\" />\n</StackPanel>\n";
        editor.Open("Views/List.arazor", page);
        await editor.SettleAsync();

        var diagnostics = editor.Last("Views/List.arazor").Diagnostics;
        var said = Assert.Single(diagnostics, diagnostic => diagnostic.Id == "ARZ0014");
        Assert.Equal(MessageKind.Warning, said.Severity);
        var at = At(page, "// 这里是说明");
        Assert.Equal(new TextRange(at, at with { Character = at.Character + "// 这里是说明".Length }), said.Range); // the whole comment
        // What is wrong next to it is said with it, and is the error.
        var wrong = Assert.Single(diagnostics, diagnostic => diagnostic.Id == "ARZ0006");
        Assert.Equal(MessageKind.Error, wrong.Severity);
    }

    [Fact]
    public async Task A_file_outside_every_project_gets_the_parse_and_nothing_else()
    {
        using var editor = new Editor(Root, null, Project(Full("App.csproj"), "Views/List.arazor"));
        var outside = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(Root))!, "arazor-outside-" + Guid.NewGuid().ToString("N"), "Loose.arazor");
        editor.Session.DidOpen(outside, "<StackPanel>\n    <ListBox NoSuch=\"1\" />\n</StackPanel>\n", 1);
        DocumentDiagnostics[] Published()
        {
            lock (editor.PublishedAll) return editor.PublishedAll.Where(diagnostics => Paths.Comparison.Equals(diagnostics.Path, outside)).ToArray();
        }

        Assert.Empty(Assert.Single(Published()).Diagnostics);
        await editor.SettleAsync();
        Assert.Empty(Assert.Single(Published()).Diagnostics);
        Assert.Null(await editor.Session.HoverAsync(outside, new TextPosition(1, 6), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Diagnostics_can_be_left_to_someone_else()
    {
        using var editor = new Editor(Root, new ArazorSessionOptions { Diagnostics = false }, Project(Full("App.csproj"), "Views/Page.arazor"));
        editor.Open("Views/Page.arazor", Page.Replace("@template=\"row\"", "@template=\"row\" NoSuch=\"1\"", StringComparison.Ordinal));
        await editor.SettleAsync();

        Assert.Equal(0, editor.Published("Views/Page.arazor"));
        // The work is still done: a hover is answered.
        Assert.Contains("class Avalonia.Controls.ListBox", (await editor.HoverAsync("Views/Page.arazor", At(Page, "<ListBox").Line, At(Page, "<ListBox").Character + 3))!.Markdown, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_project_file_that_changed_on_disk_makes_the_project_be_looked_at_again()
    {
        using var editor = new Editor(Root, null, Project(Full("App.csproj"), "Views/List.arazor"));
        editor.Open("Views/List.arazor", "<ListBox />\n");
        await editor.SettleAsync();
        Assert.Single(editor.Loader.Loads);

        editor.Session.FilesChanged(new[] { Full("App.csproj"), Full("Other/Unrelated.csproj") });
        await editor.SettleAsync();

        Assert.Equal(2, editor.Loader.Loads.Count);
    }
    [Fact]
    public async Task Hovering_in_a_style_block_shows_what_a_rule_says()
    {
        const string page = "<StackPanel />\n\n@style {\n    <Button Classes=\"primary\" @template>\n        <Border Background=\"Red\" CornerRadius=\"6\" />\n    </Button>\n}";
        using var editor = new Editor(Root, null, Project(Full("App.csproj"), "Views/Page.arazor"));
        editor.Open("Views/Page.arazor", page);
        await editor.SettleAsync();
        Assert.Empty(editor.Last("Views/Page.arazor").Diagnostics);

        // The tag is a type and an attribute a property there, as they are in the view.
        var border = await editor.HoverAsync("Views/Page.arazor", At(page, "<Border").Line, At(page, "<Border").Character + 3);
        Assert.Contains("class Avalonia.Controls.Border", border!.Markdown, StringComparison.Ordinal);
        var corner = await editor.HoverAsync("Views/Page.arazor", At(page, "CornerRadius").Line, At(page, "CornerRadius").Character + 2);
        Assert.Contains("CornerRadius", corner!.Markdown, StringComparison.Ordinal);

        // Of a rule, Classes says what it selects, and @template where the rules nested in it are looked for.
        var classes = await editor.HoverAsync("Views/Page.arazor", At(page, "Classes").Line, At(page, "Classes").Character + 1);
        Assert.Contains("选择器", classes!.Markdown, StringComparison.Ordinal);
        Assert.Contains("伪类", classes.Markdown, StringComparison.Ordinal);
        var template = await editor.HoverAsync("Views/Page.arazor", At(page, "@template").Line, At(page, "@template").Character + 2);
        Assert.Contains("模板", template!.Markdown, StringComparison.Ordinal);

        // And the word of the block says what the block is.
        var style = await editor.HoverAsync("Views/Page.arazor", At(page, "@style").Line, At(page, "@style").Character + 2);
        Assert.Contains("样式规则", style!.Markdown, StringComparison.Ordinal);

        // @when says how its conditions combine.
        const string when = "<StackPanel />\n\n@style {\n    <Border Classes=\"field\" @when=\"IsEnabled=false|IsVisible=true\" Background=\"Red\" />\n}";
        editor.Replace("Views/Page.arazor", when);
        await editor.SettleAsync();
        var hover = await editor.HoverAsync("Views/Page.arazor", At(when, "@when").Line, At(when, "@when").Character + 2);
        Assert.Contains("IsEnabled=false", hover!.Markdown, StringComparison.Ordinal);
        Assert.Contains("|", hover.Markdown, StringComparison.Ordinal);
    }


}

public sealed class DocumentTextTests
{
    [Fact]
    public void Positions_are_lines_and_utf16_units_and_stay_inside_the_text()
    {
        var document = DocumentText.Create("a\r\n中文😀\n\n");

        Assert.Equal(4, document.LineCount);
        Assert.Equal(new TextPosition(1, 4), document.PositionAt("a\r\n中文😀".Length));
        Assert.Equal("a\r\n中文😀".Length, document.OffsetAt(new TextPosition(1, 4)));

        // Past the end of a line is the end of the line; past the end of the file is the end of the file.
        Assert.Equal("a\r\n中文😀".Length, document.OffsetAt(new TextPosition(1, 400)));
        Assert.Equal(new TextPosition(3, 0), document.PositionAt(100));
        Assert.Equal(document.Text.Length, document.OffsetAt(new TextPosition(99, 99)));
    }

    [Fact]
    public void A_change_replaces_its_range_and_a_change_without_one_replaces_everything()
    {
        var document = DocumentText.Create("one two\nthree\n", 1);

        var edited = document.Apply(new TextChange(new TextRange(new TextPosition(0, 4), new TextPosition(0, 7)), "2"), 2);
        Assert.Equal("one 2\nthree\n", edited.Text);
        Assert.Equal(2, edited.Version);
        Assert.Equal(1, document.Version);

        Assert.Equal("全部\n", document.Apply(new TextChange(null, "全部\n"), 3).Text);
    }
}

public sealed class RangesTests
{
    private const string Source = "<NoSuchControl />\n@foreach (var i in xs) {\n    <Button FontWeight=\"Boldd\" />\n}\n    [State] int x = y;";

    private static TextRange Of(int offset) => Ranges.Of(DocumentText.Create(Source), offset);

    [Fact]
    public void A_tag_is_underlined_by_its_name_and_a_directive_by_its_word()
    {
        // "<Button" starts with a character that is not part of the name, and is underlined with it.
        Assert.Equal(new TextRange(new TextPosition(0, 0), new TextPosition(0, 14)), Of(0));
        Assert.Equal(new TextRange(new TextPosition(1, 0), new TextPosition(1, 8)), Of(Source.IndexOf("@foreach", StringComparison.Ordinal)));
    }

    [Fact]
    public void An_attribute_is_underlined_by_its_whole_name()
    {
        var attribute = Source.IndexOf("FontWeight", StringComparison.Ordinal);

        Assert.Equal(new TextRange(new TextPosition(2, 12), new TextPosition(2, 22)), Of(attribute));
    }

    [Fact]
    public void What_is_reported_from_the_spaces_before_it_is_underlined_from_where_it_starts()
    {
        var member = Source.IndexOf("[State]", StringComparison.Ordinal);

        Assert.Equal(new TextRange(new TextPosition(4, 4), new TextPosition(4, 5)), Of(member - 4));
    }

    [Fact]
    public void The_end_of_the_file_and_a_single_character_are_places_too()
    {
        Assert.Equal(TextRange.Of(new TextPosition(4, 22)), Of(Source.Length));
        Assert.Equal(new TextRange(new TextPosition(3, 0), new TextPosition(3, 1)), Of(Source.IndexOf("\n}", StringComparison.Ordinal) + 1));
    }
}
