using System;
using System.Collections.Generic;
using System.Linq;
using Arazor.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// <see cref="ArzCompiler"/> is the generator without its Roslyn host, and the language server is built on it.
/// These tests pin the one property that matters: for the same files and the same compilation it gives exactly
/// what the build gets.
/// </summary>
public sealed class CompilerTests
{
    private const string Counter = """
        <TextBlock Text="@Step" />

        @code {
            [Param] public int Step { get; set; } = 1;
            [Param] public Action? OnTick { get; set; }
        }
        """;

    private const string Host = """
        <StackPanel Spacing="4">
            <Counter Step="2" @onTick="OnTick" />
            <TextBox Placeholder="没有这个属性" @bind-Text="_draft" />
            <NoSuchControl />
            <Button Content="@(_draft.Trim().Length)" @onClick="Add" />
        </StackPanel>

        @code {
            [State] private string _draft = "";
            private void Add() { }
            private void OnTick() { }
        }
        """;

    private const string List = """
        <ListBox ItemsSource="@Rows" @template="row">
            <CheckBox IsChecked="@row.Done" Content="@row.Title" />
        </ListBox>

        @code { public System.Collections.Generic.List<int> Rows { get; } = new(); }
        """;

    // A file that does not parse is reported where it went wrong, and still gets a class (one that shows a
    // placeholder), so that the rest of the project compiles.
    private const string Broken = """
        <StackPanel>
            <TextBlock Text="没有闭合的引号 />
        </StackPanel>
        """;

    private static readonly (string Path, string Source)[] Files =
    {
        ("/src/Widgets/Host.arazor", Host),
        ("/src/Widgets/Counter.arazor", Counter),
        ("/src/Widgets/List.arazor", List),
        ("/src/Broken.arazor", Broken),
    };

    private static ArzCompilation Compile(MetadataReference[] references)
    {
        var compilation = CSharpCompilation.Create("ArazorCompilerTest",
            new[] { CSharpSyntaxTree.ParseText("// anchor: gives the compilation parse options", GeneratorTests.ParseOptions) },
            references);
        return ArzCompiler.Run(Files.Select(file => ArzFile.Parse(file.Path, file.Source, null)).ToArray(), compilation,
            TestContext.Current.CancellationToken);
    }

    private static string Key(Diagnostic diagnostic)
        => diagnostic.Id + "|" + diagnostic.Location.SourceSpan.Start + "|" + diagnostic.GetMessage();

    // The build reports "ARZ0006: message"; the compiler keeps the id on its own.
    private static string Key(ArzDiagnostic diagnostic) => diagnostic.Id + "|" + diagnostic.Offset + "|" + diagnostic.Id + ": " + diagnostic.Message;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_compiler_entry_gives_the_build_what_the_generator_does(bool withReferences)
    {
        var references = withReferences ? GeneratorTests.References() : Array.Empty<MetadataReference>();
        var (_, driver) = GeneratorTests.RunDriver(references, Files);
        var result = Compile(references);

        var generated = driver.Results[0].GeneratedSources.ToDictionary(source => source.HintName, source => source.SourceText.ToString());
        Assert.Equal(generated.Count, result.Outputs.Count(output => output.Source != null));
        foreach (var output in result.Outputs)
        {
            var byPath = driver.Diagnostics.Where(diagnostic => diagnostic.Location.GetLineSpan().Path == output.File.Path).ToArray();
            Assert.Equal(byPath.Select(Key), output.Diagnostics.Select(Key));

            // What was wrong with a file is all that comes with it when there is nothing to compile.
            if (output.Source == null)
            {
                Assert.NotEmpty(output.Diagnostics);
                continue;
            }
            Assert.True(generated.TryGetValue(output.HintName!, out var source), "No generated file " + output.HintName + " in the build");
            Assert.Equal(source, output.Source);
        }
    }

    [Fact]
    public void Without_type_information_the_binder_is_null_and_the_code_is_still_there()
    {
        var result = Compile(Array.Empty<MetadataReference>());

        Assert.Null(result.Binder);
        Assert.All(result.Outputs, output => Assert.NotNull(output.Source));
    }

    [Fact]
    public void A_file_that_does_not_parse_is_reported_and_still_gets_a_class()
    {
        var output = Assert.Single(Compile(GeneratorTests.References()).Outputs, output => output.File.Path == "/src/Broken.arazor");

        Assert.Single(output.Diagnostics, diagnostic => diagnostic.Id == "ARZ0001");
        Assert.Contains("could not be parsed", output.Source);
    }

    [Fact]
    public void The_binder_says_which_file_a_component_comes_from_and_which_property_a_member_is()
    {
        var result = Compile(GeneratorTests.References());
        var binder = result.Binder!;
        var host = result.Outputs.Single(output => output.File.Path == "/src/Widgets/Host.arazor").File;
        var tag = binder.ResolveTag(host, "Counter");

        Assert.Equal(ArzKind.Component, tag.Kind);
        Assert.Equal("/src/Widgets/Counter.arazor", binder.DeclarationOf(tag.Type!)!.File.Path);

        var textBox = binder.ResolveTag(host, "TextBox");
        var placeholder = binder.ResolveProperty(host, textBox, "PlaceholderText", out _)!;

        Assert.Same(textBox.Type!.GetMembers("PlaceholderText").OfType<IPropertySymbol>().Single(), placeholder.Symbol);
        Assert.Null(binder.ResolveProperty(host, textBox, "NoSuchProperty", out var error));
        Assert.Contains("NoSuchProperty", error);

        var row = binder.ResolveProperty(host, textBox, "Grid.Row", out _)!;
        Assert.NotNull(row.AttachedSetter);
        Assert.Null(row.Symbol);
    }

    [Fact]
    public void The_output_keeps_every_diagnostic_of_its_file_with_an_offset_that_is_in_the_file()
    {
        var result = Compile(GeneratorTests.References());

        foreach (var output in result.Outputs)
        {
            foreach (var diagnostic in output.Diagnostics)
            {
                Assert.InRange(diagnostic.Offset, 0, output.File.Source.Length);
                Assert.StartsWith("ARZ", diagnostic.Id);
            }
        }
        var ids = result.Outputs.SelectMany(output => output.Diagnostics).Select(diagnostic => diagnostic.Id).ToArray();
        Assert.Contains("ARZ0005", ids); // the unknown control
        Assert.Contains("ARZ0006", ids); // the property TextBox does not have
    }
}
