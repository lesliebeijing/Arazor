using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Arazor.LanguageServer;
using Arazor.LanguageServer.Projects;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// Writing a name anew (<see cref="Rename"/>): what is typed over, what is refused and why, and what every file of the
/// project is changed to — said as changes to the text, which are made here to see what comes of them. The editor
/// renames a component's file; that is checked by the session knowing the file by its new name after.
/// </summary>
public sealed class RenameTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "arazor-rename-" + Guid.NewGuid().ToString("N"), "App");

    private const string Item = """
        namespace App.Models;

        public record Item(string Key, string Title);
        """;

    private const string Counter = """
        <Border Child="@ChildContent()" />

        @code {
            [Param] public int Step { get; set; }
            [Param] public Action? OnTick { get; set; }
            [Param] public System.Func<Avalonia.Controls.Control>? ChildContent { get; set; }
            private int taps;
            private void Bump() { taps++; Step = taps; }
        }
        """;

    private const string Host = """
        @using App.Models

        <StackPanel>
            <Counter Step="1" @onTick="Tick">
                <TextBlock Text="a" />
            </Counter>
            <Counter Step="2" />
            <TextBox @bind-Text="note" />
            @foreach (var item in Items)
            {
                <CheckBox @key="item.Key" Content="@item.Title" />
            }
        </StackPanel>

        @code {
            public System.Collections.Generic.List<Item> Items { get; } = [];
            private string note = "";
            private int ticks;
            private void Tick() { ticks++; }
            private Counter New() => new Counter { Step = 3 };
        }
        """;

    public RenameTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Views"));
        Directory.CreateDirectory(Path.Combine(_root, "Models"));
        File.WriteAllText(Path.Combine(_root, "App.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        File.WriteAllText(Path.Combine(_root, "Models", "Item.cs"), Item);
        File.WriteAllText(Path.Combine(_root, "Views", "Counter.arazor"), Counter);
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

    private static TextPosition On(string text, string name, int occurrence = 1) => SessionTests.Written(text, name)[occurrence - 1].Start;

    private ProjectSnapshot Project() => new(Full("App.csproj"), GeneratorTests.ReferencePaths(), [Full("Models/Item.cs")],
        [Full("Views/Counter.arazor")], new ProjectOptions("App", "latest", "enable", ["DEBUG", "TRACE"]));

    private async Task<SessionTests.Editor> Opened()
    {
        var editor = new SessionTests.Editor(_root, null, Project());
        editor.Open("Views/Host.arazor", Host);
        await editor.SettleAsync();
        Assert.Empty(editor.Last("Views/Host.arazor").Diagnostics);
        return editor;
    }

    private Task<RenameEdits?> Renamed(SessionTests.Editor editor, string name, string to, int occurrence = 1)
        => editor.RenameAsync("Views/Host.arazor", On(Host, name, occurrence), to);

    /// <summary>What a file is with a change made to it.</summary>
    private static string Applied(string text, FileChange change)
    {
        var document = Arazor.LanguageServer.DocumentText.Create(text);
        foreach (var edit in change.Edits.OrderByDescending(edit => document.OffsetAt(edit.Range?.Start ?? default)))
        {
            var at = document.OffsetAt(edit.Range?.Start ?? default);
            text = text.Remove(at, document.OffsetAt(edit.Range?.End ?? default) - at).Insert(at, edit.Text);
        }
        return text;
    }

    /// <summary>The change to a file of the project, by the end of its path; null where it is not changed.</summary>
    private static FileChange? Change(RenameEdits edits, string file)
        => edits.Files.SingleOrDefault(change => Paths.Comparison.Equals(change.Path, file) || change.Path.EndsWith(Path.DirectorySeparatorChar + file, Paths.Start));

    private string Full(string path) => Path.Combine(_root, path);

    private static string Reason(Func<Task<RenameEdits?>> renaming)
        => Assert.ThrowsAsync<RenameRefused>(renaming).Result!.Reason;

    // --- what is typed over ---

    [Fact]
    public async Task What_is_typed_over_is_the_name_and_what_is_shown_in_its_place()
    {
        using var editor = await Opened();

        var tag = await editor.PrepareRenameAsync("Views/Host.arazor", On(Host, "Counter", 3));
        Assert.Equal(SessionTests.Written(Host, "Counter")[2], tag!.Range);
        Assert.Equal("Counter", tag.Placeholder);

        // The closing tag too.
        Assert.Equal(SessionTests.Written(Host, "Counter")[1], (await editor.PrepareRenameAsync("Views/Host.arazor", On(Host, "Counter", 2)))!.Range);

        // The name of an attribute that is a callback is the whole attribute; what is typed is the property.
        var callback = await editor.PrepareRenameAsync("Views/Host.arazor", On(Host, "onTick"));
        Assert.Equal(SessionTests.Written(Host, "@onTick")[0], callback!.Range);
        Assert.Equal("OnTick", callback.Placeholder);

        // Nothing that names anything: nothing to type over.
        Assert.Null(await editor.PrepareRenameAsync("Views/Host.arazor", SessionTests.At(Host, "Text=\"a\"") with { Character = 6 }));
    }

    // --- what comes of it ---

    [Fact]
    public async Task A_member_is_written_anew_where_it_is_declared_and_wherever_it_is_written()
    {
        using var editor = await Opened();

        var edits = (await Renamed(editor, "Step", "Stage", 2))!;
        Assert.Empty(edits.Renamed);

        // The component's own file, which is not open: read from disk.
        var counter = Applied(Counter, Change(edits, "Views/Counter.arazor")!);
        Assert.Contains("[Param] public int Stage { get; set; }", counter, StringComparison.Ordinal);
        Assert.Contains("Stage = taps;", counter, StringComparison.Ordinal);
        // This file.
        var host = Applied(Host, Change(edits, "Views/Host.arazor")!);
        Assert.Equal("<Counter Stage=\"1\" @onTick=\"Tick\">", host.Split('\n')[3].Trim());
        Assert.Contains("<Counter Stage=\"2\" />", host, StringComparison.Ordinal);
        Assert.Contains("new Counter { Stage = 3 }", host, StringComparison.Ordinal);
        Assert.Equal(2, Change(edits, Full("Views/Counter.arazor"))!.Edits.Count);
        Assert.Equal(3, Change(edits, Full("Views/Host.arazor"))!.Edits.Count);
    }

    [Theory]
    [InlineData("OnTap")]
    [InlineData("onTap")]
    public async Task The_name_of_a_callback_is_written_anew_as_the_property_and_the_attribute_of_it(string typed)
    {
        using var editor = await Opened();

        var edits = (await Renamed(editor, "onTick", typed))!;
        Assert.Contains("[Param] public Action? OnTap { get; set; }", Applied(Counter, Change(edits, Full("Views/Counter.arazor"))!), StringComparison.Ordinal);
        Assert.Contains("<Counter Step=\"1\" @onTap=\"Tick\">", Applied(Host, Change(edits, Full("Views/Host.arazor"))!), StringComparison.Ordinal);
        Assert.Equal(2, edits.Files.Sum(change => change.Edits.Count));
    }

    [Theory]
    [InlineData("OnTap")]
    [InlineData("onTap")]
    public async Task A_callback_is_renamed_as_one_where_the_cursor_is_on_its_name(string typed)
    {
        using var editor = await Opened();
        editor.Open("Views/Counter.arazor", Counter);
        await editor.SettleAsync();

        // On its declaration, in @code: there it is a property like any other, and the attribute of it is still made
        // as "@on" and the event's name.
        var edits = (await editor.RenameAsync("Views/Counter.arazor", On(Counter, "OnTick"), typed))!;
        Assert.Contains("[Param] public Action? OnTap { get; set; }", Applied(Counter, Change(edits, Full("Views/Counter.arazor"))!), StringComparison.Ordinal);
        Assert.Contains("<Counter Step=\"1\" @onTap=\"Tick\">", Applied(Host, Change(edits, Full("Views/Host.arazor"))!), StringComparison.Ordinal);
        Assert.DoesNotContain("@onOn", string.Join(" ", edits.Files.SelectMany(change => change.Edits.Select(edit => edit.Text))), StringComparison.Ordinal);
    }

    [Fact]
    public async Task What_is_typed_is_the_property_s_name_whatever_the_old_one_was()
    {
        using var editor = await Opened();

        // Typed "Tap" for "OnTick": the property is "Tap" then, and the attribute is made from that.
        var edits = (await Renamed(editor, "onTick", "Tap"))!;
        Assert.Contains("[Param] public Action? Tap { get; set; }", Applied(Counter, Change(edits, Full("Views/Counter.arazor"))!), StringComparison.Ordinal);
        Assert.Contains("<Counter Step=\"1\" @onTap=\"Tick\">", Applied(Host, Change(edits, Full("Views/Host.arazor"))!), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_callback_that_is_named_without_On_stays_so()
    {
        using var editor = await Opened();
        // "Tick" first, then "OnTick", says the hover: a component that has a "Tick" property names its callback by it.
        editor.Open("Views/Counter.arazor", Clock);
        await editor.SettleAsync();

        var edits = (await Renamed(editor, "onTick", "onTap"))!;
        Assert.Contains("public Action? Tap { get; set; }", Applied(Clock, Change(edits, Full("Views/Counter.arazor"))!), StringComparison.Ordinal);
        Assert.Contains("@onTap=\"Tick\"", Applied(Host, Change(edits, Full("Views/Host.arazor"))!), StringComparison.Ordinal);
        Assert.DoesNotContain("OnTap", string.Join(" ", edits.Files.SelectMany(change => change.Edits.Select(edit => edit.Text))), StringComparison.Ordinal);
    }

    private const string Clock = "<TextBlock />\n\n@code {\n    [Param] public Action? Tick { get; set; }\n}\n";

    [Fact]
    public async Task The_item_of_a_foreach_is_written_anew_where_it_is_declared_and_in_its_loop()
    {
        using var editor = await Opened();

        var edits = (await Renamed(editor, "item", "row", 2))!;
        var change = Assert.Single(edits.Files);
        var host = Applied(Host, change);
        Assert.Contains("@foreach (var row in Items)", host, StringComparison.Ordinal);
        Assert.Contains("@key=\"row.Key\" Content=\"@row.Title\"", host, StringComparison.Ordinal);
        Assert.Equal(3, change.Edits.Count);
    }

    [Fact]
    public async Task What_a_binding_is_bound_to_is_written_anew_once()
    {
        using var editor = await Opened();

        var change = Assert.Single((await Renamed(editor, "note", "memo"))!.Files);
        var host = Applied(Host, change);
        Assert.Contains("<TextBox @bind-Text=\"memo\" />", host, StringComparison.Ordinal);
        Assert.Contains("private string memo = \"\";", host, StringComparison.Ordinal);
        Assert.Equal(2, change.Edits.Count);
    }

    [Fact]
    public async Task A_type_declared_in_C_sharp_is_written_anew_there_too()
    {
        using var editor = await Opened();

        var edits = (await Renamed(editor, "Item", "Todo"))!;
        Assert.Contains("public record Todo(string Key, string Title);", Applied(Item, Change(edits, Full("Models/Item.cs"))!), StringComparison.Ordinal);
        Assert.Contains("List<Todo> Items", Applied(Host, Change(edits, Full("Views/Host.arazor"))!), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_component_is_its_file()
    {
        using var editor = await Opened();
        editor.Open("Views/Counter.arazor", Counter);
        await editor.SettleAsync();

        var edits = (await Renamed(editor, "Counter", "Tally", 3))!;
        var renamed = Assert.Single(edits.Renamed);
        Assert.Equal(Full("Views/Counter.arazor"), renamed.From);
        Assert.Equal(Full("Views/Tally.arazor"), renamed.To);
        Assert.False(File.Exists(renamed.To));

        // Every tag of it, the closing one too, and what the C# says of it. Nothing in the component's own file: its class is named by its file.
        var change = Assert.Single(edits.Files);
        Assert.Equal(Full("Views/Host.arazor"), change.Path);
        Assert.Equal(5, change.Edits.Count);
        var tally = Applied(Host, change);
        Assert.Contains("<Tally Step=\"1\" @onTick=\"Tick\">", tally, StringComparison.Ordinal);
        Assert.Contains("</Tally>", tally, StringComparison.Ordinal);
        Assert.Contains("private Tally New() => new Tally { Step = 3 };", tally, StringComparison.Ordinal);

        // The editor renames the file from here: the document that was open under the old name is open under the new one.
        Assert.Equal(-1, editor.VersionOf("Views/Counter.arazor"));
        Assert.Equal(1, editor.VersionOf("Views/Tally.arazor"));
    }

    [Fact]
    public async Task Renaming_the_file_of_a_component_in_the_explorer_renames_its_tags()
    {
        using var editor = await Opened();

        var edits = (await editor.FileRenamedAsync("Views/Counter.arazor", "Views/Tally.arazor"))!;
        Assert.Empty(edits.Renamed);
        var change = Assert.Single(edits.Files);
        var tally = Applied(Host, change);
        Assert.Equal(5, change.Edits.Count);
        Assert.Contains("<Tally Step=\"1\" @onTick=\"Tick\">", tally, StringComparison.Ordinal);
        Assert.Contains("private Tally New() => new Tally { Step = 3 };", tally, StringComparison.Ordinal);

        // Moved and named the same, the class is the same: nothing to change but the file.
        Assert.Empty((await editor.FileRenamedAsync("Views/Counter.arazor", "Elsewhere/Counter.arazor"))!.Files);
    }

    [Fact]
    public async Task Renaming_the_file_of_a_component_again_after_its_tags_were_renamed_finds_it_again()
    {
        using var editor = await Opened();

        Assert.NotEmpty((await Renamed(editor, "Counter", "Tally", 3))!.Files);
        // The editor did not go through with renaming the file: it is still there, and the project says so again.
        var again = await editor.FileRenamedAsync("Views/Counter.arazor", "Views/Tally.arazor");
        Assert.NotNull(again);
        Assert.NotEmpty(again!.Files);
    }

    [Fact]
    public async Task Renaming_a_file_the_project_knows_does_not_have_it_looked_at_again_first()
    {
        // Renaming a file in the explorer is to be over in a moment: what was looked at is taken as it is, and only
        // the renaming itself is looked at (the file is the component's new name from then on).
        using var editor = await Opened();
        var looked = editor.Published("Views/Host.arazor");
        Assert.NotNull(await editor.FileRenamedAsync("Views/Counter.arazor", "Views/Tally.arazor"));
        await editor.SettleAsync();
        Assert.Equal(looked + 1, editor.Published("Views/Host.arazor"));
        Assert.Single(editor.Loader.Loads);
    }

    [Fact]
    public async Task A_file_made_after_the_project_was_loaded_is_known_for_having_the_project_loaded_again()
    {
        // Made in the explorer and renamed before it was ever opened: the project has it only once it is loaded again.
        using var editor = await Opened();
        File.WriteAllText(Full("Views/Fresh.arazor"), "<TextBlock Text=\"@Step\" />\n\n@code {\n    [Param] public int Step { get; set; }\n}\n");
        var loaded = editor.Loader.Projects[Full("App.csproj")];
        editor.Loader.Answer = _ => new ProjectLoadResult(new ProjectSnapshot(loaded.Path, loaded.References, loaded.Sources, [.. loaded.MarkupFiles, Full("Views/Fresh.arazor")], loaded.Options, loaded.Analyzers), null);
        Assert.NotNull(await editor.FileRenamedAsync("Views/Fresh.arazor", "Views/New.arazor"));
        Assert.Equal(2, editor.Loader.Loads.Count);
    }

    [Fact]
    public async Task Renaming_a_file_that_is_not_a_component_changes_nothing()
    {
        using var editor = await Opened();

        Assert.Null(await editor.FileRenamedAsync("Views/Counter.arazor", "Views/Counter.txt"));
    }

    // --- what is not to be renamed, and why ---

    [Fact]
    public async Task What_an_assembly_declares_is_not_renamed()
    {
        using var editor = await Opened();

        var reason = Reason(() => Renamed(editor, "StackPanel", "Panel"));
        Assert.Contains("Avalonia", reason, StringComparison.Ordinal);
        Assert.Contains("程序集", reason, StringComparison.Ordinal);
        // Said before a name is typed, too. And of a member of an assembly's type the same way.
        var early = await Assert.ThrowsAsync<RenameRefused>(() => editor.PrepareRenameAsync("Views/Host.arazor", On(Host, "StackPanel")));
        Assert.Equal(reason, early.Reason);
        Assert.Contains("“Text”", Reason(() => Renamed(editor, "Text", "Caption", 2)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_namespace_is_not_renamed()
    {
        using var editor = await Opened();

        Assert.Contains("命名空间", Reason(() => editor.RenameAsync("Views/Host.arazor", On(Host, "App.Models") with { Character = 11 }, "App.Things")), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("a-b", "不是合法的 C# 名字")]
    [InlineData("2fast", "不是合法的 C# 名字")]
    [InlineData("class", "关键字")]
    [InlineData("OnTick", "已经有一个叫")]
    public async Task A_name_that_cannot_be_a_member_s_of_the_component_is_refused(string to, string why)
    {
        using var editor = await Opened();

        Assert.Contains(why, Reason(() => Renamed(editor, "Step", to, 2)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_name_that_is_taken_where_the_new_one_would_go_is_refused()
    {
        using var editor = await Opened();

        // A type of the same name in the same namespace.
        Assert.Contains("同一层", Reason(() => Renamed(editor, "Counter", "Host", 3)), StringComparison.Ordinal);
        // A file of the name a component would be renamed to.
        File.WriteAllText(Full("Views/Tally.arazor"), "<TextBlock />\n");
        Assert.Contains("Tally.arazor", Reason(() => Renamed(editor, "Counter", "Tally", 3)), StringComparison.Ordinal);
        // The new name of a variable is a member's here.
        Assert.Contains("属性", Reason(() => Renamed(editor, "item", "Items", 2)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_variable_is_not_renamed_to_what_is_declared_inside_its_own_loop()
    {
        using var editor = await Opened();
        const string nested = """
            <StackPanel>
                @foreach (var item in Items)
                {
                    @foreach (var row in Items) { <TextBlock /> }
                    <TextBlock Text="@item.Key" />
                }
            </StackPanel>

            @code { public int[] Items { get; } = []; }
            """;
        editor.Replace("Views/Host.arazor", nested);
        await editor.SettleAsync();

        // "row" is declared inside the loop: the uses of "item" after it would be the uses of "row".
        Assert.Contains("范围里已经声明", Reason(() => editor.RenameAsync("Views/Host.arazor", On(nested, "item", 1), "row")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Nothing_is_renamed_while_the_C_sharp_does_not_read()
    {
        using var editor = await Opened();
        editor.Replace("Views/Host.arazor", Host.Replace("ticks++; }", "ticks++ }", StringComparison.Ordinal));
        await editor.SettleAsync();
        Assert.NotEmpty(editor.Last("Views/Host.arazor").Diagnostics);

        var reason = Reason(() => Renamed(editor, "Step", "Stage", 2));
        Assert.Contains("Host.arazor", reason, StringComparison.Ordinal);
        Assert.Contains("先修好", reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task What_names_nothing_is_not_renamed()
    {
        using var editor = await Opened();

        Assert.Null(await editor.RenameAsync("Views/Host.arazor", SessionTests.At(Host, "@key=") with { Character = 1 }, "x"));
    }

    // --- asked for while the project is being loaded ---

    [Fact]
    public async Task A_renaming_asked_for_while_the_project_is_being_loaded_waits_for_it()
    {
        // A project takes seconds to load, as one that asks MSBuild does, and F2 is pressed meanwhile — just after the
        // editor opened, say. A hover gives up waiting: it is not asked for. A renaming is, and waits for what it
        // needs to answer from.
        using var editor = new SessionTests.Editor(_root, null, Project());
        var loading = new ManualResetEventSlim();
        var loaded = new ManualResetEventSlim();
        editor.Loader.Answer = _ => { loading.Set(); loaded.Wait(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken); return new ProjectLoadResult(Project(), null); };
        try
        {
            editor.Open("Views/Host.arazor", Host);
            var asked = editor.PrepareRenameAsync("Views/Host.arazor", On(Host, "Step"));
            Assert.True(loading.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken), "the project is being loaded");

            var on = On(Host, "Step");
            Assert.Null(await editor.HoverAsync("Views/Host.arazor", on.Line, on.Character));
            Assert.False(asked.IsCompleted); // the hover has given up, and the project is not in yet

            loaded.Set();
            Assert.Equal("Step", (await asked)!.Placeholder);
        }
        finally
        {
            loaded.Set(); // the loop is let go of, for the editor to be done with
        }
    }

    [Fact]
    public async Task What_is_asked_for_is_answered_once_what_changed_under_it_has_been_looked_at_too()
    {
        // Something else changes while a renaming waits: it is answered once that has been looked at as well, and not
        // made to wait for the moment when it would have given up.
        using var editor = new SessionTests.Editor(_root, null, Project());
        var loading = new ManualResetEventSlim();
        var loaded = new ManualResetEventSlim();
        editor.Loader.Answer = _ => { loading.Set(); loaded.Wait(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken); return new ProjectLoadResult(Project(), null); };
        try
        {
            editor.Open("Views/Host.arazor", Host);
            var asked = editor.PrepareRenameAsync("Views/Host.arazor", On(Host, "Step"));
            Assert.True(loading.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken), "the project is being loaded");

            editor.Open("Views/Other.arazor", "<StackPanel />\n");
            loaded.Set();
            var answered = await Task.WhenAny(asked, Task.Delay(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
            Assert.Same(asked, answered);
            Assert.Equal("Step", (await asked)!.Placeholder);
        }
        finally
        {
            loaded.Set();
        }
    }

    [Fact]
    public async Task A_renaming_the_editor_gives_up_on_stops_waiting()
    {
        // The editor gives up on the question and tells the server so: it stops waiting for the project at once, and
        // not when it would have given up itself.
        using var editor = new SessionTests.Editor(_root, null, Project());
        var loading = new ManualResetEventSlim();
        var loaded = new ManualResetEventSlim();
        editor.Loader.Answer = _ => { loading.Set(); loaded.Wait(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken); return new ProjectLoadResult(Project(), null); };
        try
        {
            editor.Open("Views/Host.arazor", Host);
            using var givingUp = new CancellationTokenSource();
            var asked = editor.Session.PrepareRenameAsync(Full("Views/Host.arazor"), On(Host, "Step"), givingUp.Token);
            Assert.True(loading.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken), "the project is being loaded");
            givingUp.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => asked);
            Assert.False(loaded.IsSet);
        }
        finally
        {
            loaded.Set();
        }
    }
}
