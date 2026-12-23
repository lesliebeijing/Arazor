using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Arazor.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace Arazor.Tests;

/// <summary>Runs the generator directly: emitted code shape, type-driven literal conversion and diagnostics.</summary>
public sealed class GeneratorTests
{
    private sealed class InMemoryAdditionalText(string path, string text) : AdditionalText
    {
        public override string Path { get; } = path;
        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(text, Encoding.UTF8);
    }

    internal static readonly CSharpParseOptions ParseOptions = new CSharpParseOptions(LanguageVersion.Latest);
    private static MetadataReference[]? _references;

    /// <summary>
    /// What a real build sees: the shared framework the host runs on (facades included, otherwise the base types of
    /// Avalonia types cannot be resolved and an enum is not even recognised as one) plus the real Avalonia / Arazor.Runtime assemblies.
    /// </summary>
    internal static MetadataReference[] References()
        => _references ??= ReferencePaths().Select(path => MetadataReference.CreateFromFile(path)).ToArray();

    /// <summary>The same assemblies by path, for a compilation that is made somewhere else.</summary>
    internal static string[] ReferencePaths()
    {
        var paths = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "*.dll"))
        {
            var name = Path.GetFileName(file);
            if (name.StartsWith("System", StringComparison.OrdinalIgnoreCase) || name is "netstandard.dll" or "mscorlib.dll" or "WindowsBase.dll")
                paths.Add(file);
        }
        foreach (var file in Directory.EnumerateFiles(AppContext.BaseDirectory, "*.dll"))
        {
            var name = Path.GetFileName(file);
            if (name == "Arazor.Runtime.dll" || name.StartsWith("Avalonia", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("SkiaSharp", StringComparison.OrdinalIgnoreCase) || name.StartsWith("HarfBuzzSharp", StringComparison.OrdinalIgnoreCase))
            {
                paths.Add(file);
            }
        }
        return paths.ToArray();
    }

    private static (string Generated, Diagnostic[] Diagnostics) Run(bool withReferences, params (string Path, string Source)[] files)
    {
        var (_, result) = RunDriver(withReferences ? References() : Array.Empty<MetadataReference>(), files);
        return (string.Concat(result.Results[0].GeneratedSources.Select(sourceTree => sourceTree.SourceText.ToString())), result.Diagnostics.ToArray());
    }

    internal static (CSharpCompilation Compilation, GeneratorDriverRunResult Result) RunDriver(MetadataReference[] references, params (string Path, string Source)[] files)
    {
        var generator = new ArazorGenerator();
        var compilation = CSharpCompilation.Create("ArazorGeneratorTest",
            new[] { CSharpSyntaxTree.ParseText("// anchor: gives the compilation parse options", ParseOptions) },
            references);
        var driver = CSharpGeneratorDriver.Create(
            new[] { generator.AsSourceGenerator() },
            additionalTexts: files.Select(file => new InMemoryAdditionalText(file.Path, file.Source)).ToArray(),
            parseOptions: ParseOptions);
        return (compilation, driver.RunGenerators(compilation, TestContext.Current.CancellationToken).GetRunResult());
    }

    private static Diagnostic[] Errors((string Generated, Diagnostic[] Diagnostics) run)
        => run.Diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToArray();

    private static Diagnostic[] Warnings((string Generated, Diagnostic[] Diagnostics) run)
        => run.Diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Warning).ToArray();

    /// <summary>Generated identifiers are numbered across prefixes, so statements are matched by shape rather than by id.</summary>
    private static void AssertCode(string pattern, string generated)
        => Assert.True(Regex.IsMatch(generated, pattern), "Expected /" + pattern + "/ in generated code:" + Environment.NewLine + generated);

    private const string TodoSample = """
        @using Arazor.Demo.Models

        <StackPanel Spacing="4">
            <TextBlock Text="剩余 @Remaining" />
            @if (Items.Count == 0) {
                <TextBlock Text="空" />
            } else {
                @foreach (var item in Items) {
                    <CheckBox @key="item.Id" Content="@item.Title" @bind-IsChecked="item.Done" />
                }
            }
            <Button Content="添加" @onClick="Add" />
        </StackPanel>

        @code {
            [State] private string _draft = "";
            [Param] public int Step { get; set; } = 1;
            [Derived] public int Remaining => Items.Count;
            public System.Collections.Generic.List<Arazor.Demo.Models.TodoItem> Items { get; } = new();
            private void Add() { }
        }
        """;

    [Fact]
    public void Emits_native_control_code_with_signal_backed_state()
    {
        var run = Run(true, ("/src/Widgets/TodoApp.arazor", TodoSample));
        var generated = run.Generated;

        Assert.Empty(Errors(run));
        Assert.Contains("namespace Arazor.Components", generated);
        Assert.Contains("public partial class TodoApp : global::Arazor.Runtime.ArazorComponent", generated);

        // [State] keeps the declared name; the signal is hidden behind a prefix.
        Assert.Contains("private readonly global::Arazor.Runtime.Signal<string> __sig__draft = new(\"\", \"TodoApp.\" + nameof(_draft));", generated);
        Assert.Contains("private string _draft { get => __sig__draft.Value; set => __sig__draft.Value = value; }", generated);
        // [Param] auto-property → signal-backed, same name
        Assert.Contains("public int Step { get => __sig_Step.Value; set => __sig_Step.Value = value; }", generated);
        // [Derived] → cached Computed, created lazily so the body may touch instance state
        Assert.Contains("private global::Arazor.Runtime.Computed<int>? __d_Remaining;", generated);
        // …and owned by the component scope, so it is released with the component
        Assert.Contains("public int Remaining => (__d_Remaining ??= this.Scope.Own(new global::Arazor.Runtime.Computed<int>(() => (Items.Count), \"TodoApp.\" + nameof(Remaining)))).Value;", generated);

        // Native Avalonia controls, no wrapper layer
        AssertCode(@"var __c0 = new global::Avalonia\.Controls\.StackPanel\(\);", generated);
        AssertCode(@"__c0\.Spacing = 4;", generated);
        AssertCode(@"new global::Arazor\.Runtime\.IfSlot\(", generated);
        AssertCode(@"global::Arazor\.Runtime\.Slots\.ForEach\(", generated);
        AssertCode(@"item => \(item\.Id\)", generated);
        // object-typed content: a literal is text
        AssertCode(@"__c\d+\.Content = ""添加"";", generated);
        // string-typed property: dynamic values are coerced to text
        AssertCode(@"__c\d+\.Text = global::Arazor\.Runtime\.ArazorRuntime\.ToText\(""剩余 "" \+ \(Remaining\)\);", generated);
        // event + two-way binding through the CLR IsCheckedChanged event
        AssertCode(@"\.Click \+= \(__arzSender, __arzArgs\) => global::Arazor\.Runtime\.ArazorHandlers\.Invoke\(__arzSender, __arzArgs, Add\);", generated);
        AssertCode(@"\.IsCheckedChanged \+= \(__arzSender, __arzArgs\) => \{ item\.Done = __c\d+\.IsChecked == true; \};", generated);
        // #line maps generated code back to the .arazor file
        Assert.Contains("#line 4 \"/src/Widgets/TodoApp.arazor\"", generated);
    }

    [Fact]
    public void Converts_literals_by_the_real_property_type()
    {
        const string source = """
            <Button Content="-1" FontSize="15" FontWeight="Bold" IsEnabled="True" Margin="16,6"
                    Background="Red" Foreground="#80112233" Width="Auto" HorizontalAlignment="center"
                    Cursor="Hand" Opacity="0.5" ClipToBounds="false" Tag="42" />

            @code { }
            """;

        var run = Run(true, ("/src/Literals.arazor", source));
        var generated = run.Generated;

        Assert.Empty(Errors(run));
        AssertCode(@"\.Content = ""-1"";", generated);                                                       // object: text stays text
        AssertCode(@"\.FontSize = 15;", generated);                                                         // double
        AssertCode(@"\.FontWeight = global::Avalonia\.Media\.FontWeight\.Bold;", generated);                 // enum, bare member
        AssertCode(@"\.IsEnabled = true;", generated);                                                      // bool, XAML casing
        AssertCode(@"\.Margin = new global::Avalonia\.Thickness\(16, 6\);", generated);                      // struct, compile-time
        AssertCode(@"\.Background = global::Avalonia\.Media\.Brushes\.Red;", generated);                     // named brush (cached by Avalonia)
        AssertCode(@"\.Foreground = new global::Avalonia\.Media\.SolidColorBrush\(global::Avalonia\.Media\.Color\.FromArgb\(0x80, 0x11, 0x22, 0x33\)\);", generated);
        AssertCode(@"\.Width = double\.NaN;", generated);                                                   // Auto
        AssertCode(@"\.HorizontalAlignment = global::Avalonia\.Layout\.HorizontalAlignment\.Center;", generated); // case-insensitive
        AssertCode(@"\.Cursor = new global::Avalonia\.Input\.Cursor\(global::Avalonia\.Input\.StandardCursorType\.Hand\);", generated);
        AssertCode(@"\.Opacity = 0\.5;", generated);
        AssertCode(@"\.ClipToBounds = false;", generated);
        AssertCode(@"\.Tag = ""42"";", generated);                                                          // object: "42" is text, not a number
    }

    [Fact]
    public void Converts_literals_the_way_XAML_type_converters_do()
    {
        const string source = """
            @using Avalonia.Controls.Shapes

            <StackPanel>
                <Button Classes="primary large" HotKey="Ctrl+S" />
                <Border Classes="card @Tone" />
                <PathIcon Data="M 0 0 L 10 10" />
                <Path Data="M 0,0 L 4,4 0,4Z" Stroke="Red" />
                <Border BoxShadow="0 2 4 0 #40000000" RenderTransform="rotate(90deg)" RenderTransformOrigin="50%,50%" />
                <Image Source="/Assets/logo.png" />
            </StackPanel>

            @code { public string Tone { get; set; } = ""; }
            """;

        var run = Run(true, ("/src/Visuals.arazor", source));
        var generated = run.Generated;

        Assert.Empty(Errors(run));
        // Classes is read-only: literal names are appended, a bound value replaces them
        AssertCode(@"\.Classes\.Add\(""primary""\); __c\d+\.Classes\.Add\(""large""\);", generated);
        AssertCode(@"__s\d\.Effect\(\(\) => \{ global::Arazor\.Runtime\.ArazorRuntime\.SetClasses\(__c\d+, ""card "" \+ \(Tone\)\); \}, ""[^""]*""\);", generated);
        // Avalonia types that read their own literal form through a public Parse(string)
        AssertCode(@"\.HotKey = global::Avalonia\.Input\.KeyGesture\.Parse\(""Ctrl\+S""\);", generated);
        AssertCode(@"\.Data = global::Avalonia\.Media\.Geometry\.Parse\(""M 0 0 L 10 10""\);", generated);
        AssertCode(@"\.BoxShadow = global::Avalonia\.Media\.BoxShadows\.Parse\(""0 2 4 0 #40000000""\);", generated);
        AssertCode(@"\.RenderTransformOrigin = global::Avalonia\.RelativePoint\.Parse\(""50%,50%""\);", generated);
        // an interface has no Parse of its own: XAML's transform converter reads the same syntax
        AssertCode(@"\.RenderTransform = global::Avalonia\.Media\.Transformation\.TransformOperations\.Parse\(""rotate\(90deg\)""\);", generated);
        // an image path: a resource of the component's assembly, loaded by the runtime helper
        AssertCode(@"\.Source = global::Arazor\.Runtime\.ArazorRuntime\.LoadImage\(""/Assets/logo\.png"", typeof\(Visuals\)\.Assembly\);", generated);

        // a typo is still a compile-time error at the .arazor line
        var typo = Assert.Single(Errors(Run(true, ("/src/T.arazor", "<Border RenderTransform=\"spin(90deg)\" />"))));
        Assert.Equal("ARZ0007", typo.Id);
    }

    [Fact]
    public void Implicit_expressions_may_start_with_a_global_qualifier()
    {
        const string source = """
            <StackPanel>
                <Image Source="@global::Arazor.Runtime.ArazorRuntime.LoadImage(Path, typeof(Host).Assembly)" />
                <TextBlock Text="@global::System.DateTime.Now.Year" />
            </StackPanel>

            @code { public string Path { get; set; } = ""; }
            """;

        var run = Run(true, ("/src/Host.arazor", source));
        var generated = run.Generated;

        Assert.Empty(Errors(run));
        // the qualifier is part of the expression: nothing is left over as literal text
        AssertCode(@"\.Source = global::Arazor\.Runtime\.ArazorRuntime\.LoadImage\(Path, typeof\(Host\)\.Assembly\);", generated);
        AssertCode(@"ToText\(global::System\.DateTime\.Now\.Year\)", generated);
    }

    [Fact]
    public void Transform_literals_follow_the_syntax_Avalonia_parses()
    {
        (string Form, bool Valid)[] forms =
        [
            ("rotate(45deg)", true), ("rotate(-8deg)", true), ("rotate(0.25turn)", true), ("rotate(1rad)", true), ("rotate(45grad)", true),
            ("rotate( 45deg )", true), ("ROTATE(10DEG)", true), ("rotate(45)", false), ("rotate(50%)", false),
            ("rotate(10deg) translate(4px, 2px)", true),
            ("rotate(10deg) translate(4px, 2px) scale(2) skew(1deg) matrix(1,0,0,1,8,0)", true),
            ("rotate(10deg),translate(4px,2px)", false),
            ("translate(8px, 0px)", true), ("translate(8px)", true), ("translateX(8px)", true), ("translateY(8px)", true),
            ("translate(10%, 5%)", false), ("translate(8, 0)", false),
            ("scale(1.5)", true), ("scale(1.5, 2)", true), ("scaleX(2)", true), ("scale(150%)", false),
            ("skew(10deg, 5deg)", true), ("skewX(10deg)", true), ("skewY(5deg)", true), ("skew(10, 5)", false),
            ("matrix(1,2,3,4,5,6)", true), ("matrix(1, 2, 3, 4, 5, 6)", false), ("matrix(1, 0, 0, 1, 8px, 0px)", false), ("matrix(1,2,3,4,5)", false),
            ("none", true), ("identity", false), ("spin(90deg)", false),
        ];

        // the expectation of every entry is Avalonia's own verdict
        foreach (var (form, valid) in forms)
        {
            var parsed = true;
            try { Avalonia.Media.Transformation.TransformOperations.Parse(form); }
            catch (Exception) { parsed = false; }
            Assert.True(parsed == valid, $"Avalonia {(parsed ? "accepts" : "rejects")} '{form}'");
        }

        // …and the generator reports exactly the rejected ones at compile time, each on its own line
        var source = "<StackPanel>\n" + string.Concat(forms.Select(form => "    <Border RenderTransform=\"" + form.Form + "\" />\n")) + "</StackPanel>\n";
        var rejected = Errors(Run(true, ("/src/Transforms.arazor", source)))
            .Where(diagnostic => diagnostic.Id == "ARZ0007")
            .Select(diagnostic => diagnostic.Location.GetLineSpan().StartLinePosition.Line - 1) // 0-based, minus the <StackPanel> line
            .ToArray();
        Assert.Equal(forms.Select((form, index) => form.Valid ? -1 : index).Where(index => index >= 0), rejected);
    }

    [Fact]
    public void Binds_attached_properties_and_falls_back_to_property_changed()
    {
        const string source = """
            <Grid>
                <TextBlock Grid.Row="1" Grid.Column="0" Text="@Count" />
                <Slider Grid.Row="2" Minimum="0" Maximum="10" @bind-Value="Level" />
                <SplitView Grid.Row="3" @bind-IsPaneOpen="Open" />
            </Grid>

            @code {
                [State] public int Count { get; set; }
                [State] public double Level { get; set; }
                [State] public bool Open { get; set; }
            }
            """;

        var run = Run(true, ("/src/Attached.arazor", source));
        var generated = run.Generated;

        Assert.Empty(Errors(run));
        AssertCode(@"global::Avalonia\.Controls\.Grid\.SetRow\(__c\d+, 1\);", generated);
        AssertCode(@"global::Avalonia\.Controls\.Grid\.SetColumn\(__c\d+, 0\);", generated);
        AssertCode(@"\.Text = global::Arazor\.Runtime\.ArazorRuntime\.ToText\(Count\);", generated);
        // Slider has a CLR ValueChanged event
        AssertCode(@"__s0\.Effect\(\(\) => \{ __c\d+\.Value = Level; \}, ""[^""]*\.Value@\d+""\);", generated);
        AssertCode(@"\.ValueChanged \+= \(__arzSender, __arzArgs\) => \{ Level = __c\d+\.Value; \};", generated);
        // SplitView.IsPaneOpen has no CLR event: observe the styled property instead
        AssertCode(@"\.PropertyChanged \+= \(__arzSender, __arzArgs\) => \{ if \(__arzArgs\.Property == global::Avalonia\.Controls\.SplitView\.IsPaneOpenProperty\) \{ Open = __c\d+\.IsPaneOpen; \} \};", generated);
    }

    [Fact]
    public void A_bare_bind_on_a_TabControl_is_its_SelectedIndex()
    {
        const string source = """
            <TabControl @bind="Tab">
                <TabItem Header="a" />
                <TabItem Header="b" />
            </TabControl>

            @code {
                [State] public int Tab { get; set; } = 1;
            }
            """;

        var run = Run(true, ("/src/Tabbed.arazor", source));
        var generated = run.Generated;

        Assert.Empty(Errors(run));
        // The same default as for ListBox and ComboBox. A TabControl has no CLR "SelectedIndexChanged" event,
        // so its styled property is observed, like SplitView.IsPaneOpen above.
        AssertCode(@"__s0\.Effect\(\(\) => \{ __c0\.SelectedIndex = Tab; \}, ""[^""]*\.SelectedIndex@\d+""\);", generated);
        AssertCode(@"__c0\.PropertyChanged \+= \(__arzSender, __arzArgs\) => \{ if \(__arzArgs\.Property == global::Avalonia\.Controls\.Primitives\.SelectingItemsControl\.SelectedIndexProperty\) \{ Tab = __c0\.SelectedIndex; \} \};", generated);
    }

    [Fact]
    public void Text_bound_to_a_TextBox_follows_the_property_because_TextChanged_comes_later()
    {
        const string source = """
            <StackPanel>
                <TextBox @bind-Text="Draft" />
                <TextBox @bind-Text="Spelled" @bind:event="TextChanged" />
            </StackPanel>

            @code {
                [State] public string Draft { get; set; } = "";
                [State] public string Spelled { get; set; } = "";
            }
            """;

        var run = Run(true, ("/src/Typed.arazor", source));
        var generated = run.Generated;

        Assert.Empty(Errors(run));
        // Avalonia posts TextChanged for a later pass of the UI thread, so a state bound through it would be a pass
        // behind the control. The Text property is observed instead; an event named with @bind:event is taken as it is.
        AssertCode(@"__c\d+\.PropertyChanged \+= \(__arzSender, __arzArgs\) => \{ if \(__arzArgs\.Property == global::Avalonia\.Controls\.TextBox\.TextProperty\) \{ Draft = __c\d+\.Text; \} \};", generated);
        AssertCode(@"__c\d+\.TextChanged \+= \(__arzSender, __arzArgs\) => \{ Spelled = __c\d+\.Text; \};", generated);
        Assert.DoesNotMatch(@"__c\d+\.TextChanged \+= \(__arzSender, __arzArgs\) => \{ Draft =", generated);
    }

    [Fact]
    public void Autofocus_is_a_flag_that_lets_the_runtime_focus_the_control()
    {
        var run = Run(true, ("/src/Focus.arazor", "<StackPanel>\n    <Button Content=\"ok\" @autofocus />\n</StackPanel>\n\n@code { }"));
        var generated = run.Generated;

        Assert.Empty(Errors(run));
        // Not a property of the control: the runtime gives it the focus once it is in a window and laid out.
        AssertCode(@"__c\d+\.Content = ""ok"";\s*(?:#line[^\n]*\n\s*)?global::Arazor\.Runtime\.ArazorRuntime\.FocusWhenShown\(__c\d+\);", generated);

        // …also on a component, which is a control too
        var component = Run(true,
            ("/src/D.arazor", "<TextBlock Text=\"x\" />\n\n@code { }"),
            ("/src/H.arazor", "<StackPanel>\n    <D @autofocus />\n</StackPanel>\n\n@code { }"));
        Assert.Empty(Errors(component));
        AssertCode(@"global::Arazor\.Runtime\.ArazorRuntime\.FocusWhenShown\(__c\d+\);", component.Generated);

        // it is a flag: a value is a mistake
        var withValue = Run(true, ("/src/V.arazor", "<StackPanel>\n    <Button Content=\"ok\" @autofocus=\"true\" />\n</StackPanel>\n\n@code { }"));
        var error = Assert.Single(Errors(withValue));
        Assert.Equal("ARZ0002", error.Id);
        Assert.Equal(1, error.Location.GetLineSpan().StartLinePosition.Line); // 0-based: the line of the <Button>
        Assert.Contains("不带值", error.GetMessage().ToString());
    }

    [Fact]
    public void An_event_is_written_with_the_name_its_type_gives_it()
    {
        // "@onClick": the event as the type declares it. A first letter in lower case is the same event.
        const string code = "\n\n@code {\n    private void Add() { }\n}\n";
        const string wired = @"\.Click \+= \(__arzSender, __arzArgs\) => global::Arazor\.Runtime\.ArazorHandlers\.Invoke\(__arzSender, __arzArgs, Add\);";
        foreach (var written in new[] { "@onClick", "@onclick" })
        {
            var run = Run(true, ("/src/E.arazor", "<StackPanel>\n    <Button Content=\"add\" " + written + "=\"Add\" />\n</StackPanel>" + code));
            Assert.Empty(Errors(run));
            AssertCode(wired, run.Generated);
        }
    }

    [Fact]
    public void Items_controls_accept_literal_children()
    {
        const string source = """
            <TabControl>
                <TabItem Header="a" />
                <TabItem Header="b" />
            </TabControl>

            @code { }
            """;

        var run = Run(true, ("/src/Items.arazor", source));
        var generated = run.Generated;

        Assert.Empty(Errors(run));
        AssertCode(@"var __c0 = new global::Avalonia\.Controls\.TabControl\(\);", generated);
        AssertCode(@"ChildList\.OfItems\(\(global::System\.Collections\.IList\)__c0\.Items\)", generated);
        AssertCode(@"\(\(global::System\.Collections\.IList\)__c\d+\.Items\)\.Add\(__c\d+\);", generated);

        // other content kinds keep their meaning: text goes to a TextBox's Text, an Image has no child content
        AssertCode(@"__c0\.Text = ""hi"";", Run(true, ("/src/T.arazor", "<TextBox>hi</TextBox>")).Generated);
        Assert.Contains(Errors(Run(true, ("/src/I.arazor", "<Image><Button /></Image>"))),
            diagnostic => diagnostic.Id == "ARZ0009");
    }

    [Fact]
    public void Tag_names_that_are_also_inherited_members_still_resolve_as_types()
    {
        // A component is a Control, which has members named ContextMenu and Cursor: binding the tag name as an
        // expression would find those properties instead of the types.
        var control = Run(true, ("/src/Menu.arazor", "<StackPanel>\n    <ContextMenu />\n</StackPanel>\n\n@code { }\n"));
        Assert.Empty(Errors(control));
        AssertCode(@"var __c\d+ = new global::Avalonia\.Controls\.ContextMenu\(\);", control.Generated);

        var component = Run(true,
            ("/src/Cursor.arazor", "<TextBlock Text=\"x\" />\n\n@code { }"),
            ("/src/Host.arazor", "<StackPanel>\n    <Cursor />\n</StackPanel>\n\n@code { }"));
        Assert.Empty(Errors(component));
        // A component is made through the runtime, so that a view built again under hot reload can take over the one that
        // was there; a control of Avalonia is made as it is.
        AssertCode(@"var __c\d+ = __reuse<global::Arazor\.Components\.Cursor>\(\(\) => new global::Arazor\.Components\.Cursor\(\)\);", component.Generated);
    }

    [Fact]
    public void A_context_menu_written_as_a_child_is_the_menu_of_its_parent_and_not_its_content()
    {
        const string row = """
            <Border>
                <TextBlock Text="the one child" />
                <ContextMenu>
                    <MenuItem Header="打开" @onClick="@(() => Open())" />
                    <Separator />
                </ContextMenu>
            </Border>

            @code {
                public void Open() { }
            }
            """;

        var run = Run(true, ("/src/Row.arazor", row));
        var generated = run.Generated;

        Assert.Empty(Errors(run));
        Assert.Empty(CompiledErrors(("/src/Row.arazor", row)));
        // The menu is made as any element is, its items go into it, and it is set on its parent...
        AssertCode(@"var __c\d+ = new global::Avalonia\.Controls\.ContextMenu\(\);", generated);
        AssertCode(@"var __c\d+ = new global::Avalonia\.Controls\.MenuItem\(\);", generated);
        AssertCode(@"var __c\d+ = new global::Avalonia\.Controls\.Separator\(\);", generated);
        AssertCode(@"\(\(global::System\.Collections\.IList\)__c\d+\.Items\)\.Add\(__c\d+\);", generated);
        AssertCode(@"__c\d+\.ContextMenu = __c\d+;", generated);
        // ...and what it says is said where the parent is built: the click calls the code of the component.
        AssertCode(@"__c\d+\.Click \+= \(__arzSender, __arzArgs\) => global::Arazor\.Runtime\.ArazorHandlers\.Lambda\(__arzSender, __arzArgs, \(\) => Open\(\)\);", generated);
        // It takes no place among the children: the parent has its one child, and only that one.
        AssertCode(@"__c\d+\.Child = __c\d+;", generated);
        AssertCode(@"__c\d+\.Text = ""the one child"";", generated);
        Assert.DoesNotMatch(@"__l\d+\.Add\(__c\d+\)", generated); // nothing is added to the parent through a list of children

        // So a parent that takes no content takes a menu without a word said...
        const string image = "<Image>\n    <ContextMenu />\n</Image>\n\n@code { }\n";
        var leaf = Run(true, ("/src/Leaf.arazor", image));
        Assert.Empty(Errors(leaf));
        Assert.DoesNotContain(leaf.Diagnostics, diagnostic => diagnostic.Id == "ARZ0009");
        AssertCode(@"__c\d+\.ContextMenu = __c\d+;", leaf.Generated);
        // ...and two menus are one too many.
        var twice = Run(true, ("/src/Twice.arazor", "<Image>\n    <ContextMenu />\n    <ContextMenu />\n</Image>\n\n@code { }\n"));
        var said = Assert.Single(twice.Diagnostics, diagnostic => diagnostic.Id == "ARZ0002");
        Assert.Contains("ContextMenu", said.GetMessage(), StringComparison.Ordinal);

        // In a loop every row has its own, closing over the row's item.
        const string loop = """
            <StackPanel>
                @foreach (var item in Items)
                {
                    <TextBlock Text="@item">
                        <ContextMenu>
                            <MenuItem Header="删除" @onClick="@(() => Remove(item))" />
                        </ContextMenu>
                    </TextBlock>
                }
            </StackPanel>

            @code {
                public System.Collections.Generic.List<string> Items { get; } = new();
                public void Remove(string item) { }
            }
            """;
        var each = Run(true, ("/src/Rows.arazor", loop));
        Assert.Empty(Errors(each));
        Assert.Empty(CompiledErrors(("/src/Rows.arazor", loop)));
        AssertCode(@"__c\d+\.ContextMenu = __c\d+;", each.Generated);
        AssertCode(@"Remove\(item\)", each.Generated);

        // The same in the row of a @template.
        const string template = """
            <ListBox ItemsSource="@Items" @template="row">
                <TextBlock Text="@row">
                    <ContextMenu>
                        <MenuItem Header="删除" @onClick="@(() => Remove(row))" />
                    </ContextMenu>
                </TextBlock>
            </ListBox>

            @code {
                public System.Collections.Generic.List<string> Items { get; } = new();
                public void Remove(string row) { }
            }
            """;
        var listed = Run(true, ("/src/Rows.arazor", template));
        Assert.Empty(Errors(listed));
        Assert.Empty(CompiledErrors(("/src/Rows.arazor", template)));
        AssertCode(@"__c\d+\.ContextMenu = __c\d+;", listed.Generated);
        AssertCode(@"Remove\(row\)", listed.Generated);
    }

    [Fact]
    public void A_changed_component_is_a_new_type_under_hot_reload_and_so_is_what_contains_it()
    {
        const string counter = "<TextBlock Text=\"@Count\" />\n\n@code { [State] public int Count { get; set; } }\n";
        const string card = "<ContentControl Content=\"@ChildContent()\" />\n\n@code { public Func<Control>? ChildContent { get; set; } }\n";
        const string host = "<Card><Counter /></Card>\n\n@code { }\n";

        string Version(string generated)
        {
            var match = System.Text.RegularExpressions.Regex.Match(generated, @"private const string __arzVersion = ""([0-9A-F]{16})"";");
            Assert.True(match.Success, "no version in: " + generated[..Math.Min(generated.Length, 200)]);
            return match.Groups[1].Value;
        }

        string Of(string counterSource)
        {
            var run = Run(true, ("/src/Counter.arazor", counterSource), ("/src/Card.arazor", card), ("/src/Host.arazor", host),
                ("/src/Other.arazor", "<TextBlock Text=\"x\" />\n\n@code { }"));
            Assert.Empty(Errors(run));
            return run.Generated;
        }

        var before = Of(counter);
        foreach (var piece in new[] { "Counter.arazor", "Card.arazor", "Host.arazor", "Other.arazor" })
        {
            var code = CodeOf(before, piece);
            // Not patched when it changes: replaced, by a type the hot reload makes of the new code.
            Assert.Contains("[global::System.Runtime.CompilerServices.CreateNewOnMetadataUpdate]", code, StringComparison.Ordinal);
            Assert.DoesNotContain(new string('0', 16), Version(code), StringComparison.Ordinal);
        }
        var counterBefore = Version(CodeOf(before, "Counter.arazor"));
        var hostBefore = Version(CodeOf(before, "Host.arazor"));
        var cardBefore = Version(CodeOf(before, "Card.arazor"));
        var otherBefore = Version(CodeOf(before, "Other.arazor"));

        // The counter changed: it is a new type, and so is what has it in its markup, so that its new code builds the
        // new one. What has none of them is written exactly as before.
        var after = Of(counter.Replace("@Count", "@(Count + 1)", StringComparison.Ordinal));
        Assert.NotEqual(counterBefore, Version(CodeOf(after, "Counter.arazor")));
        Assert.NotEqual(hostBefore, Version(CodeOf(after, "Host.arazor")));
        Assert.Equal(cardBefore, Version(CodeOf(after, "Card.arazor")));
        Assert.Equal(otherBefore, Version(CodeOf(after, "Other.arazor")));
        Assert.Equal(CodeOf(before, "Other.arazor"), CodeOf(after, "Other.arazor"));

        // Nothing changed: every version is the one it was.
        var again = Of(counter);
        Assert.Equal(before, again);
    }

    private static string CodeOf(string generated, string file)
    {
        var start = generated.IndexOf("/// <summary>Generated from " + file, StringComparison.Ordinal);
        Assert.True(start >= 0, file + " is not among: " + generated);
        var next = generated.IndexOf("/// <summary>Generated from ", start + 10, StringComparison.Ordinal);
        return next < 0 ? generated.Substring(start) : generated.Substring(start, next - start);
    }

    [Fact]
    public void Every_concrete_Avalonia_control_can_be_written_as_a_tag()
    {
        Type[] exported;
        try { exported = typeof(Avalonia.Controls.Button).Assembly.GetExportedTypes(); }
        catch (System.Reflection.ReflectionTypeLoadException e) { exported = e.Types.OfType<Type>().ToArray(); }

        // Every public, non-abstract control of the Avalonia.Controls assembly that can be constructed with "new T()".
        var controls = exported
            .Where(type => !type.IsAbstract && !type.IsGenericTypeDefinition && typeof(Avalonia.Controls.Control).IsAssignableFrom(type)
                           && type.Namespace!.StartsWith("Avalonia", StringComparison.Ordinal) && type.GetConstructor(Type.EmptyTypes) != null)
            .OrderBy(type => type.FullName, StringComparer.Ordinal).ToArray();
        Assert.True(controls.Length > 100, "Expected the whole control set of Avalonia, found " + controls.Length);

        // XAML imports the default namespaces implicitly; here every namespace that owns a control is imported.
        var source = new StringBuilder();
        foreach (var ns in controls.Select(type => type.Namespace!).Distinct()) source.Append("@using ").Append(ns).Append('\n');
        source.Append("\n<StackPanel>\n");
        foreach (var type in controls) source.Append("    <").Append(type.Name).Append(" />\n");
        source.Append("</StackPanel>\n\n@code { }\n");

        var (compilation, result) = RunDriver(References(), ("/src/All.arazor", source.ToString()));
        Assert.Empty(result.Diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));

        // The emitted code is ordinary C#: compile it against the same references (as a library, so no entry point is needed).
        var trees = result.Results[0].GeneratedSources.Select(generated => generated.SyntaxTree);
        var errors = compilation.WithOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
            .AddSyntaxTrees(trees).GetDiagnostics(TestContext.Current.CancellationToken)
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).Select(diagnostic => diagnostic.ToString()).ToArray();
        Assert.Empty(errors);
    }

    [Fact]
    public void Component_callbacks_slots_and_effect_methods()
    {
        const string card = """
            <ContentControl Content="@ChildContent()" />

            @code {
                [Param] public bool Open { get; set; } = true;
                [Param] public Action? OnClose { get; set; }
                [Param] public Action<string>? OnRename { get; set; }
                public Func<Control>? ChildContent { get; set; }
                public Func<Control>? Header { get; set; }
            }
            """;
        const string host = """
            @accessibility internal

            <StackPanel>
                <Card Open="False">
                    <TextBlock Text="标题" @slot="Header" />
                    <Button Content="ok" />
                </Card>
                <Card @onClose="_done = true" @onRename="(reason) => Last = reason" />
            </StackPanel>

            @code {
                [State] internal bool _done = false;
                public string? Last { get; set; }
                [Effect] private void Log() { System.Console.WriteLine(_done); }
            }
            """;

        var run = Run(true, ("/src/Card.arazor", card), ("/src/CardHost.arazor", host));
        var split = run.Generated.IndexOf("/// <summary>Generated from CardHost.arazor", StringComparison.Ordinal);
        var cardCode = run.Generated.Substring(0, split);
        var hostCode = run.Generated.Substring(split);

        Assert.Empty(Errors(run));
        AssertCode(@"internal partial class CardHost : global::Arazor\.Runtime\.ArazorComponent", hostCode);
        // Card is resolved through its class shell: attributes become typed property assignments
        AssertCode(@"__c\d+\.Open = false;", hostCode);
        // Through the runtime, by the name of the slot: the child calls the factory when its view is built. A plain
        // property does not make the child ask again, and says so (false): the runtime fills the slot in place then.
        AssertCode(@"__c\d+\.Header = __slot\(__c\d+, ""Header"", false, \(\) =>", hostCode);
        AssertCode(@"__c\d+\.ChildContent = __slot\(__c\d+, ""ChildContent"", false, \(\) =>", hostCode);
        AssertCode(@"return __c\d+;\n\s*\}\);", hostCode);
        // callbacks: statement form, then a typed lambda
        AssertCode(@"__c\d+\.OnClose = \(\) => \{ _done = true; \};", hostCode);
        AssertCode(@"__c\d+\.OnRename = \(reason\) => Last = reason;", hostCode);
        // [Effect] method → scope-owned effect; a state field keeps its name and accessibility
        AssertCode(@"__s0\.Effect\(Log, ""[^""]*\."" \+ nameof\(Log\)\);", hostCode);
        AssertCode(@"internal bool _done \{ get => __sig__done\.Value; set => __sig__done\.Value = value; \}", hostCode);
        // object-typed content takes a Control as is: no wrapper, no conversion
        AssertCode(@"__c0\.Content = ChildContent\(\);", cardCode);

        // a statement handler cannot satisfy a callback that takes parameters
        var error = Assert.Single(Errors(Run(true, ("/src/Card.arazor", card), ("/src/Host2.arazor", "<Card @onRename=\"Last = Reason\" />"))));
        Assert.Equal("ARZ0006", error.Id);
        Assert.Contains("带参数", error.GetMessage().ToString());

        // neither "Delete" nor "OnDelete" exists on Card
        Assert.Contains(Errors(Run(true, ("/src/Card.arazor", card), ("/src/Host3.arazor", "<Card @onDelete=\"_done = false\" />"))),
            diagnostic => diagnostic.Id == "ARZ0006" && diagnostic.GetMessage().ToString().Contains("OnDelete"));
    }

    [Fact]
    public void An_effect_method_is_registered_by_what_it_returns_and_whether_it_takes_a_token()
    {
        const string source = """
            <StackPanel />

            @code {
                [Effect] private void Plain() { }
                [Effect] private System.IDisposable? Kept() => null;
                [Effect] private async System.Threading.Tasks.Task Follow() => await System.Threading.Tasks.Task.Delay(1);
                [Effect] private async Task Poll(System.Threading.CancellationToken token) => await Task.Delay(1, token);
                [Effect] private ValueTask Tick(CancellationToken token) => default;
                [Effect] private ValueTask Tock() => default;
            }
            """;
        var run = Run(true, ("/src/Host.arazor", source));

        Assert.Empty(Errors(run));
        // The token-taking asynchronous forms are method groups; the others are wrapped into the one signature the
        // runtime has for each kind. A ValueTask becomes a Task on the way.
        AssertCode(@"__s0\.Effect\(Plain, ""[^""]*\."" \+ nameof\(Plain\)\);", run.Generated);
        AssertCode(@"__s0\.EffectWithTeardown\(Kept, ""[^""]*\."" \+ nameof\(Kept\)\);", run.Generated);
        AssertCode(@"__s0\.AsyncEffect\(\(\) => Follow\(\), ""[^""]*\."" \+ nameof\(Follow\)\);", run.Generated);
        AssertCode(@"__s0\.AsyncEffect\(Poll, ""[^""]*\."" \+ nameof\(Poll\)\);", run.Generated);
        AssertCode(@"__s0\.AsyncEffect\(token => global::System\.Threading\.Tasks\.TaskAsyncEnumerableExtensions\.AsTask\(Tick\(token\)\), ""[^""]*\."" \+ nameof\(Tick\)\);", run.Generated);
        AssertCode(@"__s0\.AsyncEffect\(\(\) => global::System\.Threading\.Tasks\.TaskAsyncEnumerableExtensions\.AsTask\(Tock\(\)\), ""[^""]*\."" \+ nameof\(Tock\)\);", run.Generated);
    }

    [Fact]
    public void An_effect_method_of_another_shape_says_what_is_wrong_with_it()
    {
        const string host = """
            <StackPanel />

            @code {
                EFFECT
            }
            """;
        (string Member, string Says)[] cases =
        [
            ("[Effect] private int Count() => 1;", "返回类型"),
            ("[Effect] private async Task<int> LoadAsync() => 1;", "返回类型"),
            ("[Effect] private void With(string name) { }", "CancellationToken"),
            ("[Effect] private void Two(string name, int count) { }", "CancellationToken"),
            ("[Effect] private void Told(CancellationToken token) { }", "要返回 Task"),
            ("[Effect] private int _count = 0;", "必须用于方法"),
        ];

        foreach (var (member, says) in cases)
        {
            var diagnostic = Assert.Single(Errors(Run(true, ("/src/Host.arazor", host.Replace("EFFECT", member)))));
            var message = diagnostic.GetMessage().ToString();
            Assert.True(("ARZ0004" == diagnostic.Id) && message.Contains(says, StringComparison.Ordinal), member + " -> " + diagnostic.Id + " " + message);
        }
    }

    [Fact]
    public void Reports_type_errors_at_the_arazor_location()
    {
        const string source = """
            <StackPanel>
                <Buttonx Content="a" />
                <Button FobtWeight="Bold" />
                <Button FontWeight="Boldd" />
                <TextBox Text="x"><Button /></TextBox>
                <Button @onKlick="Go" />
                <Button Width="wide" />
            </StackPanel>

            @code { private void Go() { } }
            """;

        var errors = Errors(Run(true, ("/src/Bad.arazor", source)));
        var lines = errors.Select(diagnostic => (diagnostic.Id, Line: diagnostic.Location.GetLineSpan().StartLinePosition.Line + 1,
            Message: diagnostic.GetMessage().ToString(), Path: diagnostic.Location.GetLineSpan().Path)).ToArray();

        Assert.Contains(lines, error => error.Id == "ARZ0005" && error.Line == 2 && error.Message.Contains("Buttonx"));
        Assert.Contains(lines, error => error.Id == "ARZ0006" && error.Line == 3 && error.Message.Contains("FobtWeight"));
        Assert.Contains(lines, error => error.Id == "ARZ0007" && error.Line == 4 && error.Message.Contains("Bold") && error.Message.Contains("Normal"));
        Assert.Contains(lines, error => error.Id == "ARZ0002" && error.Line == 5 && error.Message.Contains("文本"));
        Assert.Contains(lines, error => error.Id == "ARZ0006" && error.Line == 6 && error.Message.Contains("Klick"));
        Assert.Contains(lines, error => error.Id == "ARZ0007" && error.Line == 7 && error.Message.Contains("数字"));
        Assert.Equal(6, errors.Length);
        Assert.All(lines, error => Assert.Equal("/src/Bad.arazor", error.Path));
    }

    [Fact]
    public void Rejects_multi_child_blocks_inside_single_content_controls()
    {
        const string loops = "<Border>\n    @foreach (var item in Items) { <TextBlock Text=\"@item\" /> }\n</Border>\n\n@code { public string[] Items { get; } = new string[0]; }";
        var loopError = Assert.Single(Errors(Run(true, ("/src/Loop.arazor", loops))));
        Assert.Equal("ARZ0002", loopError.Id);
        Assert.Equal(2, loopError.Location.GetLineSpan().StartLinePosition.Line + 1);
        Assert.Contains("StackPanel", loopError.GetMessage().ToString());

        const string branches = "<Border>\n    @if (Ok) { <TextBlock Text=\"a\" /><TextBlock Text=\"b\" /> } else { <TextBlock Text=\"c\" /> }\n</Border>\n\n@code { public bool Ok { get; set; } }";
        var branchError = Assert.Single(Errors(Run(true, ("/src/Branch.arazor", branches))));
        Assert.Equal("ARZ0002", branchError.Id);

        // one root per branch is fine: the block is the single child
        const string fine = "<Border>@if (Ok) { <TextBlock Text=\"a\" /> } else { <Button Content=\"b\" /> }</Border>\n\n@code { public bool Ok { get; set; } }";
        Assert.Empty(Errors(Run(true, ("/src/Fine.arazor", fine))));
    }

    [Fact]
    public void Reports_parse_errors_at_the_arazor_location()
    {
        // A value whose quote never comes: nothing of the file is readable behind it.
        const string bad = "<StackPanel>\n    <TextBlock Text=\"oops\n</StackPanel>\n";
        var run = Run(true, ("/src/Bad.arazor", bad));

        Assert.Contains("could not be parsed", run.Generated);
        // And the class says so of itself, for the runtime to tell it from a component that keeps nothing (HotReload).
        Assert.Contains("private const bool __arzUnparsed = true;", run.Generated);
        var parseError = Assert.Single(Errors(run), diagnostic => diagnostic.Id == "ARZ0001");
        Assert.Equal("/src/Bad.arazor", parseError.Location.GetLineSpan().Path);
        Assert.Equal(1, parseError.Location.GetLineSpan().StartLinePosition.Line); // 0-based: the attribute's line

        // What is made of it is ordinary C#, and compiles: under dotnet watch it is what the running app is given
        // while the file is still being written, and what would not compile is not applied at all.
        var (compilation, result) = RunDriver(References(), ("/src/Bad.arazor", bad));
        var trees = result.Results[0].GeneratedSources.Select(generated => generated.SyntaxTree);
        var errors = compilation.WithOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
            .AddSyntaxTrees(trees).GetDiagnostics(TestContext.Current.CancellationToken)
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).Select(diagnostic => diagnostic.ToString()).ToArray();
        Assert.Empty(errors);
    }

    [Fact]
    public void An_element_says_where_the_name_in_its_closing_tag_is()
    {
        const string source = "<StackPanel>\n    <Button Content=\"ok\" />\n    <Card Title=\"x\">\n        <TextBlock Text=\"y\" />\n    </Card>\n    <Echo />\n</StackPanel>\n";

        var root = ArzFile.Parse("/src/Host.arazor", source, null).Document!.Root!;
        var elements = root.Children.OfType<ArzElement>().ToList();

        Assert.Equal(["Button", "Card", "Echo"], elements.Select(element => element.Tag));
        // Right after the "</"; -1 where the element closes itself.
        Assert.Equal(-1, elements[0].CloseOffset);
        Assert.Equal(source.IndexOf("</Card>", StringComparison.Ordinal) + 2, elements[1].CloseOffset);
        Assert.Equal(-1, elements[2].CloseOffset);
        Assert.Equal(source.IndexOf("</StackPanel>", StringComparison.Ordinal) + 2, root.CloseOffset);

        // A closing tag that is not the one the start tag asks for is where it is too, and is said of.
        const string mismatched = "<StackPanel>\n    <Echo>\n        x\n    </Ech0>\n</StackPanel>\n";
        var file = ArzFile.Parse("/src/Bad.arazor", mismatched, null);
        var echo = file.Document!.Root!.Children.OfType<ArzElement>().Single();
        Assert.Equal(mismatched.IndexOf("</Ech0", StringComparison.Ordinal) + 2, echo.CloseOffset);
        Assert.Contains(file.Diagnostics, diagnostic => diagnostic.Id == "ARZ0003");
    }

    [Fact]
    public void Falls_back_to_name_tables_without_type_information()
    {
        const string source = """
            <StackPanel Orientation="Horizontal">
                <Button Content="ok" Margin="8" />
                <Card Title="计数 @_count" />
            </StackPanel>

            @code {
                [State] private int _count = 0;
            }
            """;

        var run = Run(false, ("/src/CardHost.arazor", source));
        var generated = run.Generated;

        Assert.Empty(Errors(run));
        AssertCode(@"var __c0 = new StackPanel\(\);", generated);
        AssertCode(@"__c0\.Orientation = global::Avalonia\.Layout\.Orientation\.Horizontal;", generated);
        AssertCode(@"__c\d+\.Content = ""ok"";", generated);
        AssertCode(@"__c\d+\.Margin = global::Arazor\.Runtime\.Literals\.Thickness\(""8""\);", generated);
        AssertCode(@"__c\d+\.Title = ""计数 "" \+ \(_count\);", generated);
    }

    [Fact]
    public void Blocks_inside_a_foreach_row_follow_the_item_of_their_row()
    {
        const string source = """
            <StackPanel>
                @if (Items.Count == 0) { <TextBlock Text="空" /> }
                @foreach (var item in Items) {
                    @if (item.Done) { <TextBlock Text="done" /> }
                    @foreach (var other in Items.Where(x => x != item)) { <TextBlock Text="@other.Title" /> }
                    <CheckBox @key="item.Id" Content="@item.Title" />
                }
            </StackPanel>

            @code {
                public System.Collections.Generic.List<Arazor.Demo.Models.TodoItem> Items { get; } = new();
            }
            """;

        var run = Run(true, ("/src/Widgets/Rows.arazor", source));
        var generated = run.Generated;

        Assert.Empty(Errors(run));
        // The item is a plain object: the condition and the source read the version of their row first,
        // which is what makes them run again when that item reports a change.
        AssertCode(@"IfSlot\.Branch\(\(\) => \{ _ = __v\d+\.Value; return \(item\.Done\); \}", generated);
        AssertCode(@"Slots\.ForEach\(__s\d+, __l\d+, __n\d+,\s*(?:#line[^\n]*\n\s*)?\(\) => \{ _ = __v\d+\.Value; return \(Items\.Where\(x => x != item\)\); \},", generated);
        // Outside a loop there is no such item to follow.
        AssertCode(@"IfSlot\.Branch\(\(\) => \(Items\.Count == 0\)", generated);
    }

    [Fact]
    public void A_row_template_is_a_row_builder_given_to_the_control_as_its_item_template()
    {
        const string source = """
            <ListBox ItemsSource="@Items" @template="row" Height="240">
                <CheckBox Content="@row.Title" @bind-IsChecked="row.Done" />
            </ListBox>

            @code {
                public System.Collections.Generic.List<Arazor.Demo.Models.TodoItem> Items { get; } = new();
            }
            """;

        var run = Run(true, ("/src/List.arazor", source));
        var generated = run.Generated;

        Assert.Empty(Errors(run));
        // The template is given to the control before anything is bound to it, with the source for the type of an item...
        AssertCode(@"var __t\d+ = global::Arazor\.Runtime\.ArazorRuntime\.ItemTemplate\(__s\d+, __c\d+,\s*(?:#line[^\n]*\n\s*)?\(\) => \(Items\),", generated);
        // ...and the child of the control is built as a row of a @foreach is: on a scope of its own, with the
        // version of its item read first by everything that looks at the item.
        AssertCode(@"\(__s\d+, __v\d+, row\) =>\s*\{\s*(?:#line[^\n]*\n\s*)*var __c\d+ = new global::Avalonia\.Controls\.CheckBox\(\);", generated);
        AssertCode(@"__s\d+\.Effect\(\(\) => \{ _ = __v\d+\.Value; __c\d+\.IsChecked = \(?row\.Done\)?; \}, ""[^""]*""\);", generated);
        AssertCode(@"return __c\d+;\s*\},\s*null\);", generated);
        // A two-way binding writes the item of its row, as it does in a row of a @foreach.
        AssertCode(@"__c\d+\.IsCheckedChanged \+= \(__arzSender, __arzArgs\) => \{ row\.Done = __c\d+\.IsChecked == true; \};", generated);
        // The children are the template of a row, not items of the control.
        Assert.DoesNotMatch(@"ChildList\.OfItems", generated);
        AssertCode(@"__s\d+\.Effect\(\(\) => \{ __c\d+\.ItemsSource = Items; \}, ""[^""]*""\);", generated);
    }

    [Fact]
    public void A_row_template_inside_a_foreach_row_follows_the_item_of_that_row()
    {
        const string source = """
            <StackPanel>
                @foreach (var group in Groups) {
                    <ListBox ItemsSource="@group.Rows" @template="row" Height="120">
                        <TextBlock Text="@row.Title" />
                    </ListBox>
                }
            </StackPanel>

            @code {
                public System.Collections.Generic.List<Group> Groups { get; } = new();
                public sealed class Group { public System.Collections.Generic.List<Arazor.Demo.Models.TodoItem> Rows { get; } = new(); }
            }
            """;

        var run = Run(true, ("/src/Widgets/Nested.arazor", source));
        var generated = run.Generated;

        Assert.Empty(Errors(run));
        // The source is the outer row's: it is read again when the outer item reports a change...
        AssertCode(@"\(\) => \{ _ = __v\d+\.Value; return \(group\.Rows\); \},", generated);
        // ...while a row of the list follows its own item.
        AssertCode(@"\(__s\d+, __v\d+, row\) =>\s*\{\s*(?:#line[^\n]*\n\s*)*var __c\d+ = new global::Avalonia\.Controls\.TextBlock\(\);\s*(?:#line[^\n]*\n\s*)*__s\d+\.Effect\(\(\) => \{ _ = __v\d+\.Value; __c\d+\.Text = global::Arazor\.Runtime\.ArazorRuntime\.ToText\(row\.Title\); \}, ""[^""]*""\);", generated);
    }

    [Fact]
    public void A_row_template_needs_an_items_control_with_a_source_and_exactly_one_root()
    {
        const string code = "\n\n@code {\n" +
                          "    public System.Collections.Generic.List<Arazor.Demo.Models.TodoItem> Items { get; } = new();\n" +
                          "    public bool Ok { get; set; }\n" +
                          "    public Avalonia.Controls.Templates.IDataTemplate? Template { get; set; }\n" +
                          "}";
        const string oneRoot = "<TextBlock Text=\"a\" />";

        Diagnostic Error(string template, params string[] words)
        {
            var error = Assert.Single(Errors(Run(true, ("/src/Row.arazor", template + code))));
            Assert.Equal("ARZ0002", error.Id);
            foreach (var word in words) Assert.Contains(word, error.GetMessage().ToString());
            return error;
        }

        // Not an items control: its children are its content, not items.
        Error("<StackPanel @template=\"row\">" + oneRoot + "</StackPanel>", "@template", "ItemsControl");
        // Nothing says what the items are.
        Error("<ListBox @template=\"row\">" + oneRoot + "</ListBox>", "ItemsSource");
        // The value is the name of the item of a row.
        Error("<ListBox ItemsSource=\"@Items\" @template=\"row item\">" + oneRoot + "</ListBox>", "标识符");
        // The template of the row is written once.
        Error("<ListBox ItemsSource=\"@Items\" @template=\"row\" ItemTemplate=\"@Template\">" + oneRoot + "</ListBox>", "ItemTemplate");
        // One root, as the template of a component has one.
        Error("<ListBox ItemsSource=\"@Items\" @template=\"row\"><TextBlock Text=\"a\" /><TextBlock Text=\"b\" /></ListBox>", "有且只有一个根元素");
        Error("<ListBox ItemsSource=\"@Items\" @template=\"row\">@if (Ok) { " + oneRoot + " }</ListBox>", "有且只有一个根元素");
        Error("<ListBox ItemsSource=\"@Items\" @template=\"row\">a row is @Ok</ListBox>", "有且只有一个根元素");
        Error("<ListBox ItemsSource=\"@Items\" @template=\"row\" />", "有且只有一个根元素");

        // A key is for the root of the row: on an element inside it there is nothing to keep the row by.
        var keyed = Errors(Run(true, ("/src/Keyed.arazor", "<ListBox ItemsSource=\"@Items\" @template=\"row\"><StackPanel><TextBlock @key=\"1\" Text=\"a\" /></StackPanel></ListBox>" + code)));
        Assert.Contains(keyed, error => error.GetMessage().ToString().Contains("@key"));
        // On the root it is the key of the row.
        Assert.Empty(Errors(Run(true, ("/src/KeyedFine.arazor", "<ListBox ItemsSource=\"@Items\" @template=\"row\"><TextBlock @key=\"1\" Text=\"a\" /></ListBox>" + code))));

        // Right as it should be, also with a block inside the root.
        Assert.Empty(Errors(Run(true, ("/src/Fine.arazor", "<ListBox ItemsSource=\"@Items\" @template=\"row\"><StackPanel>@if (Ok) { " + oneRoot + " }</StackPanel></ListBox>" + code))));
    }

    [Fact]
    public void The_key_of_a_template_row_is_the_key_of_its_root_element()
    {
        const string source = """
            <ListBox ItemsSource="@Rows" @template="row">
                <CheckBox @key="row.Id" Content="@row.Title" />
            </ListBox>

            @code {
                [State] private int _seed;
                public System.Collections.Generic.List<TodoItem> Rows { get; } = new();
                public sealed class TodoItem { public int Id { get; set; } public string? Title { get; set; } }
            }
            """;
        var run = Run(true, ("/src/Keyed.arazor", source));
        Assert.Empty(Errors(run));

        // The key is a function of the item, handed to the template beside the function that builds the row.
        AssertCode(@"\},\s*(?:#line[^\n]*\n\s*)*row => \(row\.Id\)\);", run.Generated);
        // The key is taken off the root: nothing else reads the directive, and it is no error there.
        Assert.DoesNotContain("不能", run.Generated);
    }

    [Fact]
    public void A_row_template_without_a_value_is_a_parse_error_and_the_directive_is_in_the_list_of_them()
    {
        var noValue = Assert.Single(Errors(Run(true, ("/src/NoValue.arazor", "<ListBox ItemsSource=\"@Items\" @template><TextBlock Text=\"a\" /></ListBox>\n\n@code { public string[] Items { get; } = new string[0]; }"))));
        Assert.Equal("ARZ0001", noValue.Id);
        Assert.Contains("@template 需要一个值", noValue.GetMessage().ToString());

        var unknown = Assert.Single(Errors(Run(true, ("/src/Unknown.arazor", "<StackPanel @foo=\"x\" />"))));
        Assert.Contains("@template", unknown.GetMessage().ToString());
    }

    [Fact]
    public void A_component_takes_a_template_with_a_context_and_shows_it_for_an_item()
    {
        const string picker = """
            <StackPanel>
                @foreach (var item in Items)
                {
                    @Row(item)
                }
                <Border Child="@Row(Selected)" />
            </StackPanel>

            @code {
                [Param] public System.Collections.Generic.IList<Arazor.Demo.Models.TodoItem>? Items { get; set; }
                [Param] public global::Arazor.Runtime.Template<Arazor.Demo.Models.TodoItem>? Row { get; set; }
                [Param] public Arazor.Demo.Models.TodoItem? Selected { get; set; }
            }
            """;
        const string host = """
            <StackPanel>
                <Picker Items="@Rows" Selected="@Picked">
                    <Border @slot="Row" @template="item" Padding="8">
                        <TextBlock Text="@item.Title" />
                    </Border>
                </Picker>
                <ListBox ItemsSource="@Rows" @template="Row" Height="120" />
            </StackPanel>

            @code {
                [Param] public System.Collections.Generic.List<Arazor.Demo.Models.TodoItem> Rows { get; } = new();
                [Param] public Arazor.Demo.Models.TodoItem? Picked { get; set; }
                [Param] public global::Arazor.Runtime.Template<Arazor.Demo.Models.TodoItem>? Row { get; set; }
            }
            """;
        var run = Run(true, ("/src/Picker.arazor", picker), ("/src/Host.arazor", host));
        Assert.Empty(Errors(run));
        // Without the lines that point the compiler back at the file: statements are matched as they follow each other.
        var generated = Regex.Replace(run.Generated, @"^#line[^\n]*\n", "", RegexOptions.Multiline);
        var split = generated.IndexOf("/// <summary>Generated from Host.arazor", StringComparison.Ordinal);
        var pickerCode = generated.Substring(0, split);
        var hostCode = generated.Substring(split);

        // The template is a function of the scope the component hands it, the signal that says the item changed, and the item.
        AssertCode(@"__c\d+\.Row = \(__s\d+, __v\d+, item\) =>\s*\{\s*var __c\d+ = new global::Avalonia\.Controls\.Border\(\);", hostCode);
        // What looks at the item reads that signal first, to run again in place; the scope is the template's own.
        AssertCode(@"__s\d+\.Effect\(\(\) => \{ _ = __v\d+\.Value; __c\d+\.Text = global::Arazor\.Runtime\.ArazorRuntime\.ToText\(item\.Title\); \}, ""[^""]*""\);", hostCode);
        AssertCode(@"__s\d+\.RunPending\(\);\s*return __c\d+;\s*\};", hostCode);
        // The directives said where the element goes and what it is: the control has neither.
        Assert.DoesNotContain("__slot(", hostCode);

        // In the row whose item it is: a host in the row, shown on a scope of the row's with the row's version; the effect
        // reads the template and nothing else, so that a change inside the item is not a reason to show it anew.
        AssertCode(@"var __c\d+ = new global::Arazor\.Runtime\.TemplateHost\(__s\d+\);\s*__n\d+\.Bind\(__c\d+\);\s*__r\d+\.Add\(__c\d+\);\s*__s\d+\.Effect\(\(\) => \{ __c\d+\.Show\(Row, __s\d+, __v\d+, item\); \}, ""[^""]*""\);", pickerCode);
        // Elsewhere: an effect of the scope, reading the template and what it is called with.
        AssertCode(@"var __c\d+ = new global::Arazor\.Runtime\.TemplateHost\(__s\d+\);\s*__s\d+\.Effect\(\(\) => \{ __c\d+\.Show\(Row, \(\) => Selected\); \}, ""[^""]*""\);\s*__c\d+\.Child = __c\d+;", pickerCode);

        // An items control takes the template the view was given by name: its rows follow it.
        AssertCode(@"global::Arazor\.Runtime\.ArazorRuntime\.ItemTemplateOf\(__s\d+, __c\d+,\s*\(\) => \(Rows\), \(\) => Row\);", hostCode);

        // That it is ordinary C# is held by the fixtures these are the shape of (RowPicker, RowPickerHost): they are compiled
        // with the tests.
    }

    [Fact]
    public void What_is_wrong_with_a_template_given_to_a_component_is_said()
    {
        const string code = """

            @code {
                [Param] public System.Collections.Generic.List<Arazor.Demo.Models.TodoItem> Items { get; } = new();
                [Param] public global::Arazor.Runtime.Template<Arazor.Demo.Models.TodoItem>? Row { get; set; }
                [Param] public Arazor.Demo.Models.TodoItem? Selected { get; set; }
                [Param] public string? Title { get; set; }
                [Param] public System.Collections.Generic.List<string> Titles { get; } = new();
            }
            """;
        const string card = """
            <ContentControl Content="@ChildContent()" />

            @code { public Func<Control>? ChildContent { get; set; } }
            """;
        const string picker = """
            <ContentControl Content="@ChildContent()" />

            @code { [Param] public global::Arazor.Runtime.Template<Arazor.Demo.Models.TodoItem>? Row { get; set; } }
            """;

        // Each component is the class named after its file: Card, Picker.
        Diagnostic[] Said(string file, string component, string markup, string id) => Run(true, ("/src/" + file + ".arazor", component), ("/src/Page.arazor", markup + code)).Diagnostics
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error && diagnostic.Id == id).ToArray();
        Diagnostic One(string file, string component, string markup, string id, params string[] words)
        {
            var said = Assert.Single(Said(file, component, markup, id));
            foreach (var word in words) Assert.Contains(word, said.GetMessage().ToString());
            return said;
        }

        // @template on a child of a slot that is no template parameter: the data it names would be nowhere.
        One("Card", card, "<Card><TextBlock Text=\"a\" @template=\"item\" /></Card>", "ARZ0002", "不是模板参数", "Template<T>", "ChildContent");
        // Where the component has a template parameter, the content goes to it by name.
        One("Picker", picker, "<Picker><TextBlock Text=\"a\" @template=\"item\" /></Picker>", "ARZ0006", "@slot=\"Row\"", "ChildContent");
        // The name of the item of a row is an identifier, and one per slot.
        One("Picker", picker, "<Picker><TextBlock @slot=\"Row\" @template=\"row item\" Text=\"a\" /></Picker>", "ARZ0002", "标识符");
        One("Picker", picker, "<Picker><TextBlock @slot=\"Row\" @template=\"a\" /><Border @slot=\"Row\" @template=\"b\" /></Picker>", "ARZ0002", "同一个名字");
        // A template is shown, not read: it cannot be part of a larger expression, of a text, or given to what takes no control.
        One("Picker", picker, "<Border Child=\"@(Row(Selected) ?? new Border())\" />", "ARZ0002", "要单独写");
        One("Picker", picker, "<TextBlock Text=\"x @Row(Selected)\" />", "ARZ0002", "要单独写");
        One("Picker", picker, "<TextBlock Text=\"@Row(Selected)\" />", "ARZ0002", "要的是", "控件");
        One("Picker", picker, "<StackPanel>@(Row(Selected) as Border)</StackPanel>", "ARZ0002", "要单独写");
        // Called with what it is for, once.
        One("Picker", picker, "<StackPanel>@Row(Title)</StackPanel>", "ARZ0002", "是给", "TodoItem", "string");
        One("Picker", picker, "<StackPanel>@Row()</StackPanel>", "ARZ0002", "用一个参数调用");
        One("Picker", picker, "<StackPanel>@Row(Selected, Selected)</StackPanel>", "ARZ0002", "用一个参数调用");
        // The list has to have what the template is for as its items.
        One("Picker", picker, "<ListBox ItemsSource=\"@Titles\" @template=\"Row\" />", "ARZ0002", "是给", "TodoItem", "string");
        One("Picker", picker, "<ListBox @template=\"Row\" />", "ARZ0002", "ItemsSource");
        Assert.Empty(Errors(Run(true, ("/src/Picker.arazor", picker), ("/src/Fine.arazor", "<StackPanel><Picker><TextBlock @slot=\"Row\" Text=\"a\" /></Picker>@Row(Selected)</StackPanel>" + code))));
    }

    [Fact]
    public void A_component_is_bound_through_its_callback_and_after_runs_once_the_target_is_written()
    {
        const string box = """
            <TextBox Text="@Value" />

            @code {
                [Param] public string? Value { get; set; }
                [Param] public Action<string?>? ValueChanged { get; set; }
                [Param] public bool Flag { get; set; }
                [Param] public System.Func<bool, System.Threading.Tasks.Task>? FlagChanged { get; set; }
                [Param] public System.Func<bool, System.Threading.Tasks.Task>? OnFlagChanged { get; set; }
            }
            """;
        const string page = """
            <StackPanel>
                <Box @bind-Value="_name" @bind:after="Recount()" />
                <Solo @bind="Other" />
                <Box @bind-Flag="_flag" @bind:after="_count++" />
                <TextBox @bind-Text="_draft" @bind:after="Recount" />
            </StackPanel>

            @code {
                [State] private string _name = "";
                [State] private string _draft = "";
                [State] private int _count;
                [State] private bool _flag;
                public string Other { get; set; } = "";
                private void Recount() { _count++; }
            }
            """;
        const string solo = """
            <TextBox Text="@Value" />

            @code {
                [Param] public string? Value { get; set; }
                [Param] public Action<string?>? ValueChanged { get; set; }
            }
            """;
        var run = Run(true, ("/src/Box.arazor", box), ("/src/Solo.arazor", solo), ("/src/Page.arazor", page));
        Assert.Empty(Errors(run));
        var code = Regex.Replace(run.Generated.Substring(run.Generated.IndexOf("/// <summary>Generated from Page.arazor", StringComparison.Ordinal)),
            @"^#line[^\n]*\n", "", RegexOptions.Multiline);

        // The value goes in as any bound attribute does...
        AssertCode(@"__s0\.Effect\(\(\) => \{ __c\d+\.Value = global::Arazor\.Runtime\.ArazorRuntime\.ToText\(_name\); \}, ""[^""]*""\);", code);
        // ...and comes back through the callback, whose parameters are as declared, the last one the new value. What
        // @bind:after says runs once the target was written: a method's name is called, statements end where they should.
        AssertCode(@"__c\d+\.ValueChanged = \(string\? __arzArg0\) => \{ _name = __arzArg0; Recount\(\); \};", code);
        // @bind alone: the one parameter that has a callback handing its value back.
        AssertCode(@"__c\d+\.ValueChanged = \(string\? __arzArg0\) => \{ Other = __arzArg0; \};", code);
        // A callback that returns a task: async, so that it can be waited for.
        AssertCode(@"__c\d+\.FlagChanged = async \(bool __arzArg0\) => \{ _flag = __arzArg0; _count\+\+; \};", code);
        // On a control too: after the value was read from it.
        AssertCode(@"__c\d+\.PropertyChanged \+= \(__arzSender, __arzArgs\) => \{ if \(__arzArgs\.Property == global::Avalonia\.Controls\.TextBox\.TextProperty\) \{ _draft = __c\d+\.Text; Recount\(\); \} \};", code);
    }

    [Fact]
    public void What_is_wrong_with_a_binding_on_a_component_is_said()
    {
        const string box = """
            <TextBox Text="@Value" />

            @code {
                [Param] public string? Value { get; set; }
                [Param] public int Other { get; set; }
                [Param] public Action<int>? OtherChanged { get; set; }
                [Param] public bool Picked { get; set; }
                [Param] public Action<bool>? OnPickedChanged { get; set; }
                [Param] public string? Title { get; set; }
                [Param] public Action<int>? TitleChanged { get; set; }
                [Param] public string? Note { get; set; }
                [Param] public System.Func<string?, bool>? NoteChanged { get; set; }
                [Param] public object? Tag { get; set; }
                [Param] public Action<object?>? TagChanged { get; set; }
            }
            """;
        const string code = "\n\n@code {\n    [State] private string _name = \"\";\n    [State] private int _count;\n}";

        Diagnostic One(string markup, string id, params string[] words)
        {
            var said = Assert.Single(Run(true, ("/src/Box.arazor", box), ("/src/Page.arazor", markup + code)).Diagnostics,
                diagnostic => diagnostic.Severity == DiagnosticSeverity.Error && diagnostic.Id == id);
            foreach (var word in words) Assert.Contains(word, said.GetMessage().ToString());
            return said;
        }

        // No callback handing the value back: said, with how to declare one.
        One("<Box @bind-Value=\"_name\" />", "ARZ0008", "ValueChanged", "OnValueChanged", "XxxChanged");
        // @bind alone, with more than one parameter to bind: which one has to be written.
        One("<Box @bind=\"_name\" />", "ARZ0008", "有几个可绑定的参数", "Other", "Picked");
        // A callback whose last parameter is not the parameter's type: it cannot hand the value back.
        One("<Box @bind-Title=\"_name\" />", "ARZ0008", "TitleChanged", "最后一个参数", "string?");
        // A callback that gives back something the target cannot take.
        One("<Box @bind-Tag=\"_name\" />", "ARZ0007", "object", "写不进目标", "string");
        // A value the parameter cannot take.
        One("<Box @bind-Picked=\"_name\" />", "ARZ0007", "string", "bool");
        // A callback that returns something: it is not one to hand a value back with.
        One("<Box @bind-Note=\"_name\" />", "ARZ0008", "NoteChanged", "void", "Task");
        // The event bound to is the component's own callback: there is nothing to choose.
        One("<Box @bind-Value=\"_name\" @bind:event=\"TextChanged\" />", "ARZ0002", "@bind:event");
        // @bind:after is of a binding.
        var loose = Assert.Single(Errors(Run(true, ("/src/Box.arazor", box), ("/src/Page.arazor", "<Box @bind:after=\"Recount()\" />" + code))));
        Assert.Contains("@bind:after", loose.GetMessage().ToString());

        // A component with nothing to bind: said too.
        var none = Assert.Single(Errors(Run(true, ("/src/Plain.arazor", "<TextBlock Text=\"a\" />"), ("/src/Page.arazor", "<Plain @bind=\"_name\" />" + code))));
        Assert.Contains("没有可绑定的参数", none.GetMessage().ToString());
    }

    [Fact]
    public void A_binding_between_two_types_goes_through_text_a_cast_a_type_test_or_a_converter()
    {
        const string page = """
            <StackPanel>
                <TextBox @bind-Text="_count" @bind:format="N0" />
                <TextBox @bind-Text="_when" @bind:format="yyyy-MM-dd" />
                <TextBox @bind-Text="_maybe" />
                <Slider @bind-Value="_count" />
                <ListBox ItemsSource="@_rows" @bind-SelectedItem="_pick" />
                <TextBox @bind-Text="_money" @bind:converter="MoneyConverter" />
            </StackPanel>
            @code {
                public readonly struct Money { public Money(decimal amount) => Amount = amount; public decimal Amount { get; } }
                public static class MoneyConverter
                {
                    public static string Convert(Money value) => value.Amount.ToString("0.00");
                    public static Money ConvertBack(string text) => new(decimal.Parse(text));
                }
                [State] private int _count;
                [State] private DateTime _when;
                [State] private int? _maybe;
                [State] private Item? _pick;
                public sealed class Item { }
                [State] private Money _money;
                private List<object> _rows = new();
            }
            """;
        var run = Run(true, ("/src/Page.arazor", page));
        Assert.Empty(Errors(run));
        var code = run.Generated;

        // Text: shown with the format, read back by the culture; while the control has the focus what was typed stays.
        AssertCode(@"var __arzShown = _count\.ToString\(""N0""\); if \(!__c\d+\.IsFocused\) __c\d+\.Text = __arzShown;", code);
        AssertCode(@"__c\d+\.LostFocus \+= \(__arzSender, __arzArgs\) => \{ __c\d+\.Text = _count\.ToString\(""N0""\); \};", code);
        AssertCode(@"if \(!global::Arazor\.Runtime\.Literals\.IsPartialNumber\(__c\d+\.Text\) && int\.TryParse\(__c\d+\.Text, global::System\.Globalization\.NumberStyles\.Any, global::System\.Globalization\.CultureInfo\.CurrentCulture, out var __arzParsed\)\) \{ _count = __arzParsed; \}", code);
        // A date reads by its format, and not by another one.
        AssertCode(@"global::System\.DateTime\.TryParseExact\(__c\d+\.Text, ""yyyy-MM-dd"", global::System\.Globalization\.CultureInfo\.CurrentCulture, global::System\.Globalization\.DateTimeStyles\.None, out var __arzParsed\)", code);
        // A nullable target is cleared by empty text.
        AssertCode(@"if \(string\.IsNullOrWhiteSpace\(__c\d+\.Text\)\) \{ _maybe = null; \} else if \(!global::Arazor\.Runtime\.Literals\.IsPartialNumber\(__c\d+\.Text\) && int\.TryParse", code);
        // A number read from a double is a cast.
        AssertCode(@"__c\d+\.ValueChanged \+= \(__arzSender, __arzArgs\) => \{ _count = \(int\)__c\d+\.Value; \};", code);
        // What an object holds: a type test, and no value clears a target that takes none.
        AssertCode(@"if \(__c\d+\.SelectedItem is global::[\w.]+\.Item __arzParsed\) \{ _pick = __arzParsed; \} else if \(__c\d+\.SelectedItem is null\) \{ _pick = null; \}", code);
        // The converter's two methods, and text it cannot read writes nothing.
        AssertCode(@"var __arzShown = global::[\w.]+\.MoneyConverter\.Convert\(_money\);", code);
        AssertCode(@"__c\d+\.LostFocus \+= \(__arzSender, __arzArgs\) => \{ __c\d+\.Text = global::[\w.]+\.MoneyConverter\.Convert\(_money\); \};", code);
        AssertCode(@"try \{ _money = global::[\w.]+\.MoneyConverter\.ConvertBack\(__c\d+\.Text\); \} catch \(global::System\.FormatException\) \{ \}", code);
    }

    [Fact]
    public void What_is_wrong_with_a_conversion_in_a_binding_is_said()
    {
        const string code = """

            @code {
                public readonly struct Money { public Money(decimal amount) => Amount = amount; public decimal Amount { get; } }
                public enum Kind { A, B }
                public static class Good
                {
                    public static string Convert(Money value) => value.Amount.ToString("0.00");
                    public static Money ConvertBack(string text) => new(decimal.Parse(text));
                }
                public static class NoBack { public static string Convert(Money value) => ""; }
                public static class NoForward { public static Money ConvertBack(string text) => default; }
                public static class WrongBack { public static string Convert(Money value) => ""; public static int ConvertBack(string text) => 0; }
                public static class WrongForward { public static int Convert(Money value) => 0; public static Money ConvertBack(string text) => default; }
                [State] private Money _money;
                [State] private int _count;
                [State] private bool _flag;
                [State] private Kind _kind;
                [State] private string _text = "";
            }
            """;

        Diagnostic One(string markup, string id, params string[] words)
        {
            var said = Assert.Single(Run(true, ("/src/Page.arazor", markup + code)).Diagnostics,
                diagnostic => diagnostic.Severity == DiagnosticSeverity.Error && diagnostic.Id == id);
            foreach (var word in words) Assert.Contains(word, said.GetMessage().ToString());
            return said;
        }

        // A format is for a binding with a string side, and only for a kind of text that has one.
        One("<CheckBox @bind-IsChecked=\"_flag\" @bind:format=\"N0\" />", "ARZ0002", "@bind:format", "string");
        One("<TextBox @bind-Text=\"_flag\" @bind:format=\"N0\" />", "ARZ0002", "bool", "枚举");
        One("<TextBox @bind-Text=\"_kind\" @bind:format=\"N0\" />", "ARZ0002", "枚举");
        // Format and converter both say how the text is: one of them.
        One("<TextBox @bind-Text=\"_money\" @bind:format=\"N0\" @bind:converter=\"Good\" />", "ARZ0002", "@bind:format", "@bind:converter");
        // A converter is a type with both methods, taking and returning what the binding is.
        One("<TextBox @bind-Text=\"_money\" @bind:converter=\"Missing\" />", "ARZ0005", "找不到类型", "Missing");
        One("<TextBox @bind-Text=\"_money\" @bind:converter=\"NoBack\" />", "ARZ0007", "ConvertBack");
        One("<TextBox @bind-Text=\"_money\" @bind:converter=\"NoForward\" />", "ARZ0007", "Convert");
        One("<TextBox @bind-Text=\"_money\" @bind:converter=\"WrongBack\" />", "ARZ0007", "ConvertBack", "int");
        One("<TextBox @bind-Text=\"_money\" @bind:converter=\"WrongForward\" />", "ARZ0007", "Convert", "int");
        // A value it cannot read is no error at compile time, but its methods still have to fit the types.
        One("<TextBox @bind-Text=\"_count\" @bind:converter=\"Good\" />", "ARZ0007", "Good", "Money");
        // The two are of a binding written on the same element, and need a value.
        var noBinding = Assert.Single(Run(true, ("/src/Page.arazor", "<TextBox @bind:format=\"N0\" />" + code)).Diagnostics,
            diagnostic => diagnostic.Severity == DiagnosticSeverity.Error && diagnostic.Id == "ARZ0002");
        Assert.Contains("@bind:format", noBinding.GetMessage().ToString());
        var noBindingConverter = Assert.Single(Run(true, ("/src/Page.arazor", "<TextBox @bind:converter=\"Good\" />" + code)).Diagnostics,
            diagnostic => diagnostic.Severity == DiagnosticSeverity.Error && diagnostic.Id == "ARZ0002");
        Assert.Contains("@bind:converter", noBindingConverter.GetMessage().ToString());
        One("<TextBox @bind-Text=\"_count\" @bind:format=\"\" />", "ARZ0002", "@bind:format", "格式字符串");
        One("<TextBox @bind-Text=\"_count\" @bind:converter=\"\" />", "ARZ0002", "@bind:converter", "类型名");
        One("<TextBox @bind-Text=\"_text\" @bind:nope=\"x\" />", "ARZ0002", "@bind:nope", "event", "after", "format", "converter");
    }

    [Fact]
    public void Inline_text_children_become_native_inline_objects_not_child_controls()
    {
        const string source = """
            @using Avalonia.Controls.Documents

            <StackPanel>
                <TextBlock>
                    <Run Text="hello" /><Bold><Run Text="@Name" /></Bold><Italic><Span><Run Text="nested" /></Span></Italic><LineBreak /><Underline><Run Text="under" /></Underline>
                </TextBlock>
            </StackPanel>

            @code { [State] public string Name { get; set; } = "world"; }
            """;

        var run = Run(true, ("/src/Inline.arazor", source));
        Assert.Empty(Errors(run));
        AssertCode(@"new global::Avalonia\.Controls\.Documents\.Run\(\)", run.Generated);
        AssertCode(@"new global::Avalonia\.Controls\.Documents\.Bold\(\)", run.Generated);
        AssertCode(@"new global::Avalonia\.Controls\.Documents\.Italic\(\)", run.Generated);
        AssertCode(@"new global::Avalonia\.Controls\.Documents\.LineBreak\(\)", run.Generated);
        AssertCode(@"\.Inlines\.Add\(", run.Generated);
        Assert.Contains(".Inlines.Add(", run.Generated);
    }

    [Fact]
    public void Inline_text_rejects_controls_and_inline_control_flow_with_a_real_diagnostic()
    {
        const string control = """
            @using Avalonia.Controls.Documents

            <TextBlock><Run Text="ok" /><Button Content="not inline" /></TextBlock>
            """;
        var controlError = Assert.Single(Errors(Run(true, ("/src/BadInline.arazor", control))));
        Assert.Equal("ARZ0002", controlError.Id);
        Assert.Contains("内联内容", controlError.GetMessage().ToString());

        const string flow = """
            @using Avalonia.Controls.Documents

            <TextBlock><Bold>@if (true) { <Run Text="x" /> }</Bold></TextBlock>
            """;
        var flowError = Assert.Single(Errors(Run(true, ("/src/BadInlineFlow.arazor", flow))));
        Assert.Equal("ARZ0002", flowError.Id);
        Assert.Contains("@if", flowError.GetMessage().ToString());
    }

    [Fact]
    public void Image_source_string_binding_uses_the_runtime_image_helper()
    {
        const string source = """
            <Image Source="@Path" />

            @code { [State] public string Path { get; set; } = ""; }
            """;
        var run = Run(true, ("/src/PathImage.arazor", source));
        Assert.Empty(Errors(run));
        AssertCode(@"\.Source = global::Arazor\.Runtime\.ArazorRuntime\.ToImageSource\(Path, typeof\(PathImage\)\.Assembly\);", run.Generated);
    }


    [Fact]
    public void An_image_path_made_of_parts_is_known_to_be_a_string()
    {
        // The expression is read in the body of a method, where a member on its own is this.Member to an operator.
        const string source = """
            <Image Source="@(Folder + "/logo.png")" />

            @code { [State] public string Folder { get; set; } = ""; }
            """;
        var run = Run(true, ("/src/PathImage.arazor", source));
        Assert.Empty(Errors(run));
        AssertCode("""\.Source = global::Arazor\.Runtime\.ArazorRuntime\.ToImageSource\(Folder \+ "/logo\.png", typeof\(PathImage\)\.Assembly\);""", run.Generated);
    }

    // --- a string expression given to a property of a type that has a literal form ---

    private const string StringStates = """

        @code {
            [State] public bool Failed { get; set; }
            [State] public string Tone { get; set; } = "#FF0000";
            [State] public string Pad { get; set; } = "8,4";
            [State] public string Radius { get; set; } = "4";
            [State] public string Column { get; set; } = "*,Auto";
            [State] public string Font { get; set; } = "Inter";
            [State] public string Data { get; set; } = "M 0,0 L 10,10";
            [State] public string Spin { get; set; } = "rotate(90deg)";
            [State] public string Spot { get; set; } = "4,8";
            [State] public string Delay { get; set; } = "0:0:0.3";
            [State] public string Locale { get; set; } = "zh-CN";
            [State] public global::Avalonia.Media.IBrush Brush { get; set; } = global::Avalonia.Media.Brushes.Red;
            [State] public int Count { get; set; }
        }
        """;

    /// <summary>A component whose parameters are of types a string is the literal form of, and no built-in control has a property of.</summary>
    private const string Badge = """
        <Border />

        @code {
            [Param] public global::Avalonia.Media.Color Tint { get; set; }
            [Param] public global::Avalonia.Point At { get; set; }
            [Param] public global::Avalonia.Media.Geometry Shape { get; set; }
            [Param] public global::Avalonia.Controls.GridLength Column { get; set; }
            [Param] public System.TimeSpan Delay { get; set; }
            [Param] public System.Globalization.CultureInfo Locale { get; set; }
        }
        """;

    [Theory]
    [InlineData("""<TextBlock Foreground="@(Failed ? "#EF4444" : "#22C55E")" />""",
        """global::Arazor\.Runtime\.Literals\.Brush\(\(Failed \? "#EF4444" : "#22C55E"\)\)""")]
    [InlineData("""<TextBlock Foreground="@Tone" />""", """Literals\.Brush\(\(Tone\)\)""")]
    [InlineData("""<Border Background="#@(Tone)" />""", """Literals\.Brush\(\("#" \+ \(Tone\)\)\)""")]
    [InlineData("""<Border Padding="@Pad" />""", """Literals\.Thickness\(\(Pad\)\)""")]
    [InlineData("""<Border CornerRadius="@Radius" />""", """Literals\.CornerRadius\(\(Radius\)\)""")]
    [InlineData("""<TextBlock FontFamily="@Font" />""", """new global::Avalonia\.Media\.FontFamily\(\(Font\)\)""")]
    [InlineData("""<Badge Shape="@Data" />""", """global::Avalonia\.Media\.Geometry\.Parse\(\(Data\)\)""")]
    [InlineData("""<TextBlock RenderTransform="@Spin" />""", """TransformOperations\.Parse\(\(Spin\)\)""")]
    [InlineData("""<Badge Tint="@Tone" />""", """Literals\.Color\(\(Tone\)\)""")]
    [InlineData("""<Badge At="@Spot" />""", """Literals\.Point\(\(Spot\)\)""")]
    [InlineData("""<Badge Column="@Column" />""", """Literals\.GridLength\(\(Column\)\)""")]
    [InlineData("""<Badge Delay="@Delay" />""", """global::System\.TimeSpan\.Parse\(\(Delay\), global::System\.Globalization\.CultureInfo\.InvariantCulture\)""")]
    [InlineData("""<Badge Locale="@Locale" />""", """new global::System\.Globalization\.CultureInfo\(\(Locale\)\)""")]
    public void A_string_expression_is_read_as_the_literal_form_of_the_property(string markup, string read)
    {
        var files = markup.Contains("<Badge", StringComparison.Ordinal)
            ? new[] { ("/src/Widgets/Badge.arazor", Badge), ("/src/Widgets/Host.arazor", markup + StringStates) }
            : new[] { ("/src/Widgets/Host.arazor", markup + StringStates) };
        var run = Run(true, files);
        Assert.Empty(Errors(run));
        AssertCode(read, run.Generated);
        Assert.Empty(CompiledErrors(files));
    }

    [Fact]
    public void A_string_written_out_whole_is_read_as_the_literal_it_is()
    {
        // The conditional of two colors makes a brush at run time; a color written out alone is made at compile time, as an attribute's is.
        var run = Run(true, ("/src/Host.arazor", """
            <StackPanel>
                <TextBlock Foreground="@(Failed ? "#EF4444" : "#22C55E")" />
                <TextBlock Foreground="@("#F00")" />
                <TextBlock Foreground="@("DodgerBlue")" />
                <Border Padding="@("8,4")" />
            </StackPanel>
            """ + StringStates));
        Assert.Empty(Errors(run));
        var generated = run.Generated;
        AssertCode("""Literals\.Brush\(\(Failed \? "#EF4444" : "#22C55E"\)\)""", generated);
        AssertCode("""Foreground = new global::Avalonia\.Media\.SolidColorBrush\(global::Avalonia\.Media\.Color\.FromArgb\(0xFF, 0xFF, 0x00, 0x00\)\)""", generated);
        AssertCode("""Foreground = global::Avalonia\.Media\.Brushes\.DodgerBlue""", generated);
        AssertCode("""Padding = new global::Avalonia\.Thickness\(8, 4\)""", generated);
        Assert.Empty(CompiledErrors(("/src/Host.arazor", """<StackPanel><TextBlock Foreground="@("#F00")" /><Border Padding="@("8,4")" /></StackPanel>""" + StringStates)));
    }

    [Fact]
    public void A_string_written_out_wrong_in_an_expression_is_said_by_the_generator()
    {
        (string Markup, string Said)[] wrong =
        [
            ("""<TextBlock Foreground="@(Failed ? "#22C5" : "#22C55E")" />""", "未知的画刷"),
            ("""<TextBlock Foreground="@(Failed ? "#22C55E" : "NotAColor")" />""", "未知的画刷"),
            ("""<TextBlock Foreground="@("#F00F00F00")" />""", "未知的画刷"),
            ("""<Border Padding="@(Failed ? "8" : "1,2,3")" />""", "数字"),
            ("""<Border Padding="@("a")" />""", "不是数字"),
        ];
        foreach (var (markup, said) in wrong)
        {
            var errors = Errors(Run(true, ("/src/Host.arazor", markup + StringStates)));
            var error = Assert.Single(errors);
            Assert.True(error.Id == "ARZ0007", markup + ": " + error);
            Assert.Contains(said, error.GetMessage().ToString(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void What_is_not_a_string_expression_is_left_as_it_was()
    {
        const string source = """
            <StackPanel>
                <TextBlock Foreground="@Brush" />
                <TextBlock Text="@(Failed ? "a" : "b")" />
                <ContentControl Content="@(Failed ? "a" : "b")" />
                <TextBlock Foreground="@(Count)" />
            </StackPanel>
            """ + StringStates;
        var run = Run(true, ("/src/Host.arazor", source));
        Assert.Empty(Errors(run)); // the generator has nothing to say: the C# compiler has.
        var generated = run.Generated;
        AssertCode("""Foreground = Brush;""", generated);
        AssertCode("""Text = global::Arazor\.Runtime\.ArazorRuntime\.ToText\(Failed \? "a" : "b"\)""", generated);
        AssertCode("""Content = Failed \? "a" : "b";""", generated);
        Assert.DoesNotContain("Literals.", generated, StringComparison.Ordinal);
        var error = Assert.Single(CompiledErrors(("/src/Host.arazor", source)));
        Assert.Contains("CS0029", error, StringComparison.Ordinal); // an int given to a brush
    }

    [Fact]
    public void A_string_expression_is_read_as_the_literal_form_in_a_rule_too()
    {
        const string source = """
            <StackPanel />

            @style {
                <TextBlock Classes="hint" Foreground="@(Tone)" />
            }
            """;
        var run = Run(true, ("/src/Host.arazor", source + StringStates));
        Assert.Empty(Errors(run));
        AssertCode(@"ForegroundProperty, global::Arazor\.Runtime\.Literals\.Brush\(\(Tone\)\)", run.Generated);
        Assert.Empty(CompiledErrors(("/src/Host.arazor", source + StringStates)));

        const string wrong = """
            <StackPanel />

            @style {
                <TextBlock Foreground="@(Failed ? "#12" : "#fff")" />
            }
            """;
        var error = Assert.Single(Errors(Run(true, ("/src/Host.arazor", wrong + StringStates))));
        Assert.Equal("ARZ0007", error.Id);
    }

    // --- @theme: the design variables of an application ---

    private const string ThemeSheet = """
        @theme {
            Surface: #FFFFFF;
            Ink: #0F172A
            Radius: 8;

            @dark {
                Surface: #0B1120;
                Ink: #F1F5F9;
            }
        }
        """;

    private const string ThemedBorder = "<StackPanel><Border Name=\"card\" Background=\"var(Surface)\" CornerRadius=\"var(Radius)\" /></StackPanel>";

    [Fact]
    public void A_theme_block_makes_a_style_sheet_that_says_what_its_variables_are()
    {
        var run = Run(true, ("/src/App/AppStyles.arazor", ThemeSheet));
        Assert.Empty(Errors(run));
        AssertCode(@"public sealed class AppStyles : global::Arazor\.Runtime\.StyleSheet", run.Generated);
        // Each variable once: its name, what it is, and what it is in the dark theme (null where that is not written).
        AssertCode("""__theme\(\("Surface", "#FFFFFF", "#0B1120"\), \("Ink", "#0F172A", "#F1F5F9"\), \("Radius", "8", null\)\);\s*Scope\.Effect""", run.Generated);
        Assert.Empty(CompiledErrors(("/src/App/AppStyles.arazor", ThemeSheet)));
    }

    [Fact]
    public void An_attribute_that_reads_a_design_variable_is_set_in_an_effect_and_set_again_when_the_theme_changes()
    {
        const string view = """
            <StackPanel>
                <Border Background="var(Surface)" CornerRadius="var(Radius)" />
                <TextBlock Text="var(Title)" />
            </StackPanel>
            """;
        var sheet = ThemeSheet.Replace("Radius: 8;", "Radius: 8;\n    Title: Hello;");
        (string Path, string Source)[] files = [("/src/App/AppStyles.arazor", sheet), ("/src/App/MainView.arazor", view)];
        var run = Run(true, files);
        Assert.Empty(Errors(run));
        var generated = run.Generated;
        // Not a literal made once: the value is read where an effect of the scope runs, as the literal of the property's type is.
        AssertCode("""__s0\.Effect\(\(\) => \{ __c\d+\.Background = global::Arazor\.Runtime\.ThemeVariables\.Value\("Surface", static __arzT => global::Arazor\.Runtime\.Literals\.Brush\(__arzT\)\); \}, "[^"]*"\);""", generated);
        AssertCode("""__c\d+\.CornerRadius = global::Arazor\.Runtime\.ThemeVariables\.Value\("Radius", static __arzT => global::Arazor\.Runtime\.Literals\.CornerRadius\(__arzT\)\)""", generated);
        AssertCode("""__c\d+\.Text = global::Arazor\.Runtime\.ArazorRuntime\.ToText\(global::Arazor\.Runtime\.ThemeVariables\.Value\("Title", static __arzT => __arzT\)\)""", generated);
        Assert.DoesNotContain("Literals.Brush(\"#FFFFFF\")", generated, StringComparison.Ordinal);
        Assert.Empty(CompiledErrors(files));
    }

    [Fact]
    public void A_design_variable_is_read_by_a_numeric_or_enum_property()
    {
        const string sheet = "@theme {\n    Width: 320;\n    Weight: Bold;\n    @dark {\n        Width: 200;\n        Weight: Light;\n    }\n}";
        const string view = "<StackPanel><Border Width=\"var(Width)\" /><TextBlock FontWeight=\"var(Weight)\" /></StackPanel>";
        (string Path, string Source)[] files = [("/src/App/AppStyles.arazor", sheet), ("/src/App/MainView.arazor", view)];
        var run = Run(true, files);
        Assert.Empty(Errors(run));
        AssertCode(@"\.Width = global::Arazor\.Runtime\.ThemeVariables\.Value\(""Width"", static __arzT => global::System\.Double\.Parse\(__arzT, global::System\.Globalization\.CultureInfo\.InvariantCulture\)\)", run.Generated);
        AssertCode(@"\.FontWeight = global::Arazor\.Runtime\.ThemeVariables\.Value\(""Weight"", static __arzT => global::System\.Enum\.Parse<global::Avalonia\.Media\.FontWeight>\(__arzT, true\)\)", run.Generated);
        Assert.Empty(CompiledErrors(files));

        // A number the theme says is not a number is said of that value, in the theme where it is written.
        var bad = sheet.Replace("Width: 200;", "Width: two hundred;");
        var said = Errors(Run(true, ("/src/App/AppStyles.arazor", bad), ("/src/App/MainView.arazor", view)));
        Assert.Contains(said, error => error.Id == "ARZ0007" && error.GetMessage().ToString().Contains("暗色值 'two hundred'"));
    }

    [Fact]
    public void A_rule_that_reads_a_design_variable_is_made_again_when_the_theme_changes()
    {
        const string view = """
            <StackPanel />

            @style {
                <Border Classes="card" Background="var(Surface)" />
            }
            """;
        (string Path, string Source)[] files = [("/src/App/AppStyles.arazor", ThemeSheet), ("/src/App/MainView.arazor", view)];
        var run = Run(true, files);
        Assert.Empty(Errors(run));
        AssertCode("""BackgroundProperty, global::Arazor\.Runtime\.ThemeVariables\.Value\("Surface", static __arzT => global::Arazor\.Runtime\.Literals\.Brush\(__arzT\)\)""", run.Generated);
        Assert.Empty(CompiledErrors(files));
    }

    [Fact]
    public void What_a_design_variable_is_checked_against_the_property_that_reads_it()
    {
        const string bad = "<StackPanel><Border CornerRadius=\"var(Surface)\" /></StackPanel>";
        var error = Assert.Single(Errors(Run(true, ("/src/App/AppStyles.arazor", ThemeSheet), ("/src/App/MainView.arazor", bad))));
        Assert.Equal("ARZ0007", error.Id);
        Assert.Contains("主题变量 'Surface'", error.GetMessage().ToString(), StringComparison.Ordinal);
        Assert.Contains("数字", error.GetMessage().ToString(), StringComparison.Ordinal);

        // The value of the dark theme is read too: one that cannot be read there is said there.
        var sheet = "@theme {\n    Pad: 8;\n    @dark {\n        Pad: eight;\n    }\n}";
        var dark = Assert.Single(Errors(Run(true, ("/src/App/AppStyles.arazor", sheet), ("/src/App/MainView.arazor", "<StackPanel><Border Padding=\"var(Pad)\" /></StackPanel>"))));
        Assert.Equal("ARZ0007", dark.Id);
        Assert.Contains("暗色值 'eight'", dark.GetMessage().ToString(), StringComparison.Ordinal);

        // A property with no literal form cannot read a variable; the text of a class name neither.
        const string neither = "<StackPanel><Slider Template=\"var(Radius)\" Classes=\"var(Radius)\" /></StackPanel>";
        var said = Errors(Run(true, ("/src/App/AppStyles.arazor", ThemeSheet), ("/src/App/MainView.arazor", neither)));
        Assert.Equal(2, said.Length);
        Assert.Contains(said, diagnostic => diagnostic.Id == "ARZ0007" && diagnostic.GetMessage().ToString().Contains("没有字面量形式"));
        Assert.Contains(said, diagnostic => diagnostic.Id == "ARZ0007" && diagnostic.GetMessage().ToString().Contains("Classes"));
    }

    [Fact]
    public void A_design_variable_no_theme_defines_is_said_once_a_theme_exists()
    {
        const string view = "<StackPanel><Border Background=\"var(Nowhere)\" /></StackPanel>";
        // With a theme in the compilation, a name it does not have is a warning: the theme may also be written in another project.
        var run = Run(true, ("/src/App/AppStyles.arazor", ThemeSheet), ("/src/App/MainView.arazor", view));
        Assert.Empty(Errors(run));
        var warning = Assert.Single(Warnings(run));
        Assert.Equal("ARZ0015", warning.Id);
        Assert.Contains("'Nowhere'", warning.GetMessage().ToString(), StringComparison.Ordinal);
        // Without any, nothing is said: the theme is somewhere else.
        Assert.Empty(Run(true, ("/src/App/MainView.arazor", view)).Diagnostics);
    }

    [Fact]
    public void A_class_no_rule_selects_is_said_with_what_the_rules_select_that_is_like_it()
    {
        const string sheet = "@style {\n    <Button Classes=\"primary\" Background=\"#2563EB\" />\n    <Border Classes=\"card\" Padding=\"16\" />\n}";
        // A class mistyped on an element the rule would select: a warning, with what the rules select that was meant; and
        // the rule in return, where it asks for the class no element writes.
        var typo = Run(true, ("/src/App/AppStyles.arazor", sheet), ("/src/App/MainView.arazor", "<StackPanel>\n    <Button Classes=\"primry\" />\n    <Border Classes=\"card\" />\n</StackPanel>"));
        var both = Warnings(typo);
        Assert.Equal(["ARZ0016", "ARZ0017"], both.Select(warning => warning.Id).OrderBy(id => id, StringComparer.Ordinal));
        var warning = both.Single(item => item.Id == "ARZ0016");
        Assert.Contains("'primry'", warning.GetMessage().ToString(), StringComparison.Ordinal);
        Assert.Contains("'primary'", warning.GetMessage().ToString(), StringComparison.Ordinal);
        Assert.Equal(("/src/App/MainView.arazor", 1), (warning.Location.GetLineSpan().Path, warning.Location.GetLineSpan().StartLinePosition.Line));
        var rule = both.Single(item => item.Id == "ARZ0017");
        Assert.Contains("'primary'", rule.GetMessage().ToString(), StringComparison.Ordinal);
        Assert.Contains("'primry'", rule.GetMessage().ToString(), StringComparison.Ordinal);
        Assert.Equal(("/src/App/AppStyles.arazor", 1), (rule.Location.GetLineSpan().Path, rule.Location.GetLineSpan().StartLinePosition.Line));

        // A rule for a base type selects what is derived from it.
        Assert.Empty(Warnings(Run(true, ("/src/App/AppStyles.arazor", "@style {\n    <Decorator Classes=\"card\" Padding=\"4\" />\n}"), ("/src/App/MainView.arazor", "<Border Classes=\"card\" />"))).Concat(Errors(Run(true, ("/src/App/AppStyles.arazor", "@style {\n    <Decorator Classes=\"card\" Padding=\"4\" />\n}"), ("/src/App/MainView.arazor", "<Border Classes=\"card\" />")))));

        // A class rules ask for, none of them for this element's type: said so, with the types they select. The rules
        // that would select the element are asked first for what was meant: a near class of another type is said after.
        var otherType = Run(true, ("/src/App/AppStyles.arazor", sheet), ("/src/App/MainView.arazor", "<StackPanel>\n    <Button Classes=\"primary\" />\n    <TextBlock Classes=\"card\" />\n    <TextBlock Classes=\"crad\" />\n</StackPanel>"));
        Assert.Equal(
            ["类名 'card' 的规则选的都是 Border，没有一条选 TextBlock：规则的类型写错了，或者这个元素不该写它", "类名 'crad' 没有哪条 @style 规则选中它（是不是 'card'？）：类名写错了"],
            Warnings(otherType).Select(item => item.GetMessage().ToString()).OrderBy(message => message, StringComparer.Ordinal));
        Assert.All(Warnings(otherType), item => Assert.Equal(2 + (item.GetMessage().ToString().Contains("crad") ? 1 : 0), item.Location.GetLineSpan().StartLinePosition.Line));
        // A rule whose type is not known is taken to select anything.
        Assert.Empty(Warnings(Run(true, ("/src/App/AppStyles.arazor", "@style {\n    <NoSuch Classes=\"card\" Padding=\"4\" />\n}"), ("/src/App/MainView.arazor", "<TextBlock Classes=\"card\" />"))));

        // A class no rule asks for, nor one near it: a mark the code finds the control by, or rules in XAML or another
        // project — nothing is said. Nor where no rule asks for any class, nor without types.
        Assert.Empty(Warnings(Run(true, ("/src/App/AppStyles.arazor", sheet), ("/src/App/MainView.arazor", "<StackPanel Classes=\"card-stack\" />"))));
        Assert.Empty(Run(true, ("/src/App/MainView.arazor", "<Button Classes=\"primary\" />")).Diagnostics);
        Assert.Empty(Run(true, ("/src/App/AppStyles.arazor", "@style {\n    <Button Background=\"#2563EB\" />\n}"), ("/src/App/MainView.arazor", "<Button Classes=\"primary\" />")).Diagnostics);
        Assert.Empty(Run(false, ("/src/App/MainView.arazor", "<Button Classes=\"primry\" />")).Diagnostics);
    }

    [Fact]
    public void A_rule_whose_class_no_element_writes_is_said_only_where_an_element_writes_one_near_it()
    {
        const string sheet = "@style {\n    <Button Classes=\"primary\" Background=\"#2563EB\" />\n    <Border Classes=\"card\" Padding=\"16\" @template>\n        <TextBlock Classes=\"muted\" Foreground=\"Gray\" />\n    </Border>\n    <TextBlock Classes=\"gone\" FontWeight=\"Light\" />\n}";
        // The rule asks for "primary", an element writes "primry": said where the rule asks for it. "card" is written as a
        // string in the code of the view: not said. "gone" is written nowhere, and nothing near it is either: a rule for
        // XAML or for another project, not said.
        const string view = "<StackPanel>\n    <Button Classes=\"primry\" />\n    <TextBlock Classes=\"muted\" />\n</StackPanel>\n\n@code {\n    private const string Card = \"card\";\n}\n";
        var run = Run(true, ("/src/App/AppStyles.arazor", sheet), ("/src/App/MainView.arazor", view));
        var warning = Assert.Single(Warnings(run), item => item.Id == "ARZ0017");
        Assert.Contains("'primary'", warning.GetMessage().ToString(), StringComparison.Ordinal);
        Assert.Contains("'primry'", warning.GetMessage().ToString(), StringComparison.Ordinal);
        Assert.Equal("/src/App/AppStyles.arazor", warning.Location.GetLineSpan().Path);
        Assert.Equal(1, warning.Location.GetLineSpan().StartLinePosition.Line);

        // "primary" written as a string in a C# file of the project — a class the code adds: the rule is left alone; the
        // element is said of as before.
        var generator = new ArazorGenerator();
        var compilation = CSharpCompilation.Create("ArazorGeneratorTest",
            new[]
            {
                CSharpSyntaxTree.ParseText("// anchor: gives the compilation parse options", ParseOptions, cancellationToken: TestContext.Current.CancellationToken),
                CSharpSyntaxTree.ParseText("namespace App; public static class Theme { public const string Primary = \"primary\"; }", ParseOptions, cancellationToken: TestContext.Current.CancellationToken),
            },
            References());
        var driver = CSharpGeneratorDriver.Create(new[] { generator.AsSourceGenerator() },
            additionalTexts: new InMemoryAdditionalText[] { new("/src/App/AppStyles.arazor", sheet), new("/src/App/MainView.arazor", view) }, parseOptions: ParseOptions);
        var said = driver.RunGenerators(compilation, TestContext.Current.CancellationToken).GetRunResult().Diagnostics;
        Assert.DoesNotContain(said, diagnostic => diagnostic.Id == "ARZ0017");
        Assert.Contains(said, diagnostic => diagnostic.Id == "ARZ0016" && diagnostic.GetMessage().ToString().Contains("primry", StringComparison.Ordinal));

        // A style sheet alone is there for other projects to use: nothing is said.
        Assert.Empty(Run(true, ("/src/App/AppStyles.arazor", sheet)).Diagnostics);
    }

    [Fact]
    public void What_a_theme_block_cannot_say_is_said_of_it()
    {
        // A theme belongs to a style sheet: a view reads its variables, it does not define them.
        var inView = Assert.Single(Errors(Run(true, ("/src/MainView.arazor", "<StackPanel />\n\n@theme {\n    Surface: #FFF;\n}\n"))));
        Assert.Equal("ARZ0015", inView.Id);
        var twoRoots = Errors(Run(true, ("/src/MainView.arazor", "@theme {\n    Surface: #FFF;\n}\n\n<TextBlock />\n<TextBlock />")));
        Assert.Contains(twoRoots, diagnostic => diagnostic.Id == "ARZ0003");

        // Twice in one file; twice for one theme; a value in @dark alone.
        var twice = Errors(Run(true, ("/src/App/AppStyles.arazor", "@theme {\n    A: 1;\n}\n@theme {\n    B: 2;\n}\n")));
        Assert.Equal("ARZ0002", Assert.Single(twice).Id);
        var repeated = Assert.Single(Errors(Run(true, ("/src/App/AppStyles.arazor", "@theme {\n    A: 1;\n    A: 2;\n}"))));
        Assert.Equal("ARZ0002", repeated.Id);
        Assert.Contains("2 行", repeated.GetMessage().ToString(), StringComparison.Ordinal);
        var darkAlone = Run(true, ("/src/App/AppStyles.arazor", "@theme {\n    A: 1;\n    @dark {\n        B: 2;\n    }\n}"));
        Assert.Equal("ARZ0015", Assert.Single(Warnings(darkAlone).Concat(Errors(darkAlone))).Id);

        // Lines that do not read are said where they are; the rest of the block is read all the same.
        var lines = Run(true, ("/src/App/AppStyles.arazor", "@theme {\n    A: 1;\n    broken\n    B\n    C:;\n    @dark {\n        A\n    }\n}"));
        var unreadable = lines.Diagnostics.ToList();
        Assert.Equal(4, unreadable.Count);
        foreach (var diagnostic in unreadable.Take(4)) Assert.Equal("ARZ0001", diagnostic.Id);

        var unclosed = Assert.Single(Errors(Run(true, ("/src/App/AppStyles.arazor", "@theme {\n    A: 1;\n"))));
        Assert.Equal("ARZ0001", unclosed.Id);
        Assert.Equal("ARZ0001", Assert.Single(Errors(Run(true, ("/src/App/AppStyles.arazor", "@theme {\n    @light {\n        A: 1;\n    }\n}")))).Id);
        // In markup, "@theme {" is a block of the top level of the file, and is said so.
        var inMarkup = Assert.Single(Errors(Run(true, ("/src/MainView.arazor", "<StackPanel>\n    @theme {\n        A: 1;\n    }\n</StackPanel>"))));
        Assert.Equal("ARZ0001", inMarkup.Id);
    }

    // --- @style ---

    private const string StyledSample = """
        <StackPanel>
            <Button Classes="primary" Content="Save" />
            <Border Classes="card"><TextBlock Classes="title" Text="Title" /></Border>
        </StackPanel>

        @style {
            <Button Classes="primary" Background="#2563EB" Padding="16,6" />
            <Button Classes="primary:pointerover" Background="@(Accent)" />
            <Border Classes="card">
                <TextBlock Classes="title" FontWeight="Bold" FontSize="16" />
                <StackPanel @child>
                    <TextBlock Classes="hint" Foreground="@(Muted)" />
                </StackPanel>
            </Border>
            <Button @template>
                <Border Name="PART_BorderElement" CornerRadius="6" />
            </Button>
            <Border Grid.Row="1" />
        }

        @code {
            [State] private global::Avalonia.Media.IBrush Accent = global::Avalonia.Media.Brushes.Red;
            [State] private global::Avalonia.Media.IBrush Muted = global::Avalonia.Media.Brushes.Gray;
        }
        """;

    private const string Selector = @"global::Avalonia\.Styling\.Selectors";
    private const string Setter = @"global::Arazor\.Runtime\.ArazorRuntime\.Setter<";

    /// <summary>The emitted code compiled as the library it becomes: what the C# compiler says of it, errors only.</summary>
    private static string[] CompiledErrors(params (string Path, string Source)[] files)
    {
        var (compilation, result) = RunDriver(References(), files);
        var trees = result.Results[0].GeneratedSources.Select(generated => generated.SyntaxTree);
        return compilation.WithOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
            .AddSyntaxTrees(trees).GetDiagnostics(TestContext.Current.CancellationToken)
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).Select(diagnostic => diagnostic.ToString()).ToArray();
    }

    [Fact]
    public void A_rule_is_a_style_of_its_tag_narrowed_by_its_classes_shown_from_inside_an_effect()
    {
        var run = Run(true, ("/src/Widgets/Save.arazor", StyledSample));
        Assert.Empty(Errors(run));
        var generated = run.Generated;

        // The rules are shown on the component from inside an effect of its scope: one made from what it read is made anew.
        AssertCode(@"__s0\.Effect\(\(\) =>\s*\{", generated);
        AssertCode(@"__styles\(__arzRule\d+(, __arzRule\d+)*\);\s*\}, ""[^""]*\.@style""\);", generated);

        // The tag is the type, Classes narrows it, and every other attribute is a setter typed by the property: the literal
        // converted as an attribute's is, the expression as it was written.
        const string background = Setter + @"global::Avalonia\.Media\.IBrush\?>\(global::Avalonia\.Controls\.Primitives\.TemplatedControl\.BackgroundProperty, ";
        AssertCode(@"var __arzRule\d+ = new global::Avalonia\.Styling\.Style\(__arzS => " + Selector + @"\.Class\(" + Selector + @"\.Is<global::Avalonia\.Controls\.Button>\(__arzS\), ""primary""\)\) \{ Setters = \{ "
                   + background + @"new global::Avalonia\.Media\.SolidColorBrush\(global::Avalonia\.Media\.Color\.FromArgb\(0xFF, 0x25, 0x63, 0xEB\)\)\), "
                   + Setter + @"global::Avalonia\.Thickness>\(global::Avalonia\.Controls\.Primitives\.TemplatedControl\.PaddingProperty, new global::Avalonia\.Thickness\(16, 6\)\) \} \};", generated);
        // "primary:pointerover": a pseudo-class behind a name, as the selector takes it.
        AssertCode(Selector + @"\.Class\(" + Selector + @"\.Class\(" + Selector + @"\.Is<global::Avalonia\.Controls\.Button>\(__arzS\), ""primary""\), "":pointerover""\)\) \{ Setters = \{ " + background + @"Accent\) \} \};", generated);

        // What is nested is selected below what it lies in; by @child on the rule around, right in it.
        const string card = Selector + @"\.Class\(" + Selector + @"\.Is<global::Avalonia\.Controls\.Border>\(__arzS\), ""card""\)";
        AssertCode(Selector + @"\.Class\(" + Selector + @"\.Is<global::Avalonia\.Controls\.TextBlock>\(" + Selector + @"\.Descendant\(" + card + @"\)\), ""title""\)\)", generated);
        AssertCode(Selector + @"\.Class\(" + Selector + @"\.Is<global::Avalonia\.Controls\.TextBlock>\(" + Selector + @"\.Child\("
                   + Selector + @"\.Is<global::Avalonia\.Controls\.StackPanel>\(" + Selector + @"\.Descendant\(" + card + @"\)\)\)\), ""hint""\)\)", generated);

        // By @template, in the template of what the rule around selects; Name is part of the selector there, not a setter.
        AssertCode(Selector + @"\.Name\(" + Selector + @"\.Is<global::Avalonia\.Controls\.Border>\(" + Selector + @"\.Template\(" + Selector + @"\.Is<global::Avalonia\.Controls\.Button>\(__arzS\)\)\), ""PART_BorderElement""\)", generated);

        // An attached property goes by its key like any other; a rule without Classes selects every control of its type.
        AssertCode(Setter + @"int>\(global::Avalonia\.Controls\.Grid\.RowProperty, 1\)", generated);
        AssertCode(@"new global::Avalonia\.Styling\.Style\(__arzS => " + Selector + @"\.Is<global::Avalonia\.Controls\.Border>\(__arzS\)\)", generated);
        Assert.Empty(CompiledErrors(("/src/Widgets/Save.arazor", StyledSample)));
    }

    [Fact]
    public void A_rule_expression_has_to_be_of_the_property_type_for_the_project_to_build()
    {
        const string source = """
            <Border />

            @style {
                <TextBlock Foreground="@(Count)" />
            }

            @code { [State] public int Count { get; set; } = 0; }
            """;
        var run = Run(true, ("/src/Typed.arazor", source));
        Assert.Empty(Errors(run)); // the generator has nothing to say: the C# compiler has.
        var error = Assert.Single(CompiledErrors(("/src/Typed.arazor", source)));
        Assert.StartsWith("/src/Typed.arazor(4,", error, StringComparison.Ordinal); // said of the rule, where it is written
        Assert.Contains("CS1503", error, StringComparison.Ordinal);
    }

    [Fact]
    public void What_is_no_part_of_a_rule_is_said_so()
    {
        const string head = "<StackPanel />\n\n@style {\n";
        const string tail = "\n}\n";
        (string Rule, string Said)[] notRules =
        [
            ("<Button>Save</Button>", "只能写规则"),
            ("save", "只能写规则"),
            ("<Button @onClick=\"Go\" />", "@onClick"),
            ("<TextBox @bind-Text=\"Draft\" />", "@bind-Text"),
            ("<Button @ref=\"Go\" />", "@ref"),
            ("<Button @autofocus />", "@autofocus"),
            ("<Button Classes=\"@(Name)\" />", "算出来的"),
            ("<Button />", "没有设置任何属性"),
            ("<Button @child />", "没有嵌套的规则"),
            ("<Button @child @template><Border Background=\"Red\" /></Button>", "只能写一个"),
            ("<Button @template=\"Row\"><Border Background=\"Red\" /></Button>", "不能写 @template"),
            ("@if (true) { <Border Background=\"Red\" /> }", "只能写规则"),
        ];
        foreach (var (rule, said) in notRules)
        {
            var errors = Errors(Run(true, ("/src/Bad.arazor", head + rule + tail)));
            Assert.True(errors.Length == 1, rule + ": " + string.Join("; ", errors.Select(error => error.ToString())));
            var error = errors[0];
            Assert.True(error.Id == "ARZ0010", rule + ": " + error);
            Assert.Contains(said, error.GetMessage().ToString(), StringComparison.Ordinal);
        }

        // The property of a rule is looked for as an attribute's is, and its literal is converted as an attribute's.
        Assert.Contains(Errors(Run(true, ("/src/Bad.arazor", head + "<Button NoSuch=\"1\" />" + tail))), diagnostic => diagnostic.Id == "ARZ0006");
        Assert.Contains(Errors(Run(true, ("/src/Bad.arazor", head + "<Button Background=\"not a brush\" />" + tail))), diagnostic => diagnostic.Id == "ARZ0007");
        Assert.Contains(Errors(Run(true, ("/src/Bad.arazor", head + "<Button Classes=\"a b!\" />" + tail))), diagnostic => diagnostic.Id == "ARZ0007"); // no class name
        Assert.Contains(Errors(Run(true, ("/src/Bad.arazor", head + "<NoSuchControl Background=\"Red\" />" + tail))), diagnostic => diagnostic.Id == "ARZ0005");
    }

    [Fact]
    public void A_property_that_is_no_style_property_cannot_be_set_in_a_rule()
    {
        const string kid = "<StackPanel />\n\n@code { [State] public int Step { get; set; } = 1; }\n";
        var run = Run(true,
            ("/src/Kid.arazor", kid),
            ("/src/Host.arazor", "<StackPanel />\n\n@style {\n    <Kid Step=\"5\" />\n}\n"));
        var error = Assert.Single(Errors(run));
        Assert.Equal("ARZ0011", error.Id);
        Assert.Contains("Step", error.GetMessage().ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_file_with_a_style_block_and_no_markup_is_a_style_sheet()
    {
        const string sheet = "@accessibility internal\n@namespace App\n\n@style {\n    <Button Classes=\"pill\" Background=\"Red\" />\n    <Button Classes=\"pill\" Background=\"Blue\" />\n}\n";
        var run = Run(true, ("/src/AppStyles.arazor", sheet));
        Assert.Empty(Errors(run));
        var generated = run.Generated;

        // A class of StyleSheet, a new type under hot reload: the instance in its host is filled from it.
        AssertCode(@"internal sealed class AppStyles : global::Arazor\.Runtime\.StyleSheet", generated);
        AssertCode(@"\[global::System\.Runtime\.CompilerServices\.CreateNewOnMetadataUpdate\]", generated);
        Assert.DoesNotContain("__arzUnparsed", generated);
        AssertCode(@"protected override void Fill\(\)\s*\{\s*Scope\.Effect\(\(\) =>\s*\{", generated);
        AssertCode(@"__show\(__arzRule\d+, __arzRule\d+\);\s*\}, ""[^""]*\.@style""\);\s*\}", generated);
        Assert.Empty(CompiledErrors(("/src/AppStyles.arazor", sheet)));
    }

    [Fact]
    public void A_style_sheet_file_cannot_have_code()
    {
        var error = Assert.Single(Errors(Run(true, ("/src/AppStyles.arazor", "@style { <Button Background=\"Red\" /> }\n\n@code { }\n"))));
        Assert.Equal("ARZ0012", error.Id);
    }

    [Fact]
    public void A_style_block_is_the_file_s_once_and_at_its_top()
    {
        const string twice = "<StackPanel />\n\n@style { <Button Background=\"Red\" /> }\n\n@style { <Border Background=\"Red\" /> }\n";
        var second = Assert.Single(Errors(Run(true, ("/src/Twice.arazor", twice))));
        Assert.Equal("ARZ0002", second.Id);
        var (document, diagnostics) = ArzParser.Parse(twice, "/src/Twice.arazor");
        var said = Assert.Single(diagnostics);
        Assert.Equal("ARZ0002", said.Id);
        Assert.Equal(twice.IndexOf("@style", twice.IndexOf("@style", StringComparison.Ordinal) + 1, StringComparison.Ordinal), said.Offset); // said of the second
        Assert.Single(document.Styles); // what the second block says is not kept

        var nested = Assert.Single(Errors(Run(true, ("/src/Nested.arazor", "<StackPanel>\n    @style { <Button /> }\n</StackPanel>"))));
        Assert.Equal("ARZ0001", nested.Id);

        // "@style" as anything but a block is an expression, as before: a state may be named so.
        var expression = Run(true, ("/src/Named.arazor", "<TextBlock Text=\"@style\" />\n\n@code { [State] public string style = \"x\"; }\n"));
        Assert.Empty(Errors(expression));
        AssertCode(@"__c\d+\.Text = global::Arazor\.Runtime\.ArazorRuntime\.ToText\(style\);", expression.Generated);
    }

    [Fact]
    public void A_rule_that_does_not_read_is_said_so_and_the_rest_of_the_file_is_kept()
    {
        // A tag that never closes, a value without its quote: said of where they are. The view before it stays, and
        // the file is still read behind the block.
        const string broken = "<StackPanel />\n\n@style {\n    <Button Classes=\"primary\" Background=\"Red\">\n}\n\n@code { }\n";
        var (document, diagnostics) = ArzParser.Parse(broken, "/src/Broken.arazor");
        var said = Assert.Single(diagnostics);
        Assert.Equal("ARZ0001", said.Id);
        Assert.Equal("StackPanel", document.Root?.Tag);
        Assert.Empty(document.Styles);
        var run = Run(true, ("/src/Broken.arazor", broken));
        Assert.Contains(Errors(run), diagnostic => diagnostic.Id == "ARZ0001");
        AssertCode(@"var __c\d+ = new global::Avalonia\.Controls\.StackPanel\(\);", run.Generated); // the view was not lost with the rule

        // A style sheet whose rule does not read is a style sheet still: what it is made into can be added where styles go.
        const string sheet = "@style {\n    <Button Background=\"Red>\n}\n";
        var (sheetDocument, sheetDiagnostics) = ArzParser.Parse(sheet, "/src/AppStyles.arazor");
        Assert.Single(sheetDiagnostics);
        Assert.True(sheetDocument.IsStyleSheet);
        Assert.Empty(sheetDocument.Styles);
    }

    [Fact]
    public void Where_there_are_no_types_a_style_block_cannot_be_compiled_and_says_so()
    {
        var run = Run(false, ("/src/NoTypes.arazor", StyledSample));
        var error = Assert.Single(Errors(run), diagnostic => diagnostic.Id == "ARZ0005" && diagnostic.Location.GetLineSpan().StartLinePosition.Line == 5);
        AssertCode(@"__styles\(\);", run.Generated);
    }

    // --- stores ---

    private const string StoreSample = """
        @code {
            [State] public int Count { get; set; }
            [Derived] public int Doubled => Count * 2;
            [Effect] void Observe() { }
            public void Add() => Count++;
        }
        """;

    [Fact]
    public void A_file_with_only_code_is_a_store_a_reactive_class_with_no_view()
    {
        var (document, diagnostics) = ArzParser.Parse(StoreSample, "/src/CounterStore.arazor");
        Assert.True(document.IsStore);
        Assert.Null(document.Root);
        Assert.Empty(diagnostics);

        // With types and without: what a store is made into needs none.
        foreach (var withTypes in new[] { true, false })
        {
            var run = Run(withTypes, ("/src/CounterStore.arazor", StoreSample));
            Assert.Empty(Errors(run));

            var generated = run.Generated;
            AssertCode(@"public partial class CounterStore : global::Arazor\.Runtime\.ArazorStore", generated);
            AssertCode(@"private readonly global::Arazor\.Runtime\.Signal<int> __sig_Count = new\(default\(int\), ""[^""]*\."" \+ nameof\(Count\)\);", generated);
            AssertCode(@"public int Count \{ get => __sig_Count\.Value; set => __sig_Count\.Value = value; \}", generated);
            AssertCode(@"public int Doubled => \(__d_Doubled \?\?= this\.Scope\.Own\(", generated);
            // The [Effect] methods are started by the constructor of the base class; that is all the file has beyond its members.
            AssertCode(@"protected override void __effects\(\)\s*\{\s*var __s0 = this\.Scope;\s*__s0\.Effect\(Observe, ""[^""]*\."" \+ nameof\(Observe\)\);\s*\}", generated);
            Assert.DoesNotContain("ArazorComponent", generated);
            Assert.DoesNotContain("CreateNewOnMetadataUpdate", generated);
            Assert.DoesNotContain("__arzVersion", generated);
            Assert.DoesNotContain(" Build()", generated);
        }

        // No [Effect] method: nothing to override.
        var plain = Run(true, ("/src/Plain.arazor", "@code { public int Count; }\n"));
        Assert.Empty(Errors(plain));
        Assert.DoesNotContain("__effects", plain.Generated);
    }

    [Fact]
    public void A_file_with_nothing_in_it_or_with_directives_only_is_no_store()
    {
        foreach (var source in new[] { "", "   \n", "@using System\n", "@namespace App\n" })
        {
            var said = Assert.Single(Errors(Run(true, ("/src/Empty.arazor", source))), diagnostic => diagnostic.Id == "ARZ0003");
            Assert.Equal(0, said.Location.GetLineSpan().StartLinePosition.Line);
        }

        // Markup at the top that is not one root element: a component that lacks its root, as ever.
        const string rootless = "@if (On) {\n    <TextBlock />\n}\n\n@code { [State] public bool On { get; set; } }\n";
        var rootlessRun = Run(true, ("/src/Rootless.arazor", rootless));
        Assert.Contains(Errors(rootlessRun), diagnostic => diagnostic.Id == "ARZ0003");
        Assert.DoesNotContain("ArazorStore", rootlessRun.Generated);
    }

    [Fact]
    public void A_component_sees_the_store_of_the_same_build()
    {
        const string page = "<StackPanel>\n    <Button @onClick=\"@(() => Counter.Add())\" />\n</StackPanel>\n\n@code { public CounterStore Counter { get; } = new(); }\n";
        var (compilation, result) = RunDriver(References(),
            ("/src/CounterStore.arazor", StoreSample),
            ("/src/Page.arazor", page));
        Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

        // What both are made into is one program: the page's code names the store's class.
        var trees = result.Results[0].GeneratedSources.Select(generated => generated.SyntaxTree);
        var errors = compilation.WithOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
            .AddSyntaxTrees(trees).GetDiagnostics(TestContext.Current.CancellationToken)
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).Select(diagnostic => diagnostic.ToString()).ToArray();
        Assert.Empty(errors);
    }

    [Fact]
    public void A_parameter_in_a_store_is_said_to_belong_to_a_component_and_still_holds_state()
    {
        var run = Run(true, ("/src/CounterStore.arazor", "@code {\n    [Param] public int Step { get; set; }\n}\n"));

        var said = Assert.Single(Errors(run), diagnostic => diagnostic.Id == "ARZ0004");
        Assert.Equal(1, said.Location.GetLineSpan().StartLinePosition.Line);
        AssertCode(@"private readonly global::Arazor\.Runtime\.Signal<int> __sig_Step = new\(default\(int\), ""[^""]*\."" \+ nameof\(Step\)\);", run.Generated);
    }

    // --- [Provide], [Context], [Shortcut] ---

    private const string Offering = "<StackPanel />\n\n@code {\n    [Provide] [State] public CounterStore Session { get; set; } = new();\n    [Provide] public string? Title { get; } = \"x\";\n}\n";

    private const string Taking = "<TextBlock />\n\n@code {\n    [Context] private CounterStore _session = null!;\n    [Context] private string? _title;\n    [Context] private int _fallback = 7;\n" +
                                  "    [Shortcut(\"Ctrl+S\")] void Save() { }\n    [Shortcut(\"ctrl+shift+k\")] async System.Threading.Tasks.Task Later() { await System.Threading.Tasks.Task.Yield(); }\n    [Shortcut(\"F7\")] void Bare() { }\n}\n";

    [Fact]
    public void Provide_context_and_shortcut_are_compiled_into_the_build()
    {
        (string Path, string Source)[] files = [("/src/CounterStore.arazor", StoreSample), ("/src/Page.arazor", Offering), ("/src/Child.arazor", Taking)];
        var run = Run(true, files);
        Assert.Empty(Errors(run));

        var generated = run.Generated;
        // What is offered: for each type, the member as it is now — the state through its property, the "?" left out of typeof.
        AssertCode(@"protected override bool __provides\(global::System\.Type type, out object\? value\)\s*\{\s*" +
                   @"if \(type == typeof\(CounterStore\)\) \{ value = Session; return true; \}\s*if \(type == typeof\(string\)\) \{ value = Title; return true; \}\s*" +
                   @"value = null;\s*return false;\s*\}", generated);
        // What is taken: at the start of the build, once; a nullable type is asked for, another one demanded. Then each is
        // followed: an effect asks again, and writes what is offered where it is not what the member has (read without being
        // followed itself) — named by its member.
        const string asked = @"global::Arazor\.Runtime\.ArazorRuntime\.ContextOf\(this, typeof\(CounterStore\), true\)";
        AssertCode(@"var __s0 = this\.Scope;\s*__sig__session\.Value = \(CounterStore\)" + asked + @"!;\s*" +
                   @"__s0\.Effect\(\(\) => \{ var __now = " + asked + @"; if \(!global::System\.Object\.Equals\(__sig__session\.Peek\(\), __now\)\) __sig__session\.Value = \(CounterStore\)__now!; \}, " +
                   @"""[A-Za-z_]+\."" \+ nameof\(_session\)\);\s*" +
                   @"if \(global::Arazor\.Runtime\.ArazorRuntime\.ContextOf\(this, typeof\(string\), false\) is \{ \} __ctx\) __sig__title\.Value = \(string\?\)__ctx;\s*" +
                   @"__s0\.Effect\(\(\) => \{ var __now = global::Arazor\.Runtime\.ArazorRuntime\.ContextOf\(this, typeof\(string\), false\); if \(!global::System\.Object\.Equals\(__sig__title\.Peek\(\), __now\)\) __sig__title\.Value = \(string\?\)__now; \}, ""[A-Za-z_]+\."" \+ nameof\(_title\)\);\s*" +
                   @"__sig__fallback\.Value = \(int\)global::Arazor\.Runtime\.ArazorRuntime\.ContextOf\(this, typeof\(int\), true\)!;\s*" +
                   @"__s0\.Effect\(\(\) => \{ var __now = global::Arazor\.Runtime\.ArazorRuntime\.ContextOf\(this, typeof\(int\), true\); if \(!global::System\.Object\.Equals\(__sig__fallback\.Peek\(\), __now\)\) __sig__fallback\.Value = \(int\)__now!; \}, ""[A-Za-z_]+\."" \+ nameof\(_fallback\)\);", generated);
        // The gestures, read here: a key and its modifiers whatever the way they were written, nothing parsed at run time.
        AssertCode(@"this\.__shortcut\(new global::Avalonia\.Input\.KeyGesture\(global::Avalonia\.Input\.Key\.S, global::Avalonia\.Input\.KeyModifiers\.Control\), Save\);", generated);
        AssertCode(@"this\.__shortcut\(new global::Avalonia\.Input\.KeyGesture\(global::Avalonia\.Input\.Key\.K, global::Avalonia\.Input\.KeyModifiers\.Control \| global::Avalonia\.Input\.KeyModifiers\.Shift\), " +
                   @"\(global::System\.Func<global::System\.Threading\.Tasks\.Task>\)\(async \(\) => await Later\(\)\)\);", generated);
        AssertCode(@"this\.__shortcut\(new global::Avalonia\.Input\.KeyGesture\(global::Avalonia\.Input\.Key\.F7\), Bare\);", generated);

        // It is one program with the store: the page's code names the store's class, the override hands it down.
        var (compilation, result) = RunDriver(References(), files);
        var trees = result.Results[0].GeneratedSources.Select(generated => generated.SyntaxTree);
        var errors = compilation.WithOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
            .AddSyntaxTrees(trees).GetDiagnostics(TestContext.Current.CancellationToken)
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).Select(diagnostic => diagnostic.ToString()).ToArray();
        Assert.True(errors.Length == 0, string.Join("\n", errors) + "\n" + generated);

        // Without types: the nullable one is told by how it is written, and the key goes by its name unchecked.
        var blind = Run(false, ("/src/Child.arazor", "<TextBlock />\n\n@code { [Context] private Theme? _theme; [Shortcut(\"Qqq\")] void Save() { } }\n"));
        Assert.Empty(Errors(blind));
        AssertCode(@"ContextOf\(this, typeof\(Theme\), false\)", blind.Generated);
        AssertCode(@"Key\.Qqq\), Save\);", blind.Generated);
    }

    [Fact]
    public void What_is_wrong_with_provide_context_and_shortcut_is_said()
    {
        const string host = "<StackPanel />\n\n@code {\n    MEMBER\n}\n";
        (string Member, string Id, string Says)[] cases =
        [
            ("[State] [Context] public int Count { get; set; } = 1;", "ARZ0004", "同写"),
            ("[Context] public int Count { get { return 1; } }", "ARZ0004", "自动属性"),
            ("[Provide] public static string Title = \"x\";", "ARZ0004", "[Provide]"),
            ("[Provide] public string A = \"\", B = \"\";", "ARZ0004", "[Provide]"),
            ("[Shortcut(\"Ctrl+S\")] void Save(string name) { }", "ARZ0004", "无参数"),
            ("[Shortcut(\"Ctrl+S\")] int Save() => 1;", "ARZ0004", "void"),
            ("[Shortcut(\"Ctrl+Qqq\")] void Save() { }", "ARZ0007", "不是按键名"),
            ("[Shortcut(\"Hyper+S\")] void Save() { }", "ARZ0007", "不是修饰键"),
            ("[Shortcut(\"Ctrl+\")] void Save() { }", "ARZ0007", "不是按键名"),
            ("[Shortcut(Name)] void Save() { }", "ARZ0007", "字面量"),
        ];

        foreach (var (member, id, says) in cases)
        {
            var said = Errors(Run(true, ("/src/Host.arazor", host.Replace("MEMBER", member))));
            Assert.True(said.Length > 0, "nothing said of: " + member);
            Assert.True(said.Any(candidate => candidate.Id == id), member + " -> " + string.Join(" | ", said.Select(candidate => candidate.GetMessage().ToString())));
            var diagnostic = Assert.Single(said, candidate => candidate.Id == id);
            Assert.True(diagnostic.GetMessage().ToString().Contains(says, StringComparison.Ordinal), member + " -> " + diagnostic.GetMessage());
        }

        // A store is in no view: none of the three is its own.
        foreach (var member in new[] { "[Provide] public int A;", "[Context] public int A;", "[Shortcut(\"F1\")] void X() { }" })
        {
            var said = Assert.Single(Errors(Run(true, ("/src/S.arazor", "@code {\n    " + member + "\n}\n"))), candidate => candidate.Id == "ARZ0004");
            Assert.Contains("只属于组件", said.GetMessage().ToString(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_tag_that_is_no_control_is_said_so_and_nothing_of_it_is_written()
    {
        const string page = "<StackPanel>\n    <CounterStore Count=\"3\">\n        <Button />\n    </CounterStore>\n    <TextBlock Text=\"kept\" />\n</StackPanel>\n";
        var run = Run(true, ("/src/CounterStore.arazor", StoreSample), ("/src/Page.arazor", page));

        var said = Assert.Single(Errors(run), diagnostic => diagnostic.Id == "ARZ0013");
        Assert.Equal(1, said.Location.GetLineSpan().StartLinePosition.Line);
        Assert.Contains("store", said.GetMessage());
        AssertCode(@"var __c\d+ = new global::Avalonia\.Controls\.TextBlock \{ Text = ""\[Arazor\] <CounterStore> is not a control\."" \};", run.Generated);
        Assert.DoesNotContain("new CounterStore()", run.Generated);
        AssertCode(@"__c\d+\.Text = ""kept"";", run.Generated); // the rest of the page is where it was

        // A class of the project that is no control either.
        const string money = "namespace App;\n\npublic class Money\n{\n    public int Amount { get; set; }\n}\n";
        const string wallet = "@using App\n\n<StackPanel>\n    <Money Amount=\"3\" />\n</StackPanel>\n";
        var compilation = CSharpCompilation.Create("ArazorGeneratorTest",
            new[]
            {
                CSharpSyntaxTree.ParseText("// anchor: gives the compilation parse options", ParseOptions, cancellationToken: TestContext.Current.CancellationToken),
                CSharpSyntaxTree.ParseText(money, ParseOptions, cancellationToken: TestContext.Current.CancellationToken),
            },
            References());
        var built = ArzCompiler.Run(new[] { ArzFile.Parse("/src/Wallet.arazor", wallet, null) }, compilation, TestContext.Current.CancellationToken);

        var other = Assert.Single(built.Outputs.Single().Diagnostics, diagnostic => diagnostic.Id == "ARZ0013");
        Assert.Contains("不是控件", other.Message!);
        AssertCode(@"var __c\d+ = new global::Avalonia\.Controls\.TextBlock \{ Text = ""\[Arazor\] <Money> is not a control\."" \};", built.Outputs.Single().Source!);
    }

    // --- what was surely not meant, and that nothing said ---

    [Fact]
    public void A_comment_of_C_sharp_written_in_markup_is_a_warning_over_it()
    {
        // Each of the first three is shown as text: markup has no comment but @* … *@. The last two are content.
        const string page = "<StackPanel>\n" +
                            "    // 再传给每个子节点\n" +
                            "    <TextBlock Text=\"x\" /> // 行尾的说明\n" +
                            "    /* 块注释 */\n" +
                            "    <TextBlock>// 是内容，不是注释</TextBlock>\n" +
                            "    <TextBlock Text=\"&#47;&#47; 也是内容\" />\n" +
                            "</StackPanel>\n";
        var run = Run(true, ("/src/Page.arazor", page));

        Assert.Empty(Errors(run));
        var said = Warnings(run);
        Assert.Equal(3, said.Length);
        Assert.All(said, diagnostic => Assert.Equal("ARZ0014", diagnostic.Id));
        Assert.Equal(new LinePosition(1, 4), said[0].Location.GetLineSpan().StartLinePosition);
        Assert.Equal(new LinePosition(1, 4 + "// 再传给每个子节点".Length), said[0].Location.GetLineSpan().EndLinePosition);
        Assert.Contains("@* … *@", said[0].GetMessage());
        Assert.Contains("&#47;", said[0].GetMessage());
        // The one behind a tag on the same line is said too, and over itself only.
        Assert.Equal((2, 27, 35), Place(said[1]));
        Assert.Equal((3, 4, 13), Place(said[2]));
        // And it is still the text of the page.
        Assert.Contains("// 再传给每个子节点", run.Generated);
        AssertCode(@"__c\d+\.Text = ""// 是内容，不是注释"";", run.Generated);

        static (int Line, int From, int To) Place(Diagnostic diagnostic)
        {
            var span = diagnostic.Location.GetLineSpan();
            return (span.StartLinePosition.Line, span.StartLinePosition.Character, span.EndLinePosition.Character);
        }
    }

    [Fact]
    public void A_comment_where_comments_belong_is_not_said()
    {
        const string page = "@style {\n    // 规则里的注释\n    <Button Classes=\"primary\" />\n}\n\n" +
                            "<StackPanel>\n    <TextBlock Text=\"x\" />\n</StackPanel>\n\n" +
                            "@code {\n    // 这里的注释是 C# 的\n    public int N { get; set; }\n}\n";
        var run = Run(true, ("/src/Page.arazor", page));

        Assert.Empty(Warnings(run));
        // Of the one standing in a rule the emitter says what is wrong there.
        Assert.Contains(Errors(run), diagnostic => diagnostic.Id == "ARZ0010");
        Assert.DoesNotContain(Errors(run), diagnostic => diagnostic.Id == "ARZ0001");
    }

    [Theory]
    [InlineData("@using Avalonia.Controls.Shapes   @* a note written after it *@", "using Avalonia.Controls.Shapes;")]
    [InlineData("@using Avalonia.Controls.Shapes;  @* a note written after it *@", "using Avalonia.Controls.Shapes;")]
    [InlineData("@using Avalonia.Controls.Shapes   // a note written after it", "using Avalonia.Controls.Shapes;")]
    [InlineData("@namespace Arazor.Demo.Models   @* a note written after it *@", "namespace Arazor.Demo.Models")]
    public void A_comment_written_after_a_directive_on_its_line_is_not_of_the_directive(string line, string written)
    {
        // What stood after the directive on its line used to be taken as part of it, and the C# did not compile.
        var page = line + "\n\n<StackPanel>\n    <TextBlock Text=\"x\" />\n</StackPanel>\n";
        var run = Run(true, ("/src/Page.arazor", page));

        Assert.Empty(run.Diagnostics);
        Assert.Contains(written + "\n", run.Generated);
    }

    [Theory]
    [InlineData("@while (N > 0) { <TextBlock Text=\"x\" /> }", "@while / @do 循环不能写在标记里")]
    [InlineData("@do { <TextBlock Text=\"x\" /> } while (N > 0);", "@while / @do 循环不能写在标记里")]
    [InlineData("@try { <TextBlock Text=\"x\" /> } catch { }", "@try / catch / finally 不能写在标记里")]
    [InlineData("@lock (this) { <TextBlock Text=\"x\" /> }", "@lock 不能写在标记里")]
    [InlineData("@await LoadAsync();", "@await 不能写在标记里")]
    [InlineData("@return;", "标记里只能写表达式，return")]
    [InlineData("@throw new Exception();", "标记里只能写表达式，throw")]
    [InlineData("@{ var total = N + 1; }", "@{ … } 代码块不能写在标记里")]
    public void A_statement_of_C_sharp_in_markup_is_said_at_its_arrobe_and_stepped_over(string statement, string said)
    {
        // Before, it became an expression and text, and the compiler said a dozen things about what was made of it.
        var run = Run(true, ("/src/Page.arazor", "<StackPanel>\n    <TextBlock Text=\"before\" />\n    " + statement + "\n    <TextBlock Text=\"after\" />\n</StackPanel>\n\n" +
                                                   "@code {\n    public int N { get; set; }\n    public Task LoadAsync() => Task.CompletedTask;\n}\n"));

        var only = Assert.Single(run.Diagnostics);
        Assert.Equal("ARZ0001", only.Id);
        Assert.Equal(DiagnosticSeverity.Error, only.Severity);
        var span = only.Location.GetLineSpan();
        Assert.Equal("/src/Page.arazor", span.Path);
        Assert.Equal(new LinePosition(2, 4), span.StartLinePosition); // at the "@"
        Assert.StartsWith(said, only.GetMessage());
        // What is around it is where it was, and nothing of the statement is left.
        AssertCode(@"__c\d+\.Text = ""before"";", run.Generated);
        AssertCode(@"__c\d+\.Text = ""after"";", run.Generated);
        // Nothing of the statement is left: the markup it held is not in the page either.
        Assert.DoesNotContain("\"x\"", run.Generated);
    }

    [Fact]
    public void An_arrobe_before_a_brace_that_is_escaped_is_text()
    {
        var run = Run(true, ("/src/Page.arazor", "<StackPanel>\n    <TextBlock>@@{ 不是代码块 }</TextBlock>\n</StackPanel>\n"));

        Assert.Empty(run.Diagnostics);
        AssertCode(@"__c\d+\.Text = ""@\{ 不是代码块 \}"";", run.Generated);
    }

    [Fact]
    public void A_second_key_on_a_row_and_an_attribute_written_twice_are_said()
    {
        const string page = "<StackPanel>\n    @foreach (var i in Items) {\n        <TextBlock @key=\"i\" @key=\"i\" Text=\"t\" Text=\"u\" />\n    }\n</StackPanel>\n\n" +
                            "@code {\n    public int[] Items { get; } = new[] { 1, 2 };\n}\n";
        var run = Run(true, ("/src/Page.arazor", page));

        var key = Assert.Single(run.Diagnostics, diagnostic => diagnostic.GetMessage().Contains("两个 @key", StringComparison.Ordinal));
        Assert.Equal("ARZ0002", key.Id);
        Assert.Equal(new LinePosition(2, 28), key.Location.GetLineSpan().StartLinePosition); // the second one, the one that is lost
        var twice = Assert.Single(run.Diagnostics, diagnostic => diagnostic.GetMessage().Contains("写了两次", StringComparison.Ordinal));
        Assert.Equal("ARZ0002", twice.Id);
        Assert.Contains("\"Text\"", twice.GetMessage());
        Assert.Equal(new LinePosition(2, 46), twice.Location.GetLineSpan().StartLinePosition);
        Assert.Equal(2, run.Diagnostics.Length);
    }

    [Fact]
    public void The_build_prints_the_id_in_front_of_the_message_so_the_message_does_not_repeat_it()
    {
        var run = Run(true, ("/src/Page.arazor", "<StackPanel>\n    <Button>oops\n</StackPanel>"));

        var said = Assert.Single(Errors(run), diagnostic => diagnostic.Id == "ARZ0001");
        Assert.DoesNotContain("ARZ0001", said.GetMessage());
        Assert.StartsWith("标签", said.GetMessage());
    }

    // --- what takes a diagnostic away: the fixes an editor offers with it ---

    /// <summary>The file with each fix of each of its diagnostics applied on its own: what each one comes to.</summary>
    private static string[] AfterFixes(string path, string source)
        => ArzFile.Parse(path, source, null).Diagnostics.SelectMany(diagnostic => diagnostic.Fixes.Select(fix => Apply(source, fix))).ToArray();

    private static string Apply(string source, ArzFix fix)
    {
        // From the end, so that no edit's place is moved by the one before it.
        var text = source;
        foreach (var edit in fix.Edits.OrderByDescending(edit => edit.Offset)) text = text.Remove(edit.Offset, edit.Length).Insert(edit.Offset, edit.Text);
        return text;
    }

    private static ArzCompilation Compiled(string path, string source)
    {
        var compilation = CSharpCompilation.Create("ArazorGeneratorTest",
            new[] { CSharpSyntaxTree.ParseText("// anchor: gives the compilation parse options", ParseOptions, cancellationToken: TestContext.Current.CancellationToken) },
            References());
        return ArzCompiler.Run(new[] { ArzFile.Parse(path, source, null) }, compilation, TestContext.Current.CancellationToken);
    }

    private static ArzDiagnostic[] SaidOf(ArzCompilation run, string id) => run.Outputs.Single().Diagnostics.Where(diagnostic => diagnostic.Id == id).ToArray();

    [Fact]
    public void A_comment_of_C_sharp_in_markup_is_taken_away_by_the_same_said_as_a_comment_of_Razor()
    {
        const string page = "<StackPanel>\n    // 再传给每个子节点\n    <TextBlock Text=\"x\" /> // 行尾的说明\n    /* 块注释 */\n    <TextBlock>// 是内容</TextBlock>\n</StackPanel>\n";
        var fixedUp = AfterFixes("/src/Page.arazor", page);
        Assert.Equal(new[]
        {
            "<StackPanel>\n    @* 再传给每个子节点 *@\n    <TextBlock Text=\"x\" /> // 行尾的说明\n    /* 块注释 */\n    <TextBlock>// 是内容</TextBlock>\n</StackPanel>\n",
            "<StackPanel>\n    // 再传给每个子节点\n    <TextBlock Text=\"x\" /> @* 行尾的说明 *@\n    /* 块注释 */\n    <TextBlock>// 是内容</TextBlock>\n</StackPanel>\n",
            "<StackPanel>\n    // 再传给每个子节点\n    <TextBlock Text=\"x\" /> // 行尾的说明\n    @* 块注释 *@\n    <TextBlock>// 是内容</TextBlock>\n</StackPanel>\n",
        }, fixedUp);
        // All three taken away at once (the last in the file first, so that no place moves): nothing is said any more.
        var all = page;
        foreach (var fix in ArzFile.Parse("/src/Page.arazor", page, null).Diagnostics.Select(diagnostic => diagnostic.Fixes[0]).OrderByDescending(fix => fix.Edits[0].Offset))
            all = Apply(all, fix);
        Assert.Equal("<StackPanel>\n    @* 再传给每个子节点 *@\n    <TextBlock Text=\"x\" /> @* 行尾的说明 *@\n    @* 块注释 *@\n    <TextBlock>// 是内容</TextBlock>\n</StackPanel>\n", all);
        Assert.Empty(ArzFile.Parse("/src/Page.arazor", all, null).Diagnostics);

        // One that says what a Razor comment ends with cannot be made one: nothing is offered for it.
        var said = ArzFile.Parse("/src/Page.arazor", "<StackPanel>\n    // a *@ b\n</StackPanel>\n", null).Diagnostics;
        Assert.Empty(Assert.Single(said).Fixes);
    }

    [Fact]
    public void Several_roots_are_taken_away_by_putting_them_in_one_element()
    {
        const string page = "@using Avalonia.Controls\n\n<TextBlock Text=\"one\" />\n<TextBlock Text=\"two\" />\n\n@code {\n    public int Count { get; set; }\n}\n";
        var wrapped = Assert.Single(AfterFixes("/src/Page.arazor", page));
        Assert.Equal("@using Avalonia.Controls\n\n<StackPanel>\n    <TextBlock Text=\"one\" />\n    <TextBlock Text=\"two\" />\n</StackPanel>\n\n@code {\n    public int Count { get; set; }\n}\n", wrapped);
        Assert.Empty(ArzFile.Parse("/src/Page.arazor", wrapped, null).Diagnostics);

        // Rules and design variables after them stay outside; the file's own kind of line ending is kept.
        const string styled = "<TextBlock Text=\"one\" />\r\n<TextBlock Text=\"two\" />\r\n\r\n@style {\r\n    <TextBlock Classes=\"x\" />\r\n}\r\n";
        Assert.Equal("<StackPanel>\r\n    <TextBlock Text=\"one\" />\r\n    <TextBlock Text=\"two\" />\r\n</StackPanel>\r\n\r\n@style {\r\n    <TextBlock Classes=\"x\" />\r\n}\r\n", Assert.Single(AfterFixes("/src/P.arazor", styled)));

        // A file whose markup does not parse has no root to put anywhere: nothing is offered for it.
        Assert.Empty(SaidOf(Compiled("/src/P.arazor", "<TextBlock>\n<TextBlock />\n"), "ARZ0003").SelectMany(diagnostic => diagnostic.Fixes));
    }

    [Fact]
    public void A_closing_tag_that_does_not_match_and_an_attribute_written_twice_are_taken_away()
    {
        const string page = "<StackPanel>\n    <Border Width=\"1\" Width=\"2\" />\n    <TextBlock Text=\"x\"></TextBox>\n    <Button @key=\"A\" @key=\"B\" />\n</StackPanel>\n";
        var fixes = ArzFile.Parse("/src/P.arazor", page, null).Diagnostics.SelectMany(diagnostic => diagnostic.Fixes).ToArray();
        Assert.Equal(["删掉第二次写的 Width", "改成 </TextBlock>", "删掉第二个 @key"], fixes.Select(fix => fix.Title));
        Assert.Equal("<StackPanel>\n    <Border Width=\"1\" />\n    <TextBlock Text=\"x\"></TextBox>\n    <Button @key=\"A\" @key=\"B\" />\n</StackPanel>\n", Apply(page, fixes[0]));
        Assert.Equal("<StackPanel>\n    <Border Width=\"1\" Width=\"2\" />\n    <TextBlock Text=\"x\"></TextBlock>\n    <Button @key=\"A\" @key=\"B\" />\n</StackPanel>\n", Apply(page, fixes[1]));
        Assert.Equal("<StackPanel>\n    <Border Width=\"1\" Width=\"2\" />\n    <TextBlock Text=\"x\"></TextBox>\n    <Button @key=\"A\" />\n</StackPanel>\n", Apply(page, fixes[2]));

        // A file whose closing tags match and whose attributes are written once is offered nothing.
        Assert.Empty(ArzFile.Parse("/src/P.arazor", "<StackPanel>\n    <Border Width=\"1\" />\n</StackPanel>\n", null).Diagnostics.SelectMany(diagnostic => diagnostic.Fixes));
    }

    [Fact]
    public void A_property_the_type_does_not_have_is_taken_away_by_the_nearest_one_it_does()
    {
        const string page = "<StackPanel>\n    <TextBlock Foregroud=\"Red\" TextWrapping=\"Wrap\" />\n    <Border backgroun=\"#FFF\" />\n</StackPanel>\n";
        var said = SaidOf(Compiled("/src/P.arazor", page), "ARZ0006");
        Assert.Equal(2, said.Length);
        Assert.Equal(["改成 Foreground"], said[0].Fixes.Select(fix => fix.Title));
        Assert.Equal(["改成 Background"], said[1].Fixes.Select(fix => fix.Title));
        Assert.Equal("<StackPanel>\n    <TextBlock Foreground=\"Red\" TextWrapping=\"Wrap\" />\n    <Border backgroun=\"#FFF\" />\n</StackPanel>\n", Apply(page, said[0].Fixes[0]));
        // Of what that comes to, nothing more is said than the other name.
        var left = SaidOf(Compiled("/src/P.arazor", Apply(page, said[0].Fixes[0])), "ARZ0006");
        Assert.Contains("backgroun", Assert.Single(left).Message, StringComparison.Ordinal);

        // A name nothing is near is not guessed at.
        Assert.Empty(SaidOf(Compiled("/src/P.arazor", "<StackPanel>\n    <TextBlock Zzzzzzzzzz=\"Red\" />\n</StackPanel>\n"), "ARZ0006").SelectMany(diagnostic => diagnostic.Fixes));
        // A rule says so too.
        var rule = SaidOf(Compiled("/src/AppStyles.arazor", "@style {\n    <TextBlock Classes=\"x\" Foregroud=\"Red\" />\n}\n"), "ARZ0006");
        Assert.Equal(["改成 Foreground"], Assert.Single(rule).Fixes.Select(fix => fix.Title));
    }

    [Fact]
    public void A_property_value_selector_reads_its_property_and_value_as_the_rule_does()
    {
        const string view = """
            <StackPanel>
                <Border Classes="field" IsEnabled="False" />
            </StackPanel>

            @style {
                <Border Classes="field" @when="IsEnabled=false" Background="#FF112233" />
            }
            """;
        var run = Run(true, ("/src/View.arazor", view));
        Assert.Empty(Errors(run));
        AssertCode(@"global::Avalonia\.Styling\.Selectors\.PropertyEquals\([^;]*BackgroundProperty", run.Generated);
        AssertCode(@"IsEnabledProperty, false\)", run.Generated);
        Assert.Empty(CompiledErrors(("/src/View.arazor", view)));

        var bad = view.Replace("@when=\"IsEnabled=false\"", "@when=\"NoSuch=true\"");
        Assert.Contains(Errors(Run(true, ("/src/View.arazor", bad))), error => error.Id == "ARZ0006");
    }

    [Fact]
    public void A_button_whose_content_is_only_an_icon_is_said_to_have_no_accessible_name()
    {
        const string view = """
            @using Avalonia.Automation
            <StackPanel>
                <Button><Border Width="8" /></Button>
                <Button><PathIcon Data="M0,0 L10,10" /></Button>
                <Button />
                <Button Content="" />
                <Button Content="Save" />
                <Button Content="@Label" />
                <Button AutomationProperties.Name="Close" />
                <Button><TextBlock Text="Label" /></Button>
            </StackPanel>

            @code {
                private string Label => "Save";
            }
            """;
        var run = Run(true, ("/src/View.arazor", view));
        Assert.Empty(Errors(run));
        var said = Warnings(run).Where(warning => warning.Id == "ARZ0019").ToArray();
        Assert.Equal(2, said.Length);
        Assert.All(said, warning => Assert.Contains("AutomationProperties.Name", warning.GetMessage().ToString(), StringComparison.Ordinal));
        // A rule's button is a selector, not something that is made: it is not a control without a name.
        Assert.DoesNotContain(Warnings(Run(true, ("/src/AppStyles.arazor", "@style {\n    <Button Classes=\"x\" />\n}"))), warning => warning.Id == "ARZ0019");
    }
}
