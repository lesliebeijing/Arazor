using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Arazor.LanguageClient;
using Arazor.LanguageServer;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// The client that speaks to the language server from another process, with the real server: started as a child of the
/// test, spoken to over its pipes, on the repository's demo project (it needs dotnet, as a user would have it).
/// </summary>
public sealed class LanguageClientTests
{
    /// <summary>The folder of the solution: up from where the tests run until it is found.</summary>
    private static string Repo()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Arazor.slnx"))) return directory.FullName;
        }
        throw new FileNotFoundException("Arazor.slnx", AppContext.BaseDirectory);
    }

    // The server as it is next to the tests: the tests reference its project.
    private static string Server => Path.Combine(Path.GetDirectoryName(typeof(ArazorSession).Assembly.Location)!, "Arazor.LanguageServer.dll");

    private static LanguageServerStart Start() => new(Path.Combine(Repo(), "demo", "Arazor.Demo"), "dotnet", Server);

    // What is typed into a component that is open and not on disk: the server compiles what the editor has.
    private const string Typing = "<StackPanel>\n    <TextBlock Text=\"@Math.Max(count, 2)\" />\n</StackPanel>\n\n@code {\n    [State] private int count = 0;\n    private int Twice(int by) => by * 2;\n}\n";

    private static string TypingFile => Path.Combine(Repo(), "demo", "Arazor.Demo", "Components", "Typing.arazor");

    private static LspPosition In(string text, string piece, int into = 0)
    {
        var at = SessionTests.At(text, piece);
        return new LspPosition(at.Line, at.Character + into);
    }

    private static async Task Until(string what, Func<bool> done, CancellationToken cancellation)
    {
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(60);
        while (!done())
        {
            if (DateTime.UtcNow > until) throw new TimeoutException("Waited for " + what + ".");
            await Task.Delay(20, cancellation);
        }
    }

    /// <summary>Asks until the answer is what is waited for: the server answers "nothing" while a project is still loading.</summary>
    private static async Task Until<T>(string what, Func<Task<T?>> ask, Func<T?, bool> answered, CancellationToken cancellation) where T : class
    {
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(60);
        while (true)
        {
            var answer = await ask();
            if (answered(answer)) return;
            if (DateTime.UtcNow > until) throw new TimeoutException("Waited for " + what + ".");
            await Task.Delay(50, cancellation);
        }
    }

    [Fact]
    public async Task The_server_is_started_as_a_child_and_answered_in_plain_objects()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var client = await LanguageServerClient.StartAsync(Start(), cancellation);
        Assert.Equal(("arazor-language-server", true), (client.ServerName, client.IsRunning));

        // A document opened: what is wrong with it comes back, for its version. And what the server wants watched is
        // asked of the editor then, as patterns.
        // Said twice: what the parse finds at once, then what binding and the compiler find once the project is loaded.
        var publications = new List<(string? Path, int? Version, IReadOnlyList<LspDiagnostic> Diagnostics)>();
        client.DiagnosticsPublished += (uri, version, diagnostics) => { lock (publications) publications.Add((LanguageServerClient.FilePathFromUri(uri), version, diagnostics)); };
        await client.DidOpenAsync(TypingFile, Typing, 1, cancellation);
        await Until("the document to be looked at to the end", () => { lock (publications) return publications.Count >= 2; }, cancellation);
        Assert.All(publications, published => Assert.Equal((TypingFile, 1, 0), (published.Path, published.Version, published.Diagnostics.Count)));
        await Until("the patterns to watch", () => client.Watchers != null, cancellation);
        Assert.Contains("**/*.arazor", client.Watchers!);
        Assert.Contains("**/*.csproj", client.Watchers!);

        // Asked of the server, answered in plain objects: a hover, the ways of a call, the outline, where a name is written.
        // A hover on a tag needs the project loaded: asked again until it is (the server answers null until then).
        LspHover? hover = null;
        await Until("the hover on a tag", () => client.HoverAsync(TypingFile, In(Typing, "<TextBlock", 1), cancellation), answered => answered != null, cancellation);
        hover = await client.HoverAsync(TypingFile, In(Typing, "<TextBlock", 1), cancellation);
        Assert.NotNull(hover);
        Assert.Contains("class Avalonia.Controls.TextBlock", hover.Text, StringComparison.Ordinal);
        var name = In(Typing, "TextBlock");
        Assert.Equal(new LspRange(name, name with { Character = name.Character + 9 }), hover.Range);

        var help = await client.SignatureHelpAsync(TypingFile, In(Typing, "Max(count,", 10), cancellation);
        Assert.NotNull(help);
        var signature = Assert.Single(help.Signatures);
        Assert.Equal("int Math.Max(int val1, int val2)", signature.Label);
        Assert.Equal(["int val1", "int val2"], signature.Parameters.Select(parameter => parameter.Label));
        Assert.Equal((0, 1), (help.ActiveSignature, help.ActiveParameter));
        Assert.Null(await client.SignatureHelpAsync(TypingFile, In(Typing, "@Math.Max", 2), cancellation));

        var outline = await client.DocumentSymbolsAsync(TypingFile, cancellation);
        var page = Assert.Single(outline);
        Assert.Equal(("Typing", 5), (page.Name, page.Kind));
        Assert.Equal(["count", "Twice"], page.Children.Select(symbol => symbol.Name));
        Assert.Equal(("[State] int", 8), (page.Children[0].Detail, page.Children[0].Kind));
        Assert.Equal(In(Typing, "int count", 4), page.Children[0].SelectionRange.Start);

        var references = await client.ReferencesAsync(TypingFile, In(Typing, "Max(count,", 6), true, cancellation);
        // Where it is used in the markup first, then where it is declared: by where they are in the file.
        Assert.Equal([In(Typing, "Max(count,", 4), In(Typing, "int count", 4)], references.Select(place => place.Range.Start));
        Assert.All(references, place => Assert.Equal(TypingFile, place.FilePath));
        Assert.Single(await client.ReferencesAsync(TypingFile, In(Typing, "Max(count,", 6), false, cancellation));

        var renamed = await client.RenameAsync(TypingFile, In(Typing, "int count", 4), "total", cancellation);
        Assert.NotNull(renamed);
        Assert.Equal(2, renamed.TextChanges.Count);
        Assert.All(renamed.TextChanges, change => Assert.Equal(("Typing.arazor", "total"), (Path.GetFileName(change.FilePath), change.NewText)));
        Assert.Empty(renamed.RenamedFiles);
        var refused = await Assert.ThrowsAsync<LspRequestException>(() => client.RenameAsync(TypingFile, In(Typing, "@Math.Max", 2), "Max", cancellation));
        Assert.Contains("Math", refused.Message, StringComparison.Ordinal);

        // What is offered where the cursor is, after a change.
        const string typing = "<StackPanel>\n    <Lis";
        await client.DidChangeAsync(TypingFile, typing, 2, cancellation);
        var offered = await client.CompletionAsync(TypingFile, new LspPosition(1, 8), cancellation);
        var listBox = Assert.Single(offered, item => item.Label == "ListBox");
        Assert.Equal((2, "ListBox>$0</ListBox>"), (listBox.InsertTextFormat, listBox.TextEditNewText));
        Assert.Contains("class Avalonia.Controls.ListBox", listBox.Documentation, StringComparison.Ordinal);
        // What is typed filters the list: "C" brings the project's own component, said with the file it comes from.
        await client.DidChangeAsync(TypingFile, "<StackPanel>\n    <C", 3, cancellation);
        var counters = await client.CompletionAsync(TypingFile, new LspPosition(1, 6), cancellation);
        Assert.Contains(counters, item => item.Label == "Counter" && item.Detail == "Counter.arazor");

        // Stopped as the protocol says: the process is gone.
        var process = Process.GetProcessById(client.ProcessId);
        await client.DisposeAsync();
        Assert.True(process.WaitForExit(5000));
    }

    [Fact]
    public async Task When_the_server_goes_what_waits_for_it_is_answered_with_an_error_and_nothing_is_asked_after()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var client = await LanguageServerClient.StartAsync(Start(), cancellation);
        var exited = new TaskCompletionSource<LanguageServerClient>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.Exited += gone => exited.TrySetResult(gone);
        await client.DidOpenAsync(TypingFile, Typing, 1, cancellation);
        // A question on its way when the server dies.
        var waiting = client.HoverAsync(TypingFile, In(Typing, "<TextBlock", 1), cancellation);
        Process.GetProcessById(client.ProcessId).Kill(entireProcessTree: true);

        Assert.Same(client, await exited.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellation));
        var error = await Assert.ThrowsAsync<LspRequestException>(() => waiting);
        Assert.Contains("exited", error.Message, StringComparison.Ordinal);
        var after = await Assert.ThrowsAsync<LspRequestException>(() => client.HoverAsync(TypingFile, In(Typing, "<TextBlock", 1), cancellation));
        Assert.Contains("not running", after.Message, StringComparison.Ordinal);
        Assert.False(client.IsRunning);
        await client.DisposeAsync();
    }
}
