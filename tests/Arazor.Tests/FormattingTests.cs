using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Arazor.LanguageServer;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// What "Format Document" comes to in a <c>.arazor</c> file (<see cref="ArazorSession.FormatAsync"/>): markup indented by
/// how deep it lies, the <c>@code</c> block laid out as C# is, and what is said never changed.
/// </summary>
public sealed class FormattingTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "arazor-format-" + Guid.NewGuid().ToString("N"), "App");
    private SessionTests.Editor? _editor;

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

    private string Full => Path.Combine(_root, "Views", "Page.arazor");

    /// <summary>The text with the changes of a formatting applied, from the end of the file so that no place moves.</summary>
    private const string Page = "Views/Page.arazor";

    private void Show(string text)
    {
        if (_editor == null)
        {
            _editor = new SessionTests.Editor(_root, new ArazorSessionOptions { Diagnostics = false });
            _editor.Open(Page, text);
        }
        else _editor.Replace(Page, text);
    }

    /// <summary>The text with a formatting's changes applied, from the end of the file so that no place moves.</summary>
    private async Task<string> Formatted(string text, int tabSize = 4, bool spaces = true, TextRange? range = null)
    {
        Show(text);
        await _editor!.SettleAsync();
        var changes = await _editor.Session.FormatAsync(Full, range, tabSize, spaces, TestContext.Current.CancellationToken);
        var document = DocumentText.Create(text);
        foreach (var change in changes!.OrderByDescending(change => change.Range!.Value.Start.Line)) document = document.Apply(change, 0);
        return document.Text;
    }

    private async Task ComesTo(string expected, string text)
    {
        var once = await Formatted(text);
        Assert.Equal(expected, once);
        // Formatted, it is as it should be: a second time changes nothing.
        Show(once);
        await _editor!.SettleAsync();
        Assert.Empty((await _editor.Session.FormatAsync(Full, null, 4, true, TestContext.Current.CancellationToken))!);
    }

    private async Task Stays(string text)
    {
        Show(text);
        await _editor!.SettleAsync();
        Assert.Empty((await _editor!.Session.FormatAsync(Full, null, 4, true, TestContext.Current.CancellationToken))!);
    }

    [Fact]
    public async Task Markup_lies_one_level_under_what_holds_it()
    {
        await ComesTo("""
            <StackPanel>
                <TextBlock Text="a" />
                <Border>
                    <TextBlock Text="b" />
                </Border>
                <Border>
                    <TextBlock Text="c"
                               FontSize="12" />
                    <Border>
                        <TextBlock Text="d" />
                    </Border>
                </Border>
            </StackPanel>

            """, """
            <StackPanel>
            <TextBlock Text="a" />
              <Border>
            <TextBlock Text="b" />
              </Border>
                    <Border>
                            <TextBlock Text="c"
                  FontSize="12" />
                 <Border>
                        <TextBlock Text="d" />
                    </Border>
                 </Border>
             </StackPanel>

            """);
    }

    [Fact]
    public async Task The_blocks_of_the_markup_close_under_what_they_open()
    {
        await ComesTo("""
            <StackPanel>
                @if (Count > 1) {
                    <TextBlock Text="many" />
                } else {
                    <TextBlock Text="few" />
                }
                @foreach (var item in Items) {
                    <Border>
                        <TextBlock Text="@item" />
                    </Border>
                }
                @switch (Tab) {
                    case "one":
                        <TextBlock Text="1" />
                        break;
                    case "two":
                        <Border>
                            <TextBlock Text="2" />
                        </Border>
                        break;
                    default:
                        <TextBlock Text="?" />
                        break;
                }
            </StackPanel>

            @style {
                <Border Classes="card">
                    <TextBlock Classes="title" />
                </Border>
            }

            """, """
            <StackPanel>
            @if (Count > 1) {
            <TextBlock Text="many" />
            } else {
            <TextBlock Text="few" />
                }
             @foreach (var item in Items) {
              <Border>
            <TextBlock Text="@item" />
              </Border>
             }
            @switch (Tab) {
            case "one":
            <TextBlock Text="1" />
            break;
            case "two":
              <Border>
             <TextBlock Text="2" />
              </Border>
            break;
            default:
             <TextBlock Text="?" />
             break;
            }
            </StackPanel>

            @style {
            <Border Classes="card">
            <TextBlock Classes="title" />
            </Border>
            }

            """);
    }

    [Fact]
    public async Task What_is_said_is_left_as_it_is()
    {
        // Prose keeps its own spacing; so do the lines inside a comment and inside an expression that goes on.
        const string page = "  @* What the page shows:\n     the greeting and the count\n        (two lines) *@\n" +
                            "<StackPanel>\n" +
                            "<TextBlock>\n" +
                            "      Hello\n" +
                            "         there\n" +
                            "</TextBlock>\n" +
                            "<TextBlock Text=\"@(\n" +
                            "        string.Join(\", \",\n" +
                            "            new[] { \"a\", \"b\" })\n" +
                            "      )\" />   \n" +
                            "</StackPanel>\n";
        var kept = page.Replace("  @* What", "@* What")        // the comment's first line is markup: at its depth (none)
                       .Replace("\n<TextBlock>\n", "\n    <TextBlock>\n")
                       .Replace("\n</TextBlock>\n", "\n    </TextBlock>\n")
                       .Replace("\n<TextBlock Text=\"@(\n", "\n    <TextBlock Text=\"@(\n")
                       .Replace("\n</StackPanel>\n", "\n</StackPanel>\n")
                       .Replace("\n      )\" />   \n", "\n      )\" />\n");
        await ComesTo(kept, page);

        // A comment of several lines, a "<" in an expression, a ">" in a string: none of it is a tag.
        await Stays("<StackPanel>\n    @* one\n       two *@\n    @if (a < b) {\n        <TextBlock Text=\"a > b\" />\n    }\n</StackPanel>\n");
    }

    [Fact]
    public async Task The_code_block_is_laid_out_as_C_sharp()
    {
        await ComesTo("""
            <StackPanel>
                <TextBlock Text="@Greeting" />
            </StackPanel>

            @code {
                [State] public int Count { get; set; } = 1;
                [Derived] public string Greeting => $"Hello {Count}!";

                private int Twice(int value)
                {
                    if (value < 0)
                    {
                        return 0;
                    }
                    return value * 2;
                }
            }

            """, """
            <StackPanel>
            <TextBlock Text="@Greeting" />
            </StackPanel>

            @code {
            [State]   public int Count{get;set;}=1;
            [Derived] public string Greeting=>$"Hello {Count}!";

            private int Twice(int value){
            if(value<0){
            return 0;
            }
            return value*2;
            }
            }

            """);
    }

    [Fact]
    public async Task What_the_editor_asks_for_is_followed()
    {
        const string page = "<StackPanel>\n<TextBlock Text=\"a\" />\n</StackPanel>\n";
        Assert.Equal("<StackPanel>\n  <TextBlock Text=\"a\" />\n</StackPanel>\n", await Formatted(page, tabSize: 2));
        Assert.Equal("<StackPanel>\n\t<TextBlock Text=\"a\" />\n</StackPanel>\n", await Formatted(page, spaces: false));

        // A range: the lines it touches, each as it would be in the whole; the rest of the file is not touched.
        Show("<StackPanel>\n<TextBlock Text=\"a\" />\n<TextBlock Text=\"b\" />\n</StackPanel>\n");
        await _editor!.SettleAsync();
        var changes = await _editor.Session.FormatAsync(Full, new TextRange(new TextPosition(1, 0), new TextPosition(1, 20)), 4, true, TestContext.Current.CancellationToken);
        var change = Assert.Single(changes!);
        Assert.Equal(new TextRange(new TextPosition(1, 0), new TextPosition(1, "<TextBlock Text=\"a\" />".Length)), change.Range);
        Assert.Equal("    <TextBlock Text=\"a\" />", change.Text);
    }

    [Fact]
    public async Task What_is_written_well_is_left_alone()
    {
        // Files of the repository written the way the samples are: attributes under a tag's first one, braces of their own
        // ("Allman"), branches of a switch that share a body, comments in HTML, prose and expressions in the text. Nothing
        // in them is as it should not be. (The @code blocks of the samples are another matter: Roslyn lays an attribute
        // of a method on a line of its own, where they are written in front of it.)
        var root = Repo();
        foreach (var relative in new[] { "ide/vscode/scripts/samples/control-flow.arazor", "ide/vscode/scripts/samples/transitions.arazor", "demo/Arazor.Demo/AppStyles.arazor" })
        {
            Show(await File.ReadAllTextAsync(Path.Combine(root, relative), TestContext.Current.CancellationToken));
            await _editor!.SettleAsync();
            Assert.Empty((await _editor.Session.FormatAsync(Full, null, 4, true, TestContext.Current.CancellationToken))!);
        }

        // The markup of a page of FlowDeck, up to its code: the same.
        var page = await File.ReadAllTextAsync(Path.Combine(root, "samples/FlowDeck/MainView.arazor"), TestContext.Current.CancellationToken);
        Show(page[..page.IndexOf("@code {", StringComparison.Ordinal)]);
        await _editor!.SettleAsync();
        Assert.Empty((await _editor.Session.FormatAsync(Full, null, 4, true, TestContext.Current.CancellationToken))!);
    }

    private static string Repo()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "Arazor.slnx"))) return directory.FullName;
        throw new FileNotFoundException("Arazor.slnx", AppContext.BaseDirectory);
    }

    [Fact]
    public async Task A_design_variable_is_indented_like_markup_and_the_file_s_own_line_endings_stay()
    {
        Assert.Equal("@theme {\r\n    Surface: #FFFFFF;\r\n\r\n    @dark {\r\n        Surface: #0B1120;\r\n    }\r\n}\r\n", await Formatted("@theme {\r\nSurface: #FFFFFF;\r\n\r\n@dark {\r\nSurface: #0B1120;\r\n}\r\n}\r\n"));
    }
}
