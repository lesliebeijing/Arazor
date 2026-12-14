using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Arazor.Generator;
using Arazor.LanguageServer;
using Arazor.LanguageServer.Projects;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Xunit;
// The compiler has a type of that name too, now that its search for references is referenced here.
using DocumentDiagnostic = Arazor.LanguageServer.DocumentDiagnostic;

namespace Arazor.Tests;

/// <summary>
/// What the C# compiler says of the C# the user wrote in a .arazor file: where it is underlined, as an error or as a
/// warning, with everything the build compiles there to check it against, and when nothing is said rather than
/// something wrong. The projects are made up here, as in the session tests; the loader that asks MSBuild has its own.
/// </summary>
public sealed class CSharpDiagnosticsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "arazor-csharp-" + Guid.NewGuid().ToString("N"), "App");

    public CSharpDiagnosticsTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Views"));
        File.WriteAllText(Full("App.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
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

    private static ProjectOptions Options(string langVersion = "latest") => new("App", langVersion, "enable", ["DEBUG", "TRACE"]);

    private ProjectSnapshot Project(params string[] markup) => Project(Options(), null, null, null, markup);

    private ProjectSnapshot Project(ProjectOptions options, string[]? analyzers, string[]? additionalFiles, string[]? editorConfigs, params string[] markup)
        => new(Full("App.csproj"), GeneratorTests.ReferencePaths(), [], markup.Select(Full).ToArray(), options, analyzers, additionalFiles, editorConfigs);

    private void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Full(path))!);
        File.WriteAllText(Full(path), text);
    }

    /// <summary>Asks about every .arazor file of the project, none of them open in an editor.</summary>
    private MarkupSnapshot Check(ProjectSnapshot project)
        => new SnapshotBuilder().Build(project, new Dictionary<string, string>(), TestContext.Current.CancellationToken, everything: true);

    private static DocumentDiagnostic[] CSharp(DocumentDiagnostics published)
        => [.. published.Diagnostics.Where(diagnostic => diagnostic.Id.StartsWith("CS", StringComparison.Ordinal))];

    /// <summary>The exact place of a piece of text, as the compiler's word is put.</summary>
    private static TextRange Where(string text, string piece, int occurrence = 1)
    {
        var offset = -1;
        for (var i = 0; i < occurrence; i++) offset = text.IndexOf(piece, offset + 1, StringComparison.Ordinal);
        Assert.True(offset >= 0, piece + " is not in the text");
        return DocumentText.Create(text).RangeOf(offset, piece.Length);
    }

    // --- where it is underlined ---

    public static TheoryData<string, string, string> Places => new()
    {
        // The file, what is underlined, what the compiler calls it.
        { "<TextBlock Text=\"@count\" />\n", "count", "CS0103" },
        { "<TextBox @bind-Text=\"name\" />\n", "name", "CS0103" },
        { "<TextBlock Text=\"@(string.Join(\",\", nope))\" />\n", "nope", "CS0103" },
        { "<TextBlock />\n\n@code {\n    private int Step = one;\n}\n", "one", "CS0103" },
        { "<StackPanel>\n    @if (ready) {\n        <TextBlock />\n    }\n</StackPanel>\n", "ready", "CS0103" },
        { "<StackPanel>\n    @foreach (var item in Rows) {\n        <TextBlock />\n    }\n</StackPanel>\n", "Rows", "CS0103" },
        // What a @switch is on, and what each of its cases is on.
        { "<StackPanel>\n    @switch (Tab) {\n        case 0:\n            <TextBlock />\n            break;\n    }\n</StackPanel>\n", "Tab", "CS0103" },
        { "<StackPanel>\n    @switch (tab) {\n        case nope:\n            <TextBlock />\n            break;\n    }\n</StackPanel>\n\n@code {\n    private int tab;\n}\n", "nope", "CS0103" },
        { "<TextBlock Text=\"@Step.Length\" />\n\n@code {\n    public int Step { get; set; }\n}\n", "Length", "CS1061" },
        { "<StackPanel>\n    @foreach (var item in Rows) {\n        <CheckBox @key=\"item.Nope\" Content=\"@item.Title\" />\n    }\n</StackPanel>\n\n@code {\n    public Row[] Rows { get; set; } = [];\n    public record Row(string Key, string Title);\n}\n", "Nope", "CS1061" },
    };

    [Theory]
    [MemberData(nameof(Places))]
    public async Task A_name_that_is_not_there_is_underlined_exactly_where_it_is_written(string text, string piece, string id)
    {
        using var editor = new SessionTests.Editor(_root, null, Project("Views/Page.arazor"));
        editor.Open("Views/Page.arazor", text);
        await editor.SettleAsync();

        var diagnostic = Assert.Single(CSharp(editor.Last("Views/Page.arazor")));
        Assert.Equal(id, diagnostic.Id);
        Assert.Equal(Where(text, piece), diagnostic.Range);
        Assert.Equal(MessageKind.Error, diagnostic.Severity);
    }

    [Fact]
    public async Task An_expression_of_the_wrong_type_is_underlined_at_the_thing_that_has_the_type()
    {
        const string text = "<CheckBox IsChecked=\"@Step\" />\n\n@code {\n    public int Step { get; set; }\n}\n";
        using var editor = new SessionTests.Editor(_root, null, Project("Views/Page.arazor"));
        editor.Open("Views/Page.arazor", text);
        await editor.SettleAsync();

        var diagnostic = Assert.Single(CSharp(editor.Last("Views/Page.arazor")));
        Assert.Equal("CS0029", diagnostic.Id);
        Assert.Equal(Where(text, "Step"), diagnostic.Range);
    }

    [Fact]
    public async Task That_an_event_handler_does_not_fit_is_said_of_the_handler_and_not_of_the_line_around_it()
    {
        // The compiler says it of the whole call; the call is made here, the handler is what the user wrote.
        const string text = "<Button @onClick=\"Enter\" />\n\n@code {\n    public void Enter(int x) { }\n}\n";
        using var editor = new SessionTests.Editor(_root, null, Project("Views/Page.arazor"));
        editor.Open("Views/Page.arazor", text);
        await editor.SettleAsync();

        var diagnostic = Assert.Single(CSharp(editor.Last("Views/Page.arazor")));
        Assert.Equal(Where(text, "Enter"), diagnostic.Range);
    }

    [Fact]
    public async Task An_error_inside_a_method_is_on_its_own_line()
    {
        const string text = "<TextBlock />\n\n@code {\n    private void Go() {\n        var x = 1;\n        System.Console.WriteLine(x.ToString(nope));\n    }\n\n    public void After() { }\n}\n";
        using var editor = new SessionTests.Editor(_root, null, Project("Views/Page.arazor"));
        editor.Open("Views/Page.arazor", text);
        await editor.SettleAsync();

        var diagnostic = Assert.Single(CSharp(editor.Last("Views/Page.arazor")));
        Assert.Equal("CS0103", diagnostic.Id);
        Assert.Equal(5, diagnostic.Range.Start.Line);
        Assert.Equal(Where(text, "nope"), diagnostic.Range);
    }

    [Fact]
    public async Task A_warning_is_a_warning()
    {
        // A member that is obsolete without a word: CS0612, which nothing in the generated code silences.
        const string text = "<TextBlock />\n\n@code {\n    [System.Obsolete] public void Old() { }\n    public void New() { Old(); }\n}\n";
        using var editor = new SessionTests.Editor(_root, null, Project("Views/Page.arazor"));
        editor.Open("Views/Page.arazor", text);
        await editor.SettleAsync();

        var diagnostic = Assert.Single(CSharp(editor.Last("Views/Page.arazor")));
        Assert.Equal("CS0612", diagnostic.Id);
        Assert.Equal(MessageKind.Warning, diagnostic.Severity);
        Assert.Equal(Where(text, "Old()", occurrence: 2), diagnostic.Range);
    }

    // --- with the switches the build passes the compiler ---

    // A local that is declared and never used: CS0168, which nothing in the generated code silences.
    private const string Warns = "<TextBlock />\n\n@code {\n    private void A() { int y; }\n}\n";

    [Fact]
    public void What_the_project_silences_is_not_said_and_what_it_raises_is_an_error()
    {
        Write("Views/Page.arazor", Warns);

        var said = Assert.Single(Check(Project("Views/Page.arazor")).CSharpOf(Full("Views/Page.arazor")));
        Assert.Equal("CS0168", said.Id);
        Assert.Equal(MessageKind.Warning, said.Kind);

        var silenced = Check(Project(Options() with { NoWarn = ["CS0168"] }, null, null, null, "Views/Page.arazor"));
        Assert.Empty(silenced.CSharpOf(Full("Views/Page.arazor")));

        var raised = Check(Project(Options() with { WarningsAsErrors = ["CS0168"] }, null, null, null, "Views/Page.arazor"));
        Assert.Equal(MessageKind.Error, Assert.Single(raised.CSharpOf(Full("Views/Page.arazor"))).Kind);
    }

    // --- together with what Arazor finds, and over time ---

    [Fact]
    public async Task What_Arazor_finds_and_what_the_compiler_finds_come_in_one_answer()
    {
        using var editor = new SessionTests.Editor(_root, null, Project("Views/Page.arazor"));
        editor.Open("Views/Page.arazor", "<ListBox NoSuch=\"1\" ItemsSource=\"@Rows\" />\n");
        await editor.SettleAsync();

        var diagnostics = editor.Last("Views/Page.arazor").Diagnostics;
        Assert.Equal(["ARZ0006", "CS0103"], diagnostics.Select(diagnostic => diagnostic.Id).Order(StringComparer.Ordinal));
        // Never the one without the other, which would blink.
        Assert.DoesNotContain(editor.PublishedAll.Where(published => published.Path == Full("Views/Page.arazor")),
            published => published.Diagnostics.Count == 1 && published.Diagnostics[0].Id == "CS0103");
    }

    [Fact]
    public async Task What_is_fixed_is_taken_back()
    {
        using var editor = new SessionTests.Editor(_root, null, Project("Views/Page.arazor"));
        editor.Open("Views/Page.arazor", "<TextBlock Text=\"@count\" />\n");
        await editor.SettleAsync();
        Assert.Equal("CS0103", Assert.Single(editor.Last("Views/Page.arazor").Diagnostics).Id);

        editor.Replace("Views/Page.arazor", "<TextBlock Text=\"@count\" />\n\n@code {\n    public string count = string.Empty;\n}\n");
        await editor.SettleAsync();

        Assert.Empty(editor.Last("Views/Page.arazor").Diagnostics);
    }

    [Fact]
    public async Task A_change_in_one_file_takes_back_what_the_compiler_said_of_another()
    {
        using var editor = new SessionTests.Editor(_root, null, Project("Views/Host.arazor", "Views/Counter.arazor"));
        editor.Open("Views/Counter.arazor", "<TextBlock />\n");
        editor.Open("Views/Host.arazor", "<TextBlock Tag=\"@Counter.DefaultStep\" />\n");
        await editor.SettleAsync();
        Assert.Equal("CS0117", Assert.Single(editor.Last("Views/Host.arazor").Diagnostics).Id);

        // The member is added where it belongs; the file that uses it did not change.
        editor.Replace("Views/Counter.arazor", "<TextBlock />\n\n@code {\n    public const int DefaultStep = 2;\n}\n");
        await editor.SettleAsync();

        Assert.Empty(editor.Last("Views/Host.arazor").Diagnostics);
    }

    // --- what is not said ---

    [Fact]
    public async Task When_code_does_not_read_as_C_Sharp_only_what_is_in_code_is_said()
    {
        // The members of @code were not emitted, so the template speaks of what is not there: that is not the file.
        const string text = "<StackPanel>\n    <TextBlock Text=\"@nosuch\" />\n</StackPanel>\n\n@code {\n    void Foo() { int x = ; }\n}\n";
        using var editor = new SessionTests.Editor(_root, null, Project("Views/Page.arazor"));
        editor.Open("Views/Page.arazor", text);
        await editor.SettleAsync();

        var code = Where(text, "void Foo() { int x = ; }");
        var diagnostics = CSharp(editor.Last("Views/Page.arazor"));
        Assert.NotEmpty(diagnostics);
        Assert.All(diagnostics, diagnostic => Assert.Equal(Where(text, ";"), diagnostic.Range));
        Assert.InRange(Assert.Single(diagnostics).Range.Start.Line, code.Start.Line, code.End.Line);
    }

    [Fact]
    public async Task What_is_about_the_translation_and_not_about_the_file_is_not_said()
    {
        // "Counter" is no component of the project: Arazor says so. The compiler says the same of the tag that
        // was made from it, in the wrapping code.
        using var editor = new SessionTests.Editor(_root, null, Project("Views/Page.arazor"));
        editor.Open("Views/Page.arazor", "<Counter Step=\"@Step\" />\n\n@code {\n    public string Step { get; set; } = \"\";\n}\n");
        await editor.SettleAsync();

        Assert.Equal("ARZ0005", Assert.Single(editor.Last("Views/Page.arazor").Diagnostics).Id);
    }

    [Fact]
    public void Only_the_open_documents_are_asked_about_unless_everything_is_asked_for()
    {
        Write("Views/A.arazor", "<TextBlock Text=\"@nope\" />\n");
        Write("Views/B.arazor", "<TextBlock Text=\"@nope\" />\n");
        var project = Project("Views/A.arazor", "Views/B.arazor");
        var open = new Dictionary<string, string>(Paths.Comparison) { [Full("Views/A.arazor")] = File.ReadAllText(Full("Views/A.arazor")) };

        var openOnly = new SnapshotBuilder().Build(project, open, TestContext.Current.CancellationToken);
        Assert.Equal([Full("Views/A.arazor")], openOnly.CSharp.Diagnostics.Keys.Order(StringComparer.Ordinal));
        Assert.Single(openOnly.CSharpOf(Full("Views/A.arazor")));

        Assert.Equal(2, Check(project).CSharp.Diagnostics.Count);
    }

    [Fact]
    public async Task When_the_project_is_in_a_C_Sharp_this_compiler_does_not_know_nothing_is_said_and_why_is()
    {
        using var editor = new SessionTests.Editor(_root, null, Project(Options("15.0"), null, null, null, "Views/Page.arazor"));
        editor.Open("Views/Page.arazor", "<ListBox NoSuch=\"1\" ItemsSource=\"@Rows\" />\n");
        await editor.SettleAsync();

        // What Arazor finds does not depend on the language version, and is found all the same.
        Assert.Equal("ARZ0006", Assert.Single(editor.Last("Views/Page.arazor").Diagnostics).Id);
        var message = Assert.Single(editor.Messages, message => message.Text.Contains("比语言服务的编译器认识的更新", StringComparison.Ordinal));
        Assert.Equal(MessageKind.Warning, message.Kind);
    }

    // --- the other source generators of the project ---

    /// <summary>A source generator as a package brings one: an assembly, with Roslyn to run on. Compiled here, from its C#.</summary>
    internal static string Generator(string directory, string name, string source)
    {
        // The assembly has an identity of its own. Two test classes run at once may each ask for a "Maker":
        // whatever they contain, the runtime loads only one assembly of that name, and both asking for theirs
        // at the same time makes the second fail. The file keeps the name so that what is about it still reads
        // as it did.
        var assemblyName = name + "." + Guid.NewGuid().ToString("N");
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(file => MetadataReference.CreateFromFile(file));
        var compilation = CSharpCompilation.Create(assemblyName, [CSharpSyntaxTree.ParseText(source)], references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var output = File.Create(Path.Combine(directory, name + ".dll"));
        var made = compilation.Emit(output);
        Assert.True(made.Success, string.Join(Environment.NewLine, made.Diagnostics));
        return Path.Combine(directory, name + ".dll");
    }

    /// <summary>One that makes a class, as the simplest package generator does.</summary>
    internal const string Maker = """
        using Microsoft.CodeAnalysis;

        [Generator]
        public class Maker : ISourceGenerator
        {
            public void Initialize(GeneratorInitializationContext context) { }

            public void Execute(GeneratorExecutionContext context)
                => context.AddSource("Made.g.cs", "namespace App { public static class MadeByGenerator { public static int Made => 1; } }");
        }
        """;

    [Fact]
    public void What_another_source_generator_makes_is_there_for_the_C_sharp_of_a_file_to_be_checked_against()
    {
        Write("Views/Page.arazor", "<TextBlock Tag=\"@MadeByGenerator.Made\" />\n");
        var generator = Generator(_root, "Maker", Maker);

        var project = Project(Options(), [generator], null, null, "Views/Page.arazor");
        Assert.Null(Check(project).CSharp.NotAsked);
        Assert.Empty(Check(project).CSharpOf(Full("Views/Page.arazor")));

        // Without it, the member is missing, as it would be in a build without it.
        Assert.Equal("CS0103", Assert.Single(Check(Project("Views/Page.arazor")).CSharpOf(Full("Views/Page.arazor"))).Id);
    }

    private const string Reader = """
        using System.Linq;
        using Microsoft.CodeAnalysis;

        [Generator]
        public class Reader : IIncrementalGenerator
        {
            public void Initialize(IncrementalGeneratorInitializationContext context)
            {
                var settings = context.AnalyzerConfigOptionsProvider.Select((options, _) =>
                    options.GlobalOptions.TryGetValue("build_property.RootNamespace", out var value) ? value : "");
                var options = context.AnalyzerConfigOptionsProvider.Select((provider, _) => provider);
                var files = context.AdditionalTextsProvider.Combine(options).Select((pair, _) => (pair.Left, Options: pair.Right.GetOptions(pair.Left)));
                context.RegisterSourceOutput(settings.Combine(files.Collect()), (production, state) =>
                {
                    var (rootNamespace, additional) = state;
                    // A class, only when the build told it everything, each by the way the build tells it.
                    var told = additional.Any(file => file.Left.GetText()?.ToString() == "expected" &&
                                                     file.Options.TryGetValue("build_metadata.Test.Value", out var value) && value == "yes");
                    if (told && rootNamespace == "App")
                        production.AddSource("Read.g.cs", "namespace App { public static class ReadByGenerator { public static int Value => 1; } }");
                });
            }
        }
        """;

    [Fact]
    public void A_source_generator_is_given_the_additional_files_and_what_the_configuration_files_say()
    {
        Write("Views/Page.arazor", "<TextBlock Tag=\"@ReadByGenerator.Value\" />\n");
        Write("Views/thing.txt", "expected");
        var configuration = Full("Views/obj/App.GeneratedMSBuildEditorConfig.editorconfig");
        Write("Views/obj/App.GeneratedMSBuildEditorConfig.editorconfig",
            "is_global = true\nbuild_property.RootNamespace = App\n\n[*.txt]\nbuild_metadata.Test.Value = no\n\n[*thing.txt]\nbuild_metadata.Test.Value = yes\n");
        var generator = Generator(_root, "Reader", Reader);

        string[] Said(string[]? additionalFiles, string[]? editorConfigs)
            => [.. Check(Project(Options(), [generator], additionalFiles, editorConfigs, "Views/Page.arazor")).CSharpOf(Full("Views/Page.arazor")).Select(diagnostic => diagnostic.Id)];

        Assert.Empty(Said([Full("Views/thing.txt")], [configuration]));
        // Without the configuration files there is nothing, without the additional file there is nothing.
        Assert.Equal(["CS0103"], Said(null, null));
        Assert.Equal(["CS0103"], Said([Full("Views/thing.txt")], null));
        Assert.Equal(["CS0103"], Said(null, [configuration]));
    }

    [Fact]
    public async Task When_a_generator_of_the_project_cannot_be_loaded_nothing_is_said_of_the_C_sharp_and_why_is_said_once()
    {
        Write("Broken.Generator.dll", "This is not an assembly.");
        using var editor = new SessionTests.Editor(_root, null, Project(Options(), [Full("Broken.Generator.dll")], null, null, "Views/Page.arazor"));
        editor.Open("Views/Page.arazor", "<ListBox NoSuch=\"1\" ItemsSource=\"@Rows\" />\n");
        await editor.SettleAsync();

        // What Arazor finds does not depend on the generators; what the compiler finds does.
        Assert.Equal("ARZ0006", Assert.Single(editor.Last("Views/Page.arazor").Diagnostics).Id);
        Assert.Contains("没能在语言服务里加载", Assert.Single(editor.Messages).Text, StringComparison.Ordinal);

        // Looked at again: the same reason is not told again.
        editor.Replace("Views/Page.arazor", "<ListBox NoSuch=\"2\" ItemsSource=\"@Rows2\" />\n", 3);
        await editor.SettleAsync();
        Assert.Single(editor.Messages);
    }

    [Fact]
    public async Task When_a_generator_fails_while_it_runs_nothing_is_said_and_it_is_named()
    {
        var generator = Generator(_root, "Thrower", """
            using System;
            using Microsoft.CodeAnalysis;

            [Generator]
            public class Thrower : ISourceGenerator
            {
                public void Initialize(GeneratorInitializationContext context) { }

                public void Execute(GeneratorExecutionContext context) => throw new InvalidOperationException("it broke");
            }
            """);
        using var editor = new SessionTests.Editor(_root, null, Project(Options(), [generator], null, null, "Views/Page.arazor"));
        editor.Open("Views/Page.arazor", "<ListBox NoSuch=\"1\" ItemsSource=\"@Rows\" />\n");
        await editor.SettleAsync();

        Assert.Equal("ARZ0006", Assert.Single(editor.Last("Views/Page.arazor").Diagnostics).Id);
        var message = Assert.Single(editor.Messages);
        Assert.Contains("运行出错（CS8785）", message.Text, StringComparison.Ordinal);
        Assert.Contains("Thrower", message.Text, StringComparison.Ordinal);
    }

    // --- the map from the generated text to the file ---

    private static readonly ArzFragment[] Map = [new(10, 5, 100), new(20, 3, 200)];

    [Fact]
    public void What_the_map_says_of_a_span_of_the_generated_text()
    {
        // Inside a piece; from the wrapping code into it; up to its first character only.
        Assert.Equal((102, 2), SourceMap.Translate(new TextSpan(12, 2), Map));
        Assert.Equal((100, 4), SourceMap.Translate(new TextSpan(8, 6), Map));
        Assert.Equal((100, 1), SourceMap.Translate(new TextSpan(0, 11), Map));
        // In the wrapping code only: nothing.
        Assert.Null(SourceMap.Translate(new TextSpan(0, 10), Map));
        Assert.Null(SourceMap.Translate(new TextSpan(15, 5), Map));
        // A character that is missing: where it was looked for, or the last of the piece that ends there.
        Assert.Equal((103, 1), SourceMap.Translate(new TextSpan(13, 0), Map));
        Assert.Equal((104, 1), SourceMap.Translate(new TextSpan(15, 0), Map));
        Assert.Equal((200, 1), SourceMap.Translate(new TextSpan(20, 0), Map));
        Assert.Null(SourceMap.Translate(new TextSpan(17, 0), Map));
    }

    // --- what the configuration files say ---

    private static string? Get(AnalyzerConfigOptions options, string key) => options.TryGetValue(key, out var value) ? value : null;

    [Fact]
    public void A_configuration_file_is_read_as_the_compiler_reads_it_for_generators()
    {
        var configuration = Full("Views/obj/App.GeneratedMSBuildEditorConfig.editorconfig");
        // A section by its full path, as the SDK writes them (the path is put in for the test's folder).
        Write("Views/obj/App.GeneratedMSBuildEditorConfig.editorconfig", """
            # What MSBuild says, for everything.
            is_global = true
            build_property.RootNamespace = App # the namespace
            build_property.ProjectDir = /with spaces/a#not a comment

            [THE_FOLDER/Views/A.arazor]
            build_metadata.AdditionalFiles.SourceItemGroup = Arazor

            [B.arazor]
            build_metadata.Kind = relative

            [*.cs]
            dotnet_diagnostic.CA1000.severity = none

            [*.{axaml,arazor}]
            build_metadata.Group = markup

            [[!t]*.json]
            build_metadata.Not = yes

            [[ab]*.txt]
            build_metadata.Class = yes

            [**/Deep/*.xaml]
            build_metadata.Deep = yes
            """.Replace("THE_FOLDER", _root, StringComparison.Ordinal));
        // An .editorconfig of the project's own: what stands before its first section is for the editor, not for a generator.
        Write("Views/.editorconfig", "root = true\nindent_style = space\n\n[*.cs]\nmy_option = x\n");
        var project = new ProjectSnapshot(Full("App.csproj"), [], [], [], Options(), null, null, [configuration, Full("Views/.editorconfig")]);
        var configs = EditorConfigs.Of(project);
        AnalyzerConfigOptions For(string path) => configs.GetOptions(new FileText(Full(path)));

        Assert.Equal("App", Get(configs.GlobalOptions, "build_property.RootNamespace"));
        Assert.Equal("/with spaces/a", Get(configs.GlobalOptions, "build_property.ProjectDir"));
        Assert.Null(Get(configs.GlobalOptions, "root"));
        // As the compiler keeps it: what a file's section says does not have the global part in it.
        Assert.Null(Get(For("Views/A.arazor"), "build_property.RootNamespace"));
        Assert.Null(Get(configs.GlobalOptions, "build_metadata.AdditionalFiles.SourceItemGroup"));

        Assert.Equal("Arazor", Get(For("Views/A.arazor"), "build_metadata.AdditionalFiles.SourceItemGroup"));
        Assert.Equal("relative", Get(For("Views/B.arazor"), "build_metadata.Kind"));
        Assert.Equal("none", Get(For("Views/B.cs"), "dotnet_diagnostic.CA1000.severity"));
        Assert.Equal("x", Get(For("Views/B.cs"), "my_option"));
        Assert.Equal("markup", Get(For("Views/B.arazor"), "build_metadata.Group"));
        Assert.Null(Get(For("Views/B.arazor"), "dotnet_diagnostic.CA1000.severity"));
        // A character class, and one it leaves out.
        Assert.Equal("yes", Get(For("Views/other.json"), "build_metadata.Not"));
        Assert.Null(Get(For("Views/thing.json"), "build_metadata.Not"));
        Assert.Equal("yes", Get(For("Views/a.txt"), "build_metadata.Class"));
        Assert.Null(Get(For("Views/c.txt"), "build_metadata.Class"));
        // A pattern with a path is for paths below the folder of the file, as editorconfig has it.
        Assert.Equal("yes", Get(For("Views/obj/Deep/A.xaml"), "build_metadata.Deep"));
        Assert.Null(Get(For("Views/Deep/A.xaml"), "build_metadata.Deep"));
        Assert.Null(Get(For("A.arazor"), "build_metadata.Kind"));
    }
}
