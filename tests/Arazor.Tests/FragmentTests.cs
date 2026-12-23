using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Arazor.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// The map the emitter writes down as it writes the C# the user wrote: which characters of the generated text are
/// that C#, and where each of them comes from in the .arazor file. The language server says of an exact place in the
/// file what the compiler says of the generated text through it, so the map has to be right wherever the user's C# is.
/// </summary>
public sealed class FragmentTests
{
    // Every kind of C# that can be written in a .arazor file, each with the name zzMarker in it. (An @switch is not
    // here: the condition of its branches is made from the case tests, it is nowhere in the file.)
    private const string Everything = """
        <StackPanel Name="@zzMarker" @ref="zzMarker" Grid.Row="@(zzMarker.Row)">
            <TextBlock Text="剩余 @zzMarker 项" />
            @zzMarker.Length
            @(zzMarker + "x")
            @if (zzMarker.Length > 0) {
                <CheckBox @bind-IsChecked="zzMarker.Enabled" @onClick="() => zzMarker.Go()" @onTapped="Tap" />
            } else if (zzMarker == null) {
                <Button @onClick="Tap" />
            }
            @foreach (var item in zzMarker.Items) {
                <CheckBox @key="item.Id" Content="@item.Title" @onClick="(s, e) => { zzMarker.Go(); }" />
            }
        </StackPanel>

        @code {
            [State] private zzMarkerType zzMarker = new zzMarkerType(1);
            [Param] public int Step { get; set; } = zzMarker.Step;
            [Derived] public int Left => zzMarker.Left;
            [Derived] public int Right { get { return zzMarker.Right; } }
            [Effect] private void Watch() { _ = zzMarker.Watch(); }
            private void Tap(object? sender, RoutedEventArgs e) { zzMarker.Tap(); }
        }
        """;

    /// <summary>The file made into C#, in a compilation that has <paramref name="csharp"/> besides its anchor.</summary>
    private static ArzOutput Emit(string source, bool withReferences, string csharp = "")
    {
        var trees = new List<SyntaxTree> { CSharpSyntaxTree.ParseText("// anchor: gives the compilation parse options", GeneratorTests.ParseOptions) };
        if (csharp.Length > 0) trees.Add(CSharpSyntaxTree.ParseText(csharp, GeneratorTests.ParseOptions));
        var compilation = CSharpCompilation.Create("ArazorFragmentTest", trees,
            withReferences ? GeneratorTests.References() : Array.Empty<MetadataReference>());
        return ArzCompiler.Run(new[] { ArzFile.Parse("/src/E.arazor", source, null) }, compilation, TestContext.Current.CancellationToken).Outputs.Single();
    }

    /// <summary>True when the characters [start, start + length) of the generated text are all the user's, one piece of it.</summary>
    private static bool IsWritten(ArzOutput output, int start, int length)
        => output.Fragments.Any(fragment => fragment.Start <= start && start + length <= fragment.Start + fragment.Length);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Every_piece_on_the_map_is_the_file_s_text_from_where_it_says_it_is(bool withReferences)
    {
        var output = Emit(Everything, withReferences);

        Assert.Empty(output.Diagnostics);
        Assert.NotEmpty(output.Fragments);
        foreach (var fragment in output.Fragments)
        {
            Assert.InRange(fragment.Source, 0, Everything.Length);
            Assert.Equal(Everything.Substring(fragment.Source, fragment.Length), output.Source!.Substring(fragment.Start, fragment.Length));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Wherever_the_user_s_name_is_in_the_generated_text_the_map_says_where_it_was_written(bool withReferences)
    {
        var output = Emit(Everything, withReferences);
        var generated = output.Source!;

        // Every place the name was written: in an attribute value, as a @ref, in text, in a condition, in a handler,
        // in a @bind, as the type and the initializer of a state, in the body of a derived value and of an effect.
        var written = Regex.Matches(Everything, @"\bzzMarker\b").Count;
        var inGenerated = Regex.Matches(generated, @"\bzzMarker\b").Cast<Match>().ToArray();
        Assert.True(inGenerated.Length >= written, "The name is " + written + " times in the file and " + inGenerated.Length + " times in the generated text");
        foreach (var match in inGenerated)
        {
            Assert.True(IsWritten(output, match.Index, match.Length),
                "'" + match.Value + "' is in the generated text at " + match.Index + ", and nothing on the map says where it was written:" + Environment.NewLine + generated);
        }
    }

    [Fact]
    public void Nothing_of_the_marks_that_travel_with_the_user_s_CSharp_is_in_the_generated_text()
    {
        var output = Emit(Everything, true);

        Assert.Equal(-1, output.Source!.IndexOf('\u0001'));
        Assert.Equal(-1, output.Source.IndexOf('\u0002'));
        Assert.Equal(-1, output.Source.IndexOf('\u0003'));
    }

    [Fact]
    public void A_member_of_code_that_does_not_read_as_CSharp_is_in_the_generated_text_as_it_was_written_and_nothing_else_is_on_the_map()
    {
        // No semicolon after the initializer.
        const string source = """
            <TextBlock Text="@Step" />

            @code {
                [Param] public int Step { get; set; } = 1
                private void Oops() { zzMarker(); }
            }
            """;

        var output = Emit(source, true);

        Assert.True(output.CodeBroken);
        var fragment = Assert.Single(output.Fragments);
        Assert.Equal(source.IndexOf("@code", StringComparison.Ordinal) + "@code {".Length, fragment.Source);
        var code = source.Substring(fragment.Source, fragment.Length);
        Assert.StartsWith("\n    [Param] public int Step", code, StringComparison.Ordinal);
        Assert.Contains("zzMarker();", code, StringComparison.Ordinal);

        // The template is in the generated text as ever, but refers to members that were not emitted: nothing of it
        // is on the map, so that what the compiler says of it is not passed on.
        var inTemplate = output.Source!.IndexOf("ToText(Step)", StringComparison.Ordinal);
        Assert.True(inTemplate >= 0, output.Source);
        Assert.False(IsWritten(output, inTemplate + "ToText(".Length, "Step".Length));
    }

    [Fact]
    public void What_a_switch_is_on_and_what_its_cases_are_on_are_on_the_map()
    {
        const string source = "<StackPanel>\n    @switch ( Kind ) {\n        case 1: <TextBlock Text=\"一\" />\n            break;\n        case 2:\n        case Days.Monday: <Button />\n            break;\n        default: <CheckBox />\n    }\n</StackPanel>\n\n@code { public int Kind { get; set; } }\n";

        var output = Emit(source, true);

        // A branch is what stands between two "break"s: its condition is its cases, each compared with the subject.
        // "one" and "two" are where each condition begins, its parenthesis around it not counted.
        var one = output.Source!.IndexOf("((Kind) == (1))", StringComparison.Ordinal) + 1;
        var two = output.Source.IndexOf("((Kind) == (2) || (Kind) == (Days.Monday))", StringComparison.Ordinal) + 1;
        Assert.True(one > 0 && two > 0, output.Source);
        // The subject is in a condition as many times as there are constants, each time where it was written; each
        // constant is where it was written, without the "case" and the ":".
        Assert.Equal(source.IndexOf("Kind )", StringComparison.Ordinal), WrittenAt(output, one + "(".Length, "Kind".Length));
        Assert.Equal(source.IndexOf("case 1:", StringComparison.Ordinal) + "case ".Length, WrittenAt(output, one + "(Kind) == (".Length, 1));
        Assert.Equal(source.IndexOf("case 2:", StringComparison.Ordinal) + "case ".Length, WrittenAt(output, two + "(Kind) == (".Length, 1));
        Assert.Equal(source.IndexOf("Kind )", StringComparison.Ordinal), WrittenAt(output, two + "(Kind) == (2) || (".Length, "Kind".Length));
        Assert.Equal(source.IndexOf("Days.Monday:", StringComparison.Ordinal), WrittenAt(output, two + "(Kind) == (2) || (Kind) == (".Length, "Days.Monday".Length));
        // The member all of it is about: the C# of @code goes in as it was written.
        var member = output.Source.IndexOf("public int Kind { get; set; }", StringComparison.Ordinal);
        Assert.True(IsWritten(output, member, "public int Kind { get; set; }".Length));
        // Nothing else of it is: not "default", which is Arazor's.
        Assert.DoesNotContain(output.Fragments, fragment => source.AsSpan(fragment.Source, fragment.Length).SequenceEqual("default"));
    }

    [Fact]
    public void What_inherits_and_implements_name_is_in_the_class_head_as_it_was_written_and_on_the_map()
    {
        // A base and interfaces, as the file writes them: "zzMarker" is an interface here.
        const string source = "@inherits zzMarkerBase\n@implements zzMarker, IDisposable\n\n<TextBlock Text=\"@Step\" />\n";
        const string types = """
            public abstract class zzMarkerBase : Arazor.Runtime.ArazorComponent { }
            public interface zzMarker { }
            """;

        var output = Emit(source, true, types);
        Assert.Empty(output.Diagnostics);
        var generated = output.Source!;

        // Each name on a line of its own in the class head, as it was written, and nowhere else.
        Assert.True(Regex.IsMatch(generated, @"class E : \s*#line[^\n]*\nzzMarkerBase\n#line default\n,\s*#line[^\n]*\nzzMarker\n#line default\n,\s*#line[^\n]*\nIDisposable\n#line default\n\s*\{\n"), generated);
        foreach (var name in new[] { "zzMarkerBase", "zzMarker", "IDisposable" })
        {
            // Each is followed by the line that ends its #line, which tells "zzMarker" from "zzMarkerBase".
            var at = generated.IndexOf(name + "\n#line default", StringComparison.Ordinal);
            Assert.True(at >= 0, name + " is not in the generated text:" + Environment.NewLine + generated);
            Assert.Equal(Regex.Match(source, "\\b" + name + "\\b").Index, WrittenAt(output, at, name.Length));
            // What joins them — the "," and the "{" — is Arazor's, of no line of the file.
            Assert.False(IsWritten(output, at + name.Length, 1), name + " is followed on the map by what is Arazor's");
        }
    }

    [Fact]
    public void What_a_generic_component_is_given_for_its_type_parameter_is_on_the_map_as_its_type_parameters_are()
    {
        const string picker = "@typeparam T\n\n<StackPanel />\n\n@code {\n    [Param] public T? Value { get; set; }\n}\n";
        const string page = "<StackPanel>\n    <Picker T=\"zzMarker\" />\n</StackPanel>\n";
        var compilation = CSharpCompilation.Create("ArazorFragmentTest",
            new[] { CSharpSyntaxTree.ParseText("// anchor: gives the compilation parse options", GeneratorTests.ParseOptions, cancellationToken: TestContext.Current.CancellationToken), CSharpSyntaxTree.ParseText("public class zzMarker { }", GeneratorTests.ParseOptions, cancellationToken: TestContext.Current.CancellationToken) },
            GeneratorTests.References());
        var outputs = ArzCompiler.Run(new[] { ArzFile.Parse("/src/Picker.arazor", picker, null), ArzFile.Parse("/src/E.arazor", page, null) }, compilation, TestContext.Current.CancellationToken).Outputs;
        Assert.All(outputs, output => Assert.Empty(output.Diagnostics));

        // The type parameter, where the file declares it; what the tag gives for it, where the tag was written.
        var own = outputs.Single(output => output.File.Path.EndsWith("Picker.arazor", StringComparison.Ordinal));
        Assert.Contains(own.Fragments, fragment => fragment.Source == picker.IndexOf("T", StringComparison.Ordinal) && picker.Substring(fragment.Source, fragment.Length) == "T");
        var use = outputs.Single(output => output.File.Path.EndsWith("E.arazor", StringComparison.Ordinal));
        var at = use.Source!.IndexOf("Picker<zzMarker>()", StringComparison.Ordinal) + "Picker<".Length;
        Assert.True(at >= "Picker<".Length, use.Source);
        Assert.Equal(page.IndexOf("zzMarker", StringComparison.Ordinal), WrittenAt(use, at, "zzMarker".Length));
        // What tells the type is of the type, not a property set on the component.
        Assert.DoesNotContain(".T =", use.Source, StringComparison.Ordinal);
    }

    /// <summary>Where in the file the piece of the generated text at [start, start + length) was written, it being one piece of the user's.</summary>
    private static int WrittenAt(ArzOutput output, int start, int length)
    {
        var fragment = output.Fragments.Single(piece => piece.Start <= start && start + length <= piece.Start + piece.Length);
        return fragment.Source + start - fragment.Start;
    }
}
