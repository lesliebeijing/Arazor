using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Arazor.Generator;
using Arazor.Tests.Fixtures.Generic;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// A component with type parameters (<c>@typeparam</c>): the file's class is generic, and where it is a tag the type has
/// an argument for each of them — written on the tag as an attribute named as the parameter (<c>TItem="TodoItem"</c>), or
/// told by what the element gives a parameter whose type is that parameter or holds it (<c>Value="@selected"</c>,
/// <c>Items="@todos"</c>). Where one cannot be told, or two places tell different ones, that is said at the tag.
/// </summary>
public sealed class GenericTests
{
    private sealed class Source(string path, string text) : AdditionalText
    {
        public override string Path { get; } = path;
        public override Microsoft.CodeAnalysis.Text.SourceText? GetText(System.Threading.CancellationToken cancellationToken = default) => Microsoft.CodeAnalysis.Text.SourceText.From(text);
    }

    // Types of the project's own, as a .cs file of it has them.
    private const string Types = """
        public class TodoItem { public string Title = "todo"; }
        public class Other { }
        public abstract class PageBase<T> : Arazor.Runtime.ArazorComponent { }
        """;

    private const string Picker = """
        @typeparam TItem

        <StackPanel>
            <TextBlock Text="@Mark(Value)" />
        </StackPanel>

        @code {
            [Param] public TItem? Value { get; set; }
            [Param] public System.Action<TItem?>? ValueChanged { get; set; }
            [Param] public System.Collections.Generic.IList<TItem>? Items { get; set; }
            [Param] public Template<TItem>? Row { get; set; }
            private string Mark(TItem? value) => value?.ToString() ?? "";
        }
        """;

    private const string Page = """
        <StackPanel>
            <Picker TItem="TodoItem" Value="@Selected" />
            <Picker Value="@Selected" />
            <Picker Items="@Todos" />
            <Picker @bind-Value="Selected" />
        </StackPanel>

        @code {
            [State] public TodoItem Selected = new();
            [State] public System.Collections.Generic.List<TodoItem> Todos = new();
            [State] public System.Collections.Generic.List<Other> Others = new();
            [State] public Other Other = new();
        }
        """;

    private static readonly string Uses = "<StackPanel>\n    {0}\n</StackPanel>\n\n" + Page.Substring(Page.IndexOf("@code", StringComparison.Ordinal));

    /// <summary>The generator on the files, in a compilation that has <see cref="Types"/> too.</summary>
    private static (string Generated, Diagnostic[] Diagnostics) Run(bool withReferences, string csharp, params (string Path, string Source)[] files)
    {
        var generator = new ArazorGenerator();
        var trees = new List<SyntaxTree> { CSharpSyntaxTree.ParseText("// anchor: gives the compilation parse options", GeneratorTests.ParseOptions, cancellationToken: TestContext.Current.CancellationToken) };
        if (csharp.Length > 0) trees.Add(CSharpSyntaxTree.ParseText(csharp, GeneratorTests.ParseOptions, cancellationToken: TestContext.Current.CancellationToken));
        var compilation = CSharpCompilation.Create("ArazorGenericTest", trees, withReferences ? GeneratorTests.References() : Array.Empty<MetadataReference>());
        var driver = CSharpGeneratorDriver.Create(new[] { generator.AsSourceGenerator() },
            additionalTexts: files.Select(file => new Source(file.Path, file.Source)).ToArray(), parseOptions: GeneratorTests.ParseOptions);
        var result = driver.RunGenerators(compilation, TestContext.Current.CancellationToken).GetRunResult();
        return (string.Concat(result.Results[0].GeneratedSources.Select(source => source.SourceText.ToString())), result.Diagnostics.ToArray());
    }

    private static Diagnostic[] Errors((string Generated, Diagnostic[] Diagnostics) run) => run.Diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();

    private static (string Id, int Line, int Column, string Message) Said(Diagnostic diagnostic)
    {
        var span = diagnostic.Location.GetLineSpan();
        return (diagnostic.Id, span.StartLinePosition.Line + 1, span.StartLinePosition.Character + 1, diagnostic.GetMessage().ToString());
    }

    /// <summary>The page with one use of the picker in it; what is said of the use.</summary>
    private static (string Generated, Diagnostic[] Diagnostics) Using(string use, string picker = Picker)
        => Run(true, Types, ("/src/Picker.arazor", picker), ("/src/Page.arazor", Uses.Replace("{0}", use, StringComparison.Ordinal)));

    /// <summary>What the C# compiler says of what the generator wrote for the files, compiled with <see cref="Types"/>.</summary>
    private static string[] ErrorsOfTheBuild(params (string Path, string Source)[] files)
    {
        var token = TestContext.Current.CancellationToken;
        var compilation = CSharpCompilation.Create("ArazorGenericBuild",
            new[] { CSharpSyntaxTree.ParseText("// anchor: gives the compilation parse options", GeneratorTests.ParseOptions, cancellationToken: token), CSharpSyntaxTree.ParseText(Types, GeneratorTests.ParseOptions, cancellationToken: token) },
            GeneratorTests.References());
        var driver = CSharpGeneratorDriver.Create(new[] { new ArazorGenerator().AsSourceGenerator() },
            additionalTexts: files.Select(file => new Source(file.Path, file.Source)).ToArray(), parseOptions: GeneratorTests.ParseOptions);
        var result = driver.RunGenerators(compilation, token).GetRunResult();
        return compilation.WithOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
            .AddSyntaxTrees(result.Results[0].GeneratedSources.Select(generated => generated.SyntaxTree)).GetDiagnostics(token)
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).Select(diagnostic => diagnostic.ToString()).ToArray();
    }

    private static void AssertCode(string pattern, string generated)
        => Assert.True(Regex.IsMatch(generated, pattern), "Expected /" + pattern + "/ in generated code:" + Environment.NewLine + generated);

    // --- the class, and the type of a tag of it ---

    [Fact]
    public void The_class_of_a_file_with_type_parameters_is_generic_and_a_tag_of_it_has_an_argument_for_each()
    {
        var run = Run(true, Types, ("/src/Picker.arazor", Picker), ("/src/Page.arazor", Page));
        Assert.Empty(run.Diagnostics);

        // The class, with its type parameter where it was written on the map.
        AssertCode(@"public partial class Picker\s*<\s*#line 1 ""/src/Picker\.arazor""\s*TItem\s*#line default\s*>\s*: global::Arazor\.Runtime\.ArazorComponent\s*\{", run.Generated);
        // What is given the tag as written is the type as written, on the map; what is told is the type as the binder names it.
        AssertCode(@"#line 2 ""/src/Page\.arazor""\s*var __c\d+ = __reuse<global::Arazor\.Components\.Picker<TodoItem>>\(\(\) => new global::Arazor\.Components\.Picker<TodoItem>\(\)\);", run.Generated);
        AssertCode(@"new global::Arazor\.Components\.Picker<global::TodoItem>\(\)", run.Generated);
        Assert.Equal(4, Regex.Matches(run.Generated, @"new global::Arazor\.Components\.Picker<").Count);
        // The attribute that gave the type is not set on the component: it is of the type, not of the instance.
        Assert.DoesNotContain(".TItem", run.Generated, StringComparison.Ordinal);

        // It is a program: the picker's members are of the type it was made with, and what the page gives is of that type.
        Assert.Empty(ErrorsOfTheBuild(("/src/Picker.arazor", Picker), ("/src/Page.arazor", Page)));
    }

    [Fact]
    public void Under_hot_reload_a_generic_component_is_no_new_type_and_keeps_its_version_so_that_a_change_to_it_asks_for_a_restart()
    {
        // What .NET's hot reload cannot do with a type that has type parameters: dotnet watch dies writing the update of one
        // that has the attribute, and patches one wrong after a few changes. So the attribute is left off, and the version
        // stays: a changed constant is what makes dotnet watch ask for the app to be restarted, once per change. What has
        // the component is a new type as any other, for the rest of the app goes on being reloaded.
        string Version(string part) => Regex.Match(part, @"private const string __arzVersion = ""([0-9A-F]{16})"";").Groups[1].Value;
        string[] Parts((string Generated, Diagnostic[] Diagnostics) run) => run.Generated.Split(["// <auto-generated>"], StringSplitOptions.None);

        var before = Run(true, Types, ("/src/Picker.arazor", Picker), ("/src/Page.arazor", Page));
        Assert.Empty(before.Diagnostics);
        var parts = Parts(before);
        Assert.Equal(3, parts.Length);
        AssertCode(@"\npublic partial class Picker<", parts[1]);
        Assert.DoesNotContain("CreateNewOnMetadataUpdate", parts[1], StringComparison.Ordinal);
        Assert.Matches(@"[0-9A-F]{16}", Version(parts[1]));
        AssertCode(@"CreateNewOnMetadataUpdate\]\s*public partial class Page :", parts[2]);

        // The picker changed: its version is another, and so is the page's, which has it in its markup.
        var after = Run(true, Types, ("/src/Picker.arazor", Picker.Replace("Text=\"@Mark(Value)\"", "Text=\"@Mark(Items?.Count)\"", StringComparison.Ordinal)),
            ("/src/Page.arazor", Page));
        Assert.Empty(after.Diagnostics);
        var changed = Parts(after);
        Assert.NotEqual(Version(parts[1]), Version(changed[1]));
        Assert.NotEqual(Version(parts[2]), Version(changed[2]));
    }

    [Theory]
    [InlineData("<Picker TItem=\"TodoItem\" Value=\"@Selected\" />", "TodoItem")]
    [InlineData("<Picker Value=\"@Selected\" />", "TodoItem")]
    [InlineData("<Picker Items=\"@Todos\" />", "TodoItem")]
    [InlineData("<Picker @bind-Value=\"Selected\" />", "TodoItem")]
    [InlineData("<Picker TItem=\"int\" Value=\"7\" />", "int")]
    public void What_a_tag_is_given_tells_the_type_arguments(string use, string told)
    {
        var run = Using(use);
        Assert.Empty(Errors(run));
        AssertCode(@"new global::Arazor\.Components\.Picker<(global::)?" + told + @">\(\)", run.Generated);
    }

    [Fact]
    public void A_generic_component_gives_its_own_type_parameter_on()
    {
        const string parent = "@typeparam T\n\n<StackPanel>\n    <Picker TItem=\"T\" Value=\"@Current\" />\n    <Picker Value=\"@Current\" />\n</StackPanel>\n\n@code {\n    [Param] public T Current { get; set; } = default!;\n}\n";
        var run = Run(true, Types, ("/src/Picker.arazor", Picker), ("/src/Parent.arazor", parent));
        Assert.Empty(run.Diagnostics);
        AssertCode(@"new global::Arazor\.Components\.Picker<T>\(\)", run.Generated);
        Assert.Equal(2, Regex.Matches(run.Generated, @"Picker<T>\(\)").Count);

        // A base with a type argument, as written.
        const string derived = "@typeparam T\n@inherits PageBase<T>\n\n<StackPanel />\n";
        var withBase = Run(true, Types, ("/src/Derived.arazor", derived));
        Assert.Empty(withBase.Diagnostics);
        AssertCode(@"public partial class Derived<\s*#line 1 ""/src/Derived\.arazor""\s*T\s*#line default\s*>\s*: \s*#line 2 ""/src/Derived\.arazor""\s*PageBase<T>\s*#line default\s*\{", withBase.Generated);
    }

    // --- what cannot be told ---

    [Fact]
    public void What_cannot_be_told_is_said_at_the_tag_and_nothing_of_the_element_is_made()
    {
        // Nothing tells it.
        var none = Using("<Picker />");
        var said = Said(Assert.Single(Errors(none)));
        Assert.Equal(("ARZ0018", 2, 5), (said.Id, said.Line, said.Column));
        Assert.Contains("TItem", said.Message, StringComparison.Ordinal);
        Assert.Contains("推不出来", said.Message, StringComparison.Ordinal);
        Assert.Contains("TItem=\"类型\"", said.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("new global::Arazor.Components.Picker", none.Generated, StringComparison.Ordinal);
        Assert.Contains("[Arazor] <Picker> is not a control.", none.Generated, StringComparison.Ordinal);

        // Two places tell two types.
        var two = Using("<Picker Value=\"@Selected\" Items=\"@Others\" />");
        said = Said(Assert.Single(Errors(two)));
        Assert.Equal("ARZ0018", said.Id);
        Assert.Contains("TodoItem", said.Message, StringComparison.Ordinal);
        Assert.Contains("Other", said.Message, StringComparison.Ordinal);
        Assert.Contains("Items 的值", said.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("new global::Arazor.Components.Picker", two.Generated, StringComparison.Ordinal);

        // What is told is not what is written.
        var apart = Using("<Picker TItem=\"TodoItem\" Value=\"@Other\" />");
        said = Said(Assert.Single(Errors(apart)));
        Assert.Equal("ARZ0018", said.Id);
        Assert.Contains("TItem=\"TodoItem\"", said.Message, StringComparison.Ordinal);

        // A literal is no second word: it reads as whatever type the others say.
        Assert.Empty(Errors(Using("<Picker TItem=\"int\" Value=\"7\" />")));
    }

    [Fact]
    public void What_is_written_wrong_on_the_tag_is_said_there()
    {
        // A type that is nowhere.
        var missing = Using("<Picker TItem=\"Nope\" />");
        var said = Said(Assert.Single(Errors(missing)));
        Assert.Equal(("ARZ0005", 2, 20), (said.Id, said.Line, said.Column));
        Assert.Contains("找不到类型 'Nope'", said.Message, StringComparison.Ordinal);

        // An expression where a type's name goes.
        var expression = Using("<Picker TItem=\"@Selected\" />");
        said = Said(Assert.Single(Errors(expression)));
        Assert.Equal(("ARZ0002", 2, 13), (said.Id, said.Line, said.Column));
        Assert.Contains("TodoItem", said.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_rule_of_a_style_block_cannot_select_a_component_with_type_parameters()
    {
        var run = Run(true, Types, ("/src/Picker.arazor", "@typeparam TItem\n\n<StackPanel />\n\n@style {\n    <Picker Background=\"Red\" />\n}\n"), ("/src/Page.arazor", "<StackPanel />\n"));
        var said = Said(Assert.Single(Errors(run)));
        Assert.Equal("ARZ0002", said.Id);
        Assert.Contains("泛型组件", said.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_where_clause_written_with_the_type_parameter_is_on_the_class()
    {
        const string constrained = "@typeparam T where T : class, new()\n\n<StackPanel />\n";
        var run = Run(true, Types, ("/src/Cell.arazor", constrained));
        Assert.Empty(run.Diagnostics);
        AssertCode(@"public partial class Cell\s*<[\s\S]*?T[\s\S]*?>\s*: global::Arazor\.Runtime\.ArazorComponent[\s\S]*?where T : class, new\(\)[\s\S]*?\{", run.Generated);
        Assert.Empty(ErrorsOfTheBuild(("/src/Cell.arazor", constrained)));

        // Several parameters and clauses on one line: each clause is kept as written.
        var several = Run(true, Types, ("/src/Cell.arazor", "@typeparam TKey, TValue where TKey : notnull where TValue : class\n\n<StackPanel />\n"));
        Assert.Empty(several.Diagnostics);
        AssertCode(@"where TKey : notnull", several.Generated);
        AssertCode(@"where TValue : class", several.Generated);
        Assert.Empty(ErrorsOfTheBuild(("/src/Cell.arazor", "@typeparam TKey, TValue where TKey : notnull where TValue : class\n\n<StackPanel />\n")));

        // A clause for a name @typeparam does not declare, one written twice, and an empty one are said.
        var unknown = Run(true, Types, ("/src/Cell.arazor", "@typeparam T where U : class\n\n<StackPanel />\n"));
        Assert.Contains("不是 @typeparam 里的类型参数", Assert.Single(Errors(unknown)).GetMessage().ToString(), StringComparison.Ordinal);
        var twice = Run(true, Types, ("/src/Cell.arazor", "@typeparam T where T : class where T : new()\n\n<StackPanel />\n"));
        Assert.Contains("约束写了两遍", Assert.Single(Errors(twice)).GetMessage().ToString(), StringComparison.Ordinal);
        var empty = Run(true, Types, ("/src/Cell.arazor", "@typeparam T where T :\n\n<StackPanel />\n"));
        Assert.Contains("约束要写成", Assert.Single(Errors(empty)).GetMessage().ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void The_directive_is_read_as_the_other_ones_are()
    {
        static (string Generated, Diagnostic[] Diagnostics) One(string directives) => Run(true, Types, ("/src/P.arazor", directives + "\n\n<StackPanel />\n"));

        var twice = One("@typeparam T\n@typeparam TItem, T");
        Assert.Equal(("ARZ0002", 2, 19, "类型参数 'T' 写了两遍"), Said(Assert.Single(Errors(twice))));
        var notAName = One("@typeparam T Item");
        Assert.Contains("不是 'T Item'", Said(Assert.Single(Errors(notAName))).Message, StringComparison.Ordinal);
        var empty = One("@typeparam T,");
        Assert.Equal(("ARZ0002", 1, 14, "@typeparam 里有一个空的名字（两个逗号之间，或者末尾多了一个逗号）"), Said(Assert.Single(Errors(empty))));
        var none = One("@typeparam \n");
        Assert.Equal(("ARZ0001", 1, 1, "@typeparam 后面缺少内容"), Said(Assert.Single(Errors(none))));

        // Several, on one line or on several, are the class's in the order written.
        var many = One("@typeparam T1, T2\n@typeparam T3");
        Assert.Empty(Errors(many));
        AssertCode(@"public partial class P<\s*#line 1 ""/src/P\.arazor""\s*T1\s*#line default\s*, \s*#line 1 ""/src/P\.arazor""\s*T2\s*#line default\s*, \s*#line 2 ""/src/P\.arazor""\s*T3\s*#line default\s*>\s*: global::Arazor\.Runtime\.ArazorComponent", many.Generated);

        // A store can have them; a style sheet's class is made as it is and has none.
        var store = Run(true, Types, ("/src/S.arazor", "@typeparam T\n\n@code {\n    [State] public T? Value { get; set; }\n}\n"));
        Assert.Empty(Errors(store));
        AssertCode(@"public partial class S<\s*#line 1 ""/src/S\.arazor""\s*T\s*#line default\s*>\s*: global::Arazor\.Runtime\.ArazorStore", store.Generated);
        var sheet = Run(true, Types, ("/src/A.arazor", "@typeparam T\n\n@style {\n    <Button Background=\"Red\" />\n}\n"));
        Assert.Contains("@typeparam 不能写在样式表里", Said(Assert.Single(Errors(sheet))).Message, StringComparison.Ordinal);
    }

    // --- end to end ---

    private static IEnumerable<Control> Descendants(Control root)
    {
        foreach (var child in root.GetVisualChildren().OfType<Control>())
        {
            yield return child;
            foreach (var below in Descendants(child)) yield return below;
        }
    }

    private static string[] Texts(Control root) => Descendants(root).OfType<TextBlock>().Select(text => text.Text ?? string.Empty).ToArray();

    [AvaloniaFact]
    public void A_generic_component_shows_what_it_is_given_of_the_type_it_is_made_with()
    {
        var cells = new Cells();
        var window = new Window { Width = 300, Height = 200, Content = cells };
        try
        {
            window.Show();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
            // The type written on the tag, told by what is given, and a literal read as the type says; a generic one giving its own on.
            Assert.Equal(["3", "three", "7", "three", "two"], Texts(cells));

            cells.Count = 4;
            cells.Caption = "four";
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
            Assert.Equal(["4", "four", "7", "four", "two"], Texts(cells));
        }
        finally
        {
            window.Close();
        }
    }
}
