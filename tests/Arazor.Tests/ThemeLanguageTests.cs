using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Arazor.Generator;
using Arazor.LanguageServer;
using Arazor.LanguageServer.Projects;
using Xunit;

namespace Arazor.Tests;

/// <summary>The language service's view of @theme design variables: completion, hover and where they are declared.</summary>
public sealed class ThemeLanguageTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "arazor-theme-language-" + Guid.NewGuid().ToString("N"), "App");

    private const string Styles = """
        @theme {
            Surface: #FFFFFF;
            Ink: #0F172A;
            Radius: 8;

            @dark {
                Surface: #0B1120;
                Ink: #F1F5F9;
                Radius: 12;
            }
        }

        @style {
            <Border Background="var(Surface)" BorderBrush="var(Ink)" CornerRadius="var(Radius)" />
        }
        """;

    public ThemeLanguageTests()
    {
        Directory.CreateDirectory(_root);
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

    private SessionTests.Editor Editor(params string[] markup) => new(_root, null, SessionTests.Project(Full("App.csproj"), markup));

    [Fact]
    public async Task A_rule_gets_every_design_variable_after_var_is_open()
    {
        using var editor = Editor("AppStyles.arazor");
        editor.Open("AppStyles.arazor", Styles);
        await editor.SettleAsync();
        Assert.Empty(editor.Last("AppStyles.arazor").Diagnostics);

        var at = SessionTests.At(Styles, "var(Surface)");
        var position = DocumentText.Create(Styles).PositionAt(DocumentText.Create(Styles).OffsetAt(at) + "var(S".Length);
        var items = await editor.CompleteAsync("AppStyles.arazor", position);

        var surface = Assert.Single(items!, item => item.Label == "var(Surface)");
        Assert.Equal(6, surface.Kind);
        Assert.Equal("@theme", surface.Detail);
        Assert.Equal("#FFFFFF / #0B1120", surface.Documentation);
        Assert.Equal("var(Surface)", surface.Text);
        var whole = SessionTests.At(Styles, "var(Surface)");
        Assert.Equal(new TextRange(whole, new TextPosition(whole.Line, whole.Character + "var(Surface)".Length)), surface.Range);

        // A space after the parenthesis is the syntax's, not part of the name: the list stays the same.
        var spaced = Styles.Replace("Background=\"var(Surface)\"", "Background=\"var( Surface)\"");
        editor.Replace("AppStyles.arazor", spaced, 2);
        await editor.SettleAsync();
        var spacedText = DocumentText.Create(spaced);
        var spacedStart = spacedText.OffsetAt(SessionTests.At(spaced, "var( Surface)"));
        var spacedItems = await editor.CompleteAsync("AppStyles.arazor", spacedText.PositionAt(spacedStart + "var( ".Length));
        Assert.Contains(spacedItems!, item => item.Label == "var(Surface)");
    }

    [Fact]
    public async Task A_design_variable_shows_its_light_and_dark_values_and_where_it_is_defined()
    {
        using var editor = Editor("AppStyles.arazor");
        editor.Open("AppStyles.arazor", Styles);
        await editor.SettleAsync();

        // On the name of a read in a rule, and on the name as the theme declares it.
        var read = SessionTests.At(Styles, "var(Surface)");
        var declaration = SessionTests.At(Styles, "Surface: #FFFFFF");
        foreach (var at in new[] { new TextPosition(read.Line, read.Character + 6), declaration })
        {
            var hover = await editor.HoverAsync("AppStyles.arazor", at.Line, at.Character);
            Assert.NotNull(hover);
            Assert.Contains("Surface", hover.Markdown, StringComparison.Ordinal);
            Assert.Contains("#FFFFFF", hover.Markdown, StringComparison.Ordinal);
            Assert.Contains("#0B1120", hover.Markdown, StringComparison.Ordinal);
            Assert.Contains("AppStyles.arazor", hover.Markdown, StringComparison.Ordinal);
        }

        // The two block names explain themselves too.
        var theme = SessionTests.At(Styles, "@theme");
        var dark = SessionTests.At(Styles, "@dark");
        var themeHover = await editor.HoverAsync("AppStyles.arazor", theme.Line, theme.Character + 2);
        var darkHover = await editor.HoverAsync("AppStyles.arazor", dark.Line, dark.Character + 2);
        Assert.Contains("@theme", themeHover!.Markdown, StringComparison.Ordinal);
        Assert.Contains("设计变量", themeHover.Markdown, StringComparison.Ordinal);
        Assert.Contains("@dark", darkHover!.Markdown, StringComparison.Ordinal);
        Assert.Contains("暗色", darkHover.Markdown, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("var(Surface)", "Surface: #FFFFFF", 7)]
    [InlineData("var(Ink)", "Ink: #0F172A", 3)]
    [InlineData("var(Radius)", "Radius: 8", 6)]
    public async Task A_read_goes_to_the_light_declaration_of_the_variable(string read, string declaration, int length)
    {
        using var editor = Editor("AppStyles.arazor");
        editor.Open("AppStyles.arazor", Styles);
        await editor.SettleAsync();

        var at = SessionTests.At(Styles, read);
        var places = await editor.DefinitionAsync("AppStyles.arazor", new TextPosition(at.Line, at.Character + "var(".Length));
        var place = Assert.Single(places!);
        Assert.Equal(Full("AppStyles.arazor"), place.Path);
        var declared = SessionTests.At(Styles, declaration);
        Assert.Equal(new TextRange(declared, new TextPosition(declared.Line, declared.Character + length)), place.Range);
    }
}
