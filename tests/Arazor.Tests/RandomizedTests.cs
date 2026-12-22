using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Arazor.Generator;
using Arazor.LanguageServer;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// Files made at random from what the markup allows, each by its seed, so that whatever is found is had again: the
/// parser says nothing of them, the generator makes code the compiler takes, and formatting them changes nothing of
/// what is generated. And files made at random by breaking them: nothing of reading those throws, and whatever is
/// said of them is said of a place in the file.
/// </summary>
public sealed class RandomizedTests
{
    public static IEnumerable<object[]> Seeds => Enumerable.Range(1, 20).Select(seed => new object[] { seed });

    [Theory]
    [MemberData(nameof(Seeds))]
    public async Task Markup_made_at_random_is_read_generated_and_compiled(int seed)
    {
        var page = new MarkupMaker(seed).Page();
        var run = GeneratorTests.RunDriver(GeneratorTests.References(), ("/src/Pages/Random.arazor", page));
        var generated = Generated(run);
        var said = run.Result.Diagnostics.Where(diagnostic => diagnostic.Severity != DiagnosticSeverity.Hidden).Select(diagnostic => diagnostic.ToString()).ToArray();
        Assert.True(said.Length == 0, "Said of a file made from what the markup allows:" + Environment.NewLine + string.Join(Environment.NewLine, said)
                                       + Environment.NewLine + Environment.NewLine + page);
        var errors = ErrorsOf(run);
        Assert.True(errors.Length == 0, "The compiler, of what was made of a file made from what the markup allows:" + Environment.NewLine
                                         + string.Join(Environment.NewLine, errors) + Environment.NewLine + Environment.NewLine + page);

        // Formatted, it is as formatting it again says it should be, and what it generates is the same, line for line but
        // for the line numbers the generator maps back into the file.
        var document = DocumentText.Create(page);
        var edits = await Formatting.EditsAsync(document, ArzFile.Parse("/src/Pages/Random.arazor", page, null).Document, 4, true, TestContext.Current.CancellationToken);
        foreach (var edit in edits.OrderByDescending(edit => edit.From))
            document = document.Apply(new TextChange(new TextRange(new(edit.From, 0), document.PositionAt(document.LineEnd(edit.To))), edit.Text), 0);
        Assert.Empty(await Formatting.EditsAsync(document, ArzFile.Parse("/src/Pages/Random.arazor", document.Text, null).Document, 4, true, TestContext.Current.CancellationToken));
        var formatted = GeneratorTests.RunDriver(GeneratorTests.References(), ("/src/Pages/Random.arazor", document.Text));
        Assert.Equal(WithoutLines(generated), WithoutLines(Generated(formatted)));
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void What_is_broken_at_random_is_read_without_throwing_and_said_of_a_place_in_the_file(int seed)
    {
        var random = new Random(1000 + seed);
        var page = new MarkupMaker(seed).Page();
        for (var attempt = 0; attempt < 12; attempt++)
        {
            page = Break(random, page);
            var file = ArzFile.Parse("/src/Pages/Random.arazor", page, null);
            foreach (var diagnostic in file.Diagnostics)
            {
                Assert.InRange(diagnostic.Offset, 0, page.Length);
                Assert.True(diagnostic.Length >= 1, diagnostic.Length + " long: " + diagnostic.Message);
                if (diagnostic.HasFix)
                {
                    // What it says it changes, it changes in the file: each edit lies in it.
                    foreach (var fix in diagnostic.Fixes)
                        foreach (var edit in fix.Edits) Assert.InRange(edit.Offset + edit.Length, 0, page.Length);
                }
            }
            // The generator goes on from whatever was read, with the types of Avalonia bound or without them: it does not
            // throw, and has no need of its own last resort (ARZ0999, the step back to no types).
            foreach (var references in new[] { Array.Empty<MetadataReference>(), GeneratorTests.References() })
            {
                var run = GeneratorTests.RunDriver(references, ("/src/Pages/Random.arazor", page));
                Assert.False(run.Result.Diagnostics.Any(diagnostic => diagnostic.Id == "ARZ0999"), "ARZ0999 of:" + Environment.NewLine + page);
            }
        }
    }

    /// <summary>One of a few ways to break a file: a character gone, one put in, two swapped, a span gone, a span doubled.</summary>
    private static string Break(Random random, string text)
    {
        var at = random.Next(text.Length);
        switch (random.Next(5))
        {
            case 0: return text.Remove(at, 1);
            case 1: return text.Insert(at, "<>@{}\"'`/;:=".Substring(random.Next(12), 1));
            case 2 when at + 1 < text.Length: return text.Remove(at, 2).Insert(at, text[at + 1].ToString() + text[at]);
            case 3: return text.Remove(at, Math.Min(text.Length - at, random.Next(1, 12)));
            default: return text.Insert(at, text.Substring(at, Math.Min(text.Length - at, random.Next(1, 24))));
        }
    }

    private static string Generated((CSharpCompilation Compilation, GeneratorDriverRunResult Result) run)
        => string.Concat(run.Result.Results[0].GeneratedSources.Select(source => source.SourceText.ToString()));

    private static string WithoutLines(string generated)
        => string.Join("\n", generated.Split('\n').Where(line => !line.StartsWith("#line", StringComparison.Ordinal)).Select(line => line.TrimEnd('\r')));

    /// <summary>What the C# compiler says of the code the generator made of the file, as the build would see it.</summary>
    private static string[] ErrorsOf((CSharpCompilation Compilation, GeneratorDriverRunResult Result) run)
        => run.Compilation.WithOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
            .AddSyntaxTrees(run.Result.Results[0].GeneratedSources.Select(source => source.SyntaxTree)).GetDiagnostics(TestContext.Current.CancellationToken)
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).Select(diagnostic => diagnostic.ToString()).ToArray();
}

/// <summary>
/// A component made at random from what the markup allows — every tag, attribute, value, block and expression here is
/// one the build takes as written — with its indentation at random, so that a formatter has something to straighten.
/// </summary>
internal sealed class MarkupMaker
{
    private const string Code = """
        @code {
            [State] public int Count { get; set; } = 1;
            [State] public string Name { get; set; } = "n";
            [State] public bool Flag { get; set; }
            [State] public double Level { get; set; } = 2.5;
            [State] public ReactiveList<string> Items { get; } = new() { "x", "y" };

            public void Click() => Count++;
            public void Pick(string item) => Name = item;
        }
        """;

    private const string Style = """
        @style {
            <TextBlock Classes="title" FontWeight="Bold" />
            <Border Classes="a b" Background="#112233" CornerRadius="4" />
            <Button Classes="accent" Foreground="White" />
        }
        """;

    private static readonly string[] Containers = ["StackPanel", "Border", "Grid"];
    private static readonly string[] Leaves = ["TextBlock", "Button", "CheckBox", "TextBox", "Slider"];
    private static readonly string[] Margins = ["4", "8,4", "1,2,3,4"];
    private static readonly string[] Colors = ["#112233", "#FF000080", "Red", "Transparent"];
    // What the style block's rules select, by the type they select it on: a class is written on an element the rules select.
    private static readonly Dictionary<string, string> Classes = new(StringComparer.Ordinal) { ["TextBlock"] = "title", ["Border"] = "a b", ["Button"] = "accent" };

    private readonly Random _random;
    private readonly StringBuilder _text = new();

    public MarkupMaker(int seed) => _random = new Random(seed);

    private T Of<T>(params T[] items) => items[_random.Next(items.Length)];

    private bool Maybe(int percent) => _random.Next(100) < percent;

    /// <summary>Indentation at random: nothing, the right depth, or too much of it.</summary>
    private string Indent(int depth) => new(' ', Maybe(40) ? depth * 4 : _random.Next(depth * 8 + 1));

    public string Page()
    {
        Element(0, true);
        Line(0, "");
        Line(0, "");
        foreach (var line in Style.Split('\n')) Line(0, line.TrimEnd());
        Line(0, "");
        foreach (var line in Code.Split('\n')) Line(0, line.TrimEnd());
        return _text.ToString();
    }

    private void Line(int depth, string text)
    {
        if (_text.Length > 0) _text.Append('\n');
        _text.Append(Indent(depth)).Append(text);
    }

    private void Element(int depth, bool root)
    {
        var container = root || Maybe(45);
        var tag = container ? Of(Containers) : Of(Leaves);
        var attributes = Attributes(tag);
        var pad = attributes.Length > 0 && Maybe(30) ? "\n" + new string(' ', 4 + tag.Length + 1) : " ";
        var open = "<" + tag + pad + string.Join(Maybe(50) ? " " : "\n" + Indent(depth + 1), attributes);
        if (!container || depth >= 3 || Maybe(20))
        {
            Line(depth, open + (Maybe(50) ? " />" : "/>"));
            return;
        }
        Line(depth, open + (Maybe(30) ? ">" : " >"));
        // A Border holds one thing; a StackPanel or a Grid, as many as they like.
        var children = tag == "Border" ? 1 : _random.Next(1, 4);
        for (var i = 0; i < children; i++)
        {
            if (tag == "Border") Element(depth + 1, false);
            else Child(depth + 1);
        }
        Line(depth, "</" + tag + ">");
    }

    private void Child(int depth)
    {
        switch (_random.Next(10))
        {
            case < 6:
                Element(depth, false);
                break;
            case 6:
                Line(depth, Of("plain text @Count", "@Name", "@($\"x{Count} y{Level}\")", "text without a transition"));
                break;
            case 7:
                Line(depth, "@if (Count > " + _random.Next(3) + ") {");
                Element(depth + 1, false);
                if (Maybe(50))
                {
                    Line(depth, "} else {");
                    Element(depth + 1, false);
                }
                Line(depth, "}");
                break;
            default:
                Line(depth, "@foreach (var item in Items) {");
                Line(depth + 1, Maybe(50) ? "<TextBlock Text=\"@item\" @key=\"item\" />" : "<Button Content=\"@item\" @onClick=\"() => Pick(item)\" />");
                Line(depth, "}");
                break;
        }
    }

    private string[] Attributes(string tag)
    {
        var all = new List<string>();
        if (Maybe(60)) all.Add("Margin=\"" + Of(Margins) + "\"");
        if (Classes.TryGetValue(tag, out var classes) && Maybe(40)) all.Add("Classes=\"" + classes + "\"");
        switch (tag)
        {
            case "StackPanel":
                if (Maybe(50)) all.Add("Spacing=\"" + _random.Next(8) + "\"");
                if (Maybe(40)) all.Add("Orientation=\"" + Of("Horizontal", "Vertical") + "\"");
                break;
            case "Border":
                if (Maybe(60)) all.Add("Padding=\"" + Of("4", "8,4") + "\"");
                if (Maybe(50)) all.Add("Background=\"" + Of(Colors) + "\"");
                if (Maybe(50)) all.Add("BorderThickness=\"" + Of("1", "0,0,0,1") + "\"");
                if (Maybe(40)) all.Add("CornerRadius=\"" + Of("4", "8,4") + "\"");
                break;
            case "Grid":
                if (Maybe(50)) all.Add("ColumnDefinitions=\"" + Of("*,Auto", "2*,Auto") + "\"");
                if (Maybe(50)) all.Add("RowDefinitions=\"" + Of("Auto,*", "*,Auto,*") + "\"");
                break;
            case "TextBlock":
                all.Add("Text=\"" + Of("hello", "a b c", "@Count", "@($\"n={Count}\")", "@Name") + "\"");
                if (Maybe(50)) all.Add("FontSize=\"" + Of("12", "12.5") + "\"");
                if (Maybe(50)) all.Add("FontWeight=\"" + Of("Bold", "SemiBold", "Normal") + "\"");
                if (Maybe(40)) all.Add("Foreground=\"" + Of(Colors) + "\"");
                if (Maybe(40)) all.Add("TextWrapping=\"" + Of("Wrap", "NoWrap") + "\"");
                if (Maybe(30)) all.Add("Grid.Row=\"" + _random.Next(2) + "\"");
                break;
            case "Button":
                all.Add(Maybe(50) ? "Content=\"" + Of("go", "@Count") + "\"" : "");
                if (Maybe(70)) all.Add("@onClick=\"" + Of("Click", "() => Count++") + "\"");
                if (Maybe(40)) all.Add("IsEnabled=\"" + Of("True", "False", "@(Count > 0)") + "\"");
                if (Maybe(30)) all.Add("Padding=\"8,4\"");
                break;
            case "CheckBox":
                if (Maybe(70)) all.Add("Content=\"opt\"");
                if (Maybe(60)) all.Add("IsChecked=\"" + Of("True", "False", "@Flag") + "\"");
                break;
            case "TextBox":
                all.Add(Maybe(50) ? "@bind-Text=\"Name\"" : "Text=\"@Name\"");
                if (Maybe(50)) all.Add("PlaceholderText=\"type\"");
                if (Maybe(40)) all.Add("Width=\"" + Of("120", "Auto") + "\"");
                break;
            case "Slider":
                if (Maybe(50)) all.Add("Minimum=\"0\"");
                all.Add(Maybe(50) ? "Maximum=\"10\"" : "Maximum=\"@(Count + 10)\"");
                if (Maybe(60)) all.Add("Value=\"" + Of("3", "@Level") + "\"");
                if (Maybe(30)) all.Add("Width=\"120\"");
                break;
        }
        all.RemoveAll(string.IsNullOrEmpty);
        return all.ToArray();
    }
}
