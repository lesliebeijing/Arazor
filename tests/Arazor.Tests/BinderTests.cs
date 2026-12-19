using System;
using System.Linq;
using System.Reflection;
using System.Text;
using Arazor.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// What the binder answers to "what can be written here", for the completion of an editor. Its answers are held to
/// what the build makes of them: a tag it offers resolves, a property it offers is one an attribute can set.
/// </summary>
public sealed class BinderTests
{
    private const string Counter = """
        @namespace App.Views

        <TextBlock />

        @code {
            [Param] public int Step { get; set; } = 1;
            [Param] public Action? OnTick { get; set; }
            public Func<Control>? Header { get; set; }
            public Action? Reset { get; set; }
            [Param] public Action? OnReset { get; set; }
        }
        """;

    /// <summary>
    /// A run of the compiler over the page and a component, as a build makes it: the binder is what it bound. The
    /// component's class is named after its file.
    /// </summary>
    private static (ArzBinder Binder, ArzFile Page) Open(string page, string component = Counter, string componentName = "Counter")
    {
        var files = new[]
        {
            ArzFile.Parse("/src/Views/Page.arazor", page, "App"),
            ArzFile.Parse("/src/Views/" + componentName + ".arazor", component, "App"),
        };
        var compilation = CSharpCompilation.Create("ArazorBinderTest",
            new[] { CSharpSyntaxTree.ParseText("// anchor: gives the compilation parse options", GeneratorTests.ParseOptions) }, GeneratorTests.References());
        var result = ArzCompiler.Run(files, compilation, TestContext.Current.CancellationToken);
        return (result.Binder!, files[0]);
    }

    private static ArzTag Tag(ArzBinder binder, ArzFile page, string name) => binder.ResolveTag(page, name);

    private static HashSet<string> Names(ArzBinder binder, ArzFile page)
        => binder.TagsInScope(page).Select(type => type.ContainingNamespace.ToDisplayString() + "." + type.Name).ToHashSet(StringComparer.Ordinal);

    [Fact]
    public void Every_control_the_build_resolves_as_a_tag_is_offered()
    {
        Type[] exported;
        try { exported = typeof(Avalonia.Controls.Button).Assembly.GetExportedTypes(); }
        catch (ReflectionTypeLoadException e) { exported = e.Types.OfType<Type>().ToArray(); }

        // The set the generator test writes as tags: public, concrete, a Control, made with no arguments.
        var controls = exported
            .Where(type => !type.IsAbstract && !type.IsGenericTypeDefinition && typeof(Avalonia.Controls.Control).IsAssignableFrom(type)
                           && type.Namespace!.StartsWith("Avalonia", StringComparison.Ordinal) && type.GetConstructor(Type.EmptyTypes) != null)
            .ToArray();

        var source = new StringBuilder();
        foreach (var ns in controls.Select(type => type.Namespace!).Distinct()) source.Append("@using ").Append(ns).Append('\n');
        source.Append("\n<StackPanel />\n\n@code { }\n");
        var (binder, page) = Open(source.ToString());
        var offered = binder.TagsInScope(page);
        var byName = offered.ToDictionary(type => type.Name, type => type, StringComparer.Ordinal);

        // Every control a build would resolve here is offered, as itself.
        var resolved = 0;
        foreach (var control in controls)
        {
            var type = Tag(binder, page, control.Name).Type;
            if (type == null) continue;
            resolved++;
            Assert.True(SymbolEqualityComparer.Default.Equals(byName.GetValueOrDefault(control.Name), type), control.FullName + " is offered as itself");
        }
        Assert.True(resolved > 100, "Expected the whole control set of Avalonia, resolved " + resolved + " of " + controls.Length);
        Assert.All(offered, type => Assert.Equal(TypeKind.Class, type.TypeKind));
        // One name, one tag: what the build makes of the name.
        Assert.Equal(offered.Count, offered.Select(type => type.Name).Distinct(StringComparer.Ordinal).Count());

        // What no tag can be: abstract, made with arguments only, or not a Control at all.
        var names = Names(binder, page);
        Assert.DoesNotContain("Avalonia.Controls.TopLevel", names);
        Assert.DoesNotContain("Avalonia.Controls.Primitives.RangeBase", names);
        Assert.DoesNotContain("Avalonia.Controls.Primitives.AdornerLayer", names);
        Assert.DoesNotContain("Avalonia.Media.SolidColorBrush", names);
        Assert.DoesNotContain("System.String", names);
        // Concrete since Avalonia 12: a tag. The runtime's own container for generated code is not one to write.
        Assert.Contains("Avalonia.Controls.Panel", names);
        Assert.DoesNotContain("Arazor.Runtime.ArazorHost", names);
    }

    [Fact]
    public void A_tag_is_looked_up_among_what_the_file_sees()
    {
        // Every file sees Avalonia.Controls; a file sees the components in its own namespace.
        var (binder, page) = Open("@namespace App.Views\n\n<Counter />\n\n@code { }\n");
        var seen = Names(binder, page);
        Assert.Contains("Avalonia.Controls.ListBox", seen);
        Assert.Contains("App.Views.Counter", seen);
        Assert.DoesNotContain("Avalonia.Controls.Shapes.Ellipse", seen);
        Assert.NotNull(binder.DeclarationOf(Tag(binder, page, "Counter").Type!));

        // A @namespace takes the file out of the component's namespace; a @using brings a namespace in.
        (binder, page) = Open("@using Avalonia.Controls.Shapes\n\n@namespace App.Pages\n\n<StackPanel />\n\n@code { }\n");
        seen = Names(binder, page);
        Assert.Contains("Avalonia.Controls.Shapes.Ellipse", seen);
        Assert.DoesNotContain("App.Views.Counter", seen);

        (binder, page) = Open("@using App.Views\n\n<Counter />\n\n@code { }\n");
        Assert.Contains("App.Views.Counter", Names(binder, page));

        // A component named as a control is what the name means in its own namespace: it is the one offered, once.
        (binder, page) = Open("<Button />\n\n@code { }\n", "<TextBlock />\n\n@code { }\n", "Button");
        var offered = binder.TagsInScope(page);
        var button = Assert.Single(offered, type => type.Name == "Button");
        Assert.NotNull(binder.DeclarationOf(button));
        Assert.Equal(ArzKind.Component, Tag(binder, page, "Button").Kind);
    }

    [Fact]
    public void The_properties_offered_are_the_ones_an_attribute_can_set()
    {
        var (binder, page) = Open("<StackPanel />\n\n@code { }\n");
        var listBox = Tag(binder, page, "ListBox");
        var members = binder.SettableProperties(page, listBox);
        var names = members.Select(member => member.Name).ToList();

        Assert.Contains("ItemsSource", names);
        Assert.Contains("SelectedIndex", names);
        Assert.Contains("Height", names); // inherited
        Assert.Contains("Classes", names); // has no setter: names are appended
        Assert.DoesNotContain("Bounds", names);
        Assert.DoesNotContain("Parent", names);
        Assert.DoesNotContain("TemplatedParent", names);
        Assert.Equal(names.Count, names.Distinct(StringComparer.Ordinal).Count());
        foreach (var member in members) Assert.NotNull(binder.ResolveProperty(page, listBox, member.Name, out _));

        // A tag that is not resolved has nothing to offer, and does not fail.
        Assert.Empty(binder.SettableProperties(page, Tag(binder, page, "NoSuchControl")));
    }

    [Fact]
    public void The_events_offered_are_the_ones_a_handler_can_be_written_for()
    {
        var (binder, page) = Open("<StackPanel />\n\n@code { }\n");
        var buttonTag = Tag(binder, page, "Button");
        var borderTag = Tag(binder, page, "Border");
        var button = binder.Events(buttonTag).Select(handler => handler.Name).ToList();
        var border = binder.Events(borderTag).Select(handler => handler.Name).ToList();

        Assert.Contains("Click", button); // Click is a Button's, not a Border's
        Assert.DoesNotContain("Click", border);
        Assert.Contains("PointerPressed", border);
        Assert.Equal(button.Count, button.Distinct(StringComparer.Ordinal).Count());
        foreach (var name in button) Assert.NotNull(binder.ResolveEvent(buttonTag, name));
        foreach (var name in border) Assert.NotNull(binder.ResolveEvent(borderTag, name));
    }

    [Fact]
    public void The_attached_properties_offered_are_the_setters_of_their_owner()
    {
        var (binder, page) = Open("<StackPanel />\n\n@code { }\n");
        var tag = Tag(binder, page, "ListBox");
        var grid = binder.AttachedProperties(page, "Grid").Select(setter => setter.Name).ToList();
        var scroll = binder.AttachedProperties(page, "ScrollViewer").Select(setter => setter.Name).ToList();

        Assert.Contains("SetRow", grid);
        Assert.Contains("SetColumn", grid);
        Assert.Contains("SetRowSpan", grid);
        Assert.Contains("SetColumnSpan", grid);
        Assert.Contains("SetVerticalScrollBarVisibility", scroll);

        // Each is what "Owner.Name" resolves to as an attached property.
        foreach (var setter in grid) Assert.True(binder.ResolveProperty(page, tag, "Grid." + setter.Substring(3), out _)?.IsAttached == true, setter);
        foreach (var setter in scroll) Assert.True(binder.ResolveProperty(page, tag, "ScrollViewer." + setter.Substring(3), out _)?.IsAttached == true, setter);
        Assert.Empty(binder.AttachedProperties(page, "NoSuchType"));
    }

    [Fact]
    public void The_callbacks_of_a_component_are_its_delegate_properties()
    {
        var (binder, page) = Open("@namespace App.Views\n\n<Counter />\n\n@code { }\n");
        var callbacks = binder.Callbacks(page, Tag(binder, page, "Counter")).ToDictionary(pair => pair.Name, pair => pair.Member.Name);
        Assert.Equal("OnTick", callbacks["Tick"]); // written @onTick
        Assert.Equal("Header", callbacks["Header"]);
        Assert.Equal("Reset", callbacks["Reset"]); // of "Reset" and "OnReset", the one named as written
        Assert.DoesNotContain("Step", callbacks); // an int is no callback
    }

    [Fact]
    public void What_bind_can_be_written_for_has_a_changed_event_or_is_the_default()
    {
        var (binder, page) = Open("<StackPanel />\n\n@code { }\n");
        foreach (var tagName in new[] { "TextBox", "CheckBox", "ListBox" })
        {
            var tag = Tag(binder, page, tagName);
            var names = binder.BindableProperties(page, tag).Select(member => member.Name).ToList();
            Assert.Contains(ArzTarget.DefaultBindPropertyOf(tagName)!, names);
            foreach (var name in names)
            {
                Assert.Contains(binder.SettableProperties(page, tag), member => member.Name == name);
                Assert.True(binder.ResolveEvent(tag, name + "Changed") != null || name == ArzTarget.DefaultBindPropertyOf(tagName), tagName + "." + name);
            }
        }
        var checkBox = Tag(binder, page, "CheckBox");
        Assert.Contains(binder.BindableProperties(page, checkBox).Select(member => member.Name), name => name == "IsChecked");
        // What has a Changed event and is not something typed in is not offered for binding.
        var textBox = binder.BindableProperties(page, Tag(binder, page, "TextBox")).Select(member => member.Name).ToList();
        Assert.Equal(new[] { "Text" }, textBox);
        Assert.Equal(new[] { "SelectedIndex" }, binder.BindableProperties(page, Tag(binder, page, "ListBox")).Select(member => member.Name));
    }

    [Fact]
    public void The_names_of_brushes_are_offered_for_a_brush_and_nothing_for_a_number()
    {
        var (binder, page) = Open("<StackPanel />\n\n@code { }\n");
        var members = binder.SettableProperties(page, Tag(binder, page, "TextBlock")).ToDictionary(member => member.Name);

        var brushes = binder.ColorNames(members["Foreground"]);
        Assert.Contains(("Brushes", "Red"), brushes);
        Assert.Contains(("Brushes", "DodgerBlue"), brushes);
        Assert.Contains(("Brushes", "Transparent"), brushes);
        Assert.Equal(brushes.Count, brushes.Select(name => name.Name).Distinct(StringComparer.Ordinal).Count());
        Assert.Empty(binder.ColorNames(members["Height"]));
    }

    [Fact]
    public void Another_declaration_takes_the_place_of_the_one_a_file_had_or_fills_one_it_had_none()
    {
        var (binder, page) = Open("@namespace App.Views\n\n<StackPanel />\n\n@code { }\n");
        Assert.DoesNotContain(binder.TagsInScope(page), type => type.Name == "Ellipse");

        // The same file, as the editor has it now: with a @using it did not have.
        var now = ArzFile.Parse(page.Path, "@namespace App.Views\n@using Avalonia.Controls.Shapes\n\n<StackPanel />\n\n@code { }\n", page.RootNamespace);
        var derived = binder.WithDeclaration(new Emitter(now, now.Document!).BuildDeclarations());
        Assert.Contains(derived.TagsInScope(now), type => type.Name == "Ellipse");
        Assert.NotNull(derived.ResolveTag(now, "Ellipse").Type);

        // The one it was made from is as it was.
        Assert.DoesNotContain(binder.TagsInScope(page), type => type.Name == "Ellipse");

        // A file that did not parse in the run had no declaration: it gets one, and the others are still there.
        var fresh = ArzFile.Parse("/src/Views/Fresh.arazor", "@namespace App.Views\n\n<StackPanel />\n\n@code { }", page.RootNamespace);
        var with = derived.WithDeclaration(new Emitter(fresh, fresh.Document!).BuildDeclarations());
        Assert.Contains(with.TagsInScope(fresh), type => type.Name == "ListBox");
        Assert.Contains(with.TagsInScope(now), type => type.Name == "Counter");
    }
}
