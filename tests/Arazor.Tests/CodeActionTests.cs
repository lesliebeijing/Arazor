using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Arazor.LanguageServer;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// What the session offers next to what it underlines (<see cref="ArazorSession.CodeActionsAsync"/>) in a file of a
/// project: the fixes the compiler's diagnostics come with, for the range asked about.
/// </summary>
public sealed class CodeActionTests : IDisposable
{
    // A small project on disk, as in the session tests.
    private readonly string _root = Path.Combine(Path.GetTempPath(), "arazor-actions-" + Guid.NewGuid().ToString("N"), "App");

    public CodeActionTests()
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

    private string Full(string path) => Path.Combine(_root, path);

    [Fact]
    public async Task A_property_the_type_does_not_have_is_taken_away_by_the_nearest_one_it_does()
    {
        using var editor = new SessionTests.Editor(_root, null, SessionTests.Project(Full("App.csproj"), "Views/Page.arazor"));
        const string page = "<StackPanel>\n    <TextBlock Foregroud=\"Red\" Zzzzzzzzzz=\"x\" />\n    <TextBlock Width=\"1\" Width=\"2\" />\n</StackPanel>\n";
        editor.Open("Views/Page.arazor", page);
        await editor.SettleAsync();
        var path = Full("Views/Page.arazor");

        // The whole file: what the project's compiler says of the misspelt property (with the name it could be), and
        // what the parser says of the attribute written twice, in the order of the file.
        var actions = await editor.Session.CodeActionsAsync(path, new TextRange(new(0, 0), new(3, 0)), TestContext.Current.CancellationToken);
        Assert.Equal(["改成 Foreground", "删掉第二次写的 Width"], actions!.Select(action => action.Title));
        Assert.All(actions!, action => Assert.Equal("quickfix", action.Kind));
        var nearest = actions![0];
        Assert.Equal("ARZ0006", nearest.Diagnostic.Id);
        Assert.Equal(MessageKind.Error, nearest.Diagnostic.Severity);
        var edit = Assert.Single(nearest.Edits);
        Assert.Equal("Foreground", edit.Text);
        Assert.Equal(new TextRange(new(1, 15), new(1, 24)), edit.Range); // "Foregroud" on the second line
        Assert.Equal(page.Replace("Foregroud", "Foreground"), Apply(page, nearest));

        // Asked about the line of the other one only: that one alone.
        Assert.Equal(["删掉第二次写的 Width"], (await editor.Session.CodeActionsAsync(path, new TextRange(new(2, 0), new(2, 60)), TestContext.Current.CancellationToken))!.Select(action => action.Title));
        // Asked about a range where nothing is said: nothing. A name nothing is near: no guess is offered.
        Assert.Empty((await editor.Session.CodeActionsAsync(path, new TextRange(new(0, 0), new(0, 11)), TestContext.Current.CancellationToken))!);
        // A document that is not open: null.
        Assert.Null(await editor.Session.CodeActionsAsync(Full("Views/Other.arazor"), new TextRange(new(0, 0), new(3, 0)), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_type_the_CSharp_code_lacks_a_using_for_is_imported_by_a_code_action()
    {
        using var editor = new SessionTests.Editor(_root, null, SessionTests.Project(Full("App.csproj"), "Views/Page.arazor"));
        const string page = "<StackPanel />\n\n@code {\n    public StringBuilder Build() => new StringBuilder(\"x\");\n}\n";
        editor.Open("Views/Page.arazor", page);
        await editor.SettleAsync();
        var path = Full("Views/Page.arazor");

        // The compiler says the name is not found at its exact place; the project has a type of that name.
        var actions = await editor.Session.CodeActionsAsync(path, new TextRange(new(3, 0), new(4, 0)), TestContext.Current.CancellationToken);
        var import = Assert.Single(actions!, action => action.Title == "添加 @using System.Text");
        Assert.Equal("quickfix", import.Kind);
        Assert.Equal("CS0246", import.Diagnostic.Id);
        Assert.Equal(new TextRange(new(0, 0), new(0, 0)), Assert.Single(import.Edits).Range);
        var applied = Apply(page, import);
        Assert.StartsWith("@using System.Text" + Environment.NewLine, applied, StringComparison.Ordinal);

        editor.Replace("Views/Page.arazor", applied);
        await editor.SettleAsync();
        Assert.DoesNotContain(editor.Last("Views/Page.arazor").Diagnostics, diagnostic => diagnostic.Id == "CS0246");

        // A name of a type used in an expression is CS0103, and the same lookup finds its namespace.
        const string usingName = "<StackPanel />\n\n@code {\n    public object E() => Enumerable.Empty<int>();\n}\n";
        editor.Replace("Views/Page.arazor", usingName, 3);
        await editor.SettleAsync();
        var names = await editor.Session.CodeActionsAsync(path, new TextRange(new(3, 0), new(4, 0)), TestContext.Current.CancellationToken);
        Assert.Contains(names!, action => action.Title == "添加 @using System.Linq");
    }

    private static string Apply(string text, CodeAction action)
    {
        var document = DocumentText.Create(text);
        foreach (var edit in action.Edits.OrderByDescending(edit => edit.Range.Start.Line)) document = document.Apply(new TextChange(edit.Range, edit.Text), 0);
        return document.Text;
    }
}
