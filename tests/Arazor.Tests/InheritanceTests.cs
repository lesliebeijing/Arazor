using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Arazor.Generator;
using Arazor.Runtime;
using Arazor.Tests.Fixtures;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// <c>@inherits</c> and <c>@implements</c>: what they name goes into the base list of the class the file is made into,
/// as the file has it and where it was written; and the types are asked what it is — a class that is a component's base
/// (a store's, of a store), and interfaces. Once Blazor-only directives, refused for a reason that was not theirs.
/// </summary>
public sealed class InheritanceTests
{
    private sealed class Source(string path, string text) : AdditionalText
    {
        public override string Path { get; } = path;
        public override Microsoft.CodeAnalysis.Text.SourceText? GetText(System.Threading.CancellationToken cancellationToken = default) => Microsoft.CodeAnalysis.Text.SourceText.From(text);
    }

    // Types of the project's own, as a .cs file of it has them.
    private const string Project = """
        public abstract class PageBase : Arazor.Runtime.ArazorComponent { public virtual string Greeting() => "from the base"; }
        public class Plain { }
        public interface ILabeled { string Label { get; } }
        public interface IReloadable { }
        public abstract class StoreBase : Arazor.Runtime.ArazorStore { }
        """;

    private const string View = "@inherits PageBase\n@implements ILabeled, IReloadable\n\n<TextBlock Text=\"hi\" />\n\n@code {\n    public string Label => \"page\";\n}\n";

    /// <summary>The generator on the files, in a compilation that has <see cref="Project"/> too.</summary>
    private static (string Generated, Diagnostic[] Diagnostics) Run(bool withReferences, string csharp, params (string Path, string Source)[] files)
    {
        var generator = new ArazorGenerator();
        var trees = new List<SyntaxTree> { CSharpSyntaxTree.ParseText("// anchor: gives the compilation parse options", GeneratorTests.ParseOptions, cancellationToken: TestContext.Current.CancellationToken) };
        if (csharp.Length > 0) trees.Add(CSharpSyntaxTree.ParseText(csharp, GeneratorTests.ParseOptions, cancellationToken: TestContext.Current.CancellationToken));
        var compilation = Microsoft.CodeAnalysis.CSharp.CSharpCompilation.Create("ArazorInheritanceTest", trees, withReferences ? GeneratorTests.References() : Array.Empty<MetadataReference>());
        var driver = Microsoft.CodeAnalysis.CSharp.CSharpGeneratorDriver.Create(new[] { generator.AsSourceGenerator() },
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

    [Fact]
    public void What_inherits_and_implements_name_is_the_base_list_of_the_class_as_it_was_written()
    {
        var run = Run(true, Project, ("/src/App/Page.arazor", View));
        Assert.Empty(run.Diagnostics);
        // Each name on a line of its own, pointed at where it was written, then back to the generated file.
        Assert.Equal(
            "public partial class Page : \n#line 1 \"/src/App/Page.arazor\"\nPageBase\n#line default\n,\n#line 2 \"/src/App/Page.arazor\"\nILabeled\n#line default\n,\n#line 2 \"/src/App/Page.arazor\"\nIReloadable\n#line default\n\n{\n",
            Regex.Match(run.Generated, @"public partial class Page : [\s\S]*?\{\n").Value);
        AssertCode(@"public string Label => ""page"";", run.Generated);

        // A store's base is a store's; a style sheet is sealed and takes interfaces, not a base.
        var store = Run(true, Project, ("/src/App/Counter.arazor", "@inherits StoreBase\n@code {\n    public int Count { get; set; }\n}\n"));
        var sheet = Run(true, Project, ("/src/App/AppStyles.arazor", "@implements IReloadable\n\n@style {\n    <Button Classes=\"primary\" Background=\"Red\" />\n}\n"));
        Assert.Empty(store.Diagnostics);
        Assert.Empty(sheet.Diagnostics);
        AssertCode(@"public partial class Counter : \s*#line 1 ""/src/App/Counter\.arazor""\s*StoreBase\s*#line default\s*\{", store.Generated);
        AssertCode(@"sealed class AppStyles : [\s\S]*?StyleSheet,\s*#line 1 ""/src/App/AppStyles\.arazor""\s*IReloadable\s*#line default\s*\{", sheet.Generated);
    }

    [Fact]
    public void What_they_name_is_asked_of_the_types()
    {
        // Not in scope: said at the name, as what is not found.
        var missing = Run(true, Project, ("/src/App/Page.arazor", "@inherits Nowhere\n@implements IGone\n<TextBlock />\n"));
        Assert.Equal([("ARZ0005", 1, 11, "@inherits Nowhere：找不到类型 'Nowhere'"), ("ARZ0005", 2, 13, "@implements IGone：找不到类型 'IGone'")],
            Errors(missing).Select(Said));

        // A class that is no component's base; an interface's place taken by a class.
        var plain = Run(true, Project, ("/src/App/Page.arazor", "@inherits Plain\n@implements PageBase\n<TextBlock />\n"));
        Assert.Equal([("ARZ0002", 1, 11, "@inherits Plain：'Plain' 不继承 ArazorComponent：组件的 @inherits 要一个继承它的类"),
                      ("ARZ0002", 2, 13, "@implements PageBase：'PageBase' 不是接口")],
            Errors(plain).Select(Said));

        // Another .arazor file's component: its generated half would fight with this one's.
        var other = Run(true, Project, ("/src/App/Base.arazor", "<Border />\n"), ("/src/App/Page.arazor", "@inherits Base\n<TextBlock />\n"));
        var said = Assert.Single(Errors(other).Select(Said));
        Assert.Equal(("ARZ0002", 1, 11), (said.Id, said.Line, said.Column));
        Assert.Contains("Base.arazor", said.Message, StringComparison.Ordinal);

        // A store's base is a store's; a style sheet has none to give.
        var store = Run(true, Project, ("/src/App/Counter.arazor", "@inherits PageBase\n@code {\n}\n"));
        var sheet = Run(true, Project, ("/src/App/AppStyles.arazor", "@inherits PageBase\n@style {\n    <Button Background=\"Red\" />\n}\n"));
        Assert.Equal("ARZ0002", Assert.Single(Errors(store).Select(Said)).Id);
        Assert.Contains("ArazorStore", Assert.Single(Errors(store).Select(Said)).Message, StringComparison.Ordinal);
        Assert.Equal(("ARZ0002", 1, 11, "@inherits PageBase：@inherits 不能写在样式表里：样式表的类是 StyleSheet"), Assert.Single(Errors(sheet).Select(Said)));
    }

    [Fact]
    public void Without_types_they_go_in_as_written_and_nothing_is_said()
    {
        var run = Run(false, Project, ("/src/App/Page.arazor", View));
        Assert.Empty(run.Diagnostics);
        AssertCode(@"public partial class Page : \s*(?:#line[^\n]*\n\s*)*PageBase\s*(?:#line[^\n]*\n\s*)*,\s*(?:#line[^\n]*\n\s*)*ILabeled\s*(?:#line[^\n]*\n\s*)*,\s*(?:#line[^\n]*\n\s*)*IReloadable\s*(?:#line[^\n]*\n\s*)*\{", run.Generated);
    }

    [Fact]
    public void The_directives_are_read_as_the_other_ones_are()
    {
        // What each names starts behind its keyword: said of where the name is, not where the "@" is.
        var twice = Run(true, Project, ("/src/App/Page.arazor", "@inherits PageBase\n@implements ILabeled\n@inherits PageBase\n<TextBlock />\n"));
        Assert.Equal(("ARZ0002", 3, 1, "一个 .arazor 文件只能有一个 @inherits"), Said(Assert.Single(Errors(twice))));
        var empty = Run(true, Project, ("/src/App/Page.arazor", "@implements ILabeled,, IReloadable\n<TextBlock />\n"));
        Assert.Equal(("ARZ0002", 1, 22, "@implements 里有一个空的名字（两个逗号之间，或末尾多了一个逗号）"), Said(Assert.Single(Errors(empty))));
        var none = Run(true, Project, ("/src/App/Page.arazor", "@inherits \n<TextBlock />\n"));
        Assert.Equal(("ARZ0001", 1, 1, "@inherits 后面缺少内容"), Said(Assert.Single(Errors(none))));
        // Said of the line only: the rest of the file is read as it is.
        AssertCode(@"public partial class Page : global::Arazor\.Runtime\.ArazorComponent\n\{\n", none.Generated);
        var noneEither = Run(true, Project, ("/src/App/Page.arazor", "@implements \n<TextBlock />\n"));
        Assert.Equal(("ARZ0001", 1, 1, "@implements 后面缺少内容"), Said(Assert.Single(Errors(noneEither))));

        // The directives that are Blazor's alone, for what they need, still are: with the reason that is theirs.
        var page = Run(true, Project, ("/src/App/Page.arazor", "@page \"/\"\n<TextBlock />\n"));
        Assert.Contains("RenderTree", Assert.Single(Errors(page).Select(Said)).Message, StringComparison.Ordinal);
        var functions = Run(true, Project, ("/src/App/Page.arazor", "@functions { }\n<TextBlock />\n"));
        Assert.Contains("@code", Assert.Single(Errors(functions).Select(Said)).Message, StringComparison.Ordinal);
    }

    private static void AssertCode(string pattern, string generated)
        => Assert.True(Regex.IsMatch(generated, pattern), "Expected /" + pattern + "/ in generated code:" + Environment.NewLine + generated);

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
    public void A_component_made_from_a_file_that_inherits_is_of_that_class_and_of_what_it_implements()
    {
        // The base is written by hand: what it has is the component's, in the markup and in the code alike.
        var view = new Inherited();
        Assert.IsAssignableFrom<TitledPage>(view);
        Assert.IsAssignableFrom<ILabeled>(view);
        var window = new Window { Width = 300, Height = 200, Content = view };
        try
        {
            window.Show();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
            Assert.Equal(["from the base", "label: from the base"], Texts(view));

            // The base's state is a signal of its own: read in the markup, it is followed.
            view.Title.Value = "changed";
            Assert.Equal(["changed", "label: changed"], Texts(view));
            Assert.Equal("from the base", view.Greeting());
        }
        finally
        {
            window.Close();
        }
    }
}
