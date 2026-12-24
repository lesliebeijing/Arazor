using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Arazor.Generator;
using Microsoft.CodeAnalysis;

namespace Arazor.LanguageServer;

/// <summary>
/// What can be written on the tags of a project, made once per tag and per type and kept while the project is
/// looked at the same way. Not for two threads at once: the session asks one thing at a time.
/// </summary>
internal sealed class CompletionCache
{
    private readonly Dictionary<string, Candidate[]> _made = new(StringComparer.Ordinal);

    public Candidate[] Made(string key, Func<IEnumerable<Candidate>> make)
    {
        if (!_made.TryGetValue(key, out var made)) _made[key] = made = make().ToArray();
        return made;
    }
}

/// <summary>Something that can be written, before where it goes is known.</summary>
internal readonly record struct Candidate(string Label, int Kind, string? Detail, string? Documentation, string Sort)
{
    /// <summary>True of what is written without a value: a flag, <c>@autofocus</c>.</summary>
    public bool Flag { get; init; }

    /// <summary>
    /// True of an attribute whose value is picked from a list (<see cref="Completion.OfType"/>): once it is written,
    /// the editor asks for that list at once. Only then: asked with nothing of Arazor's to show, the editor of VS Code
    /// shows words of the document instead.
    /// </summary>
    public bool Chosen { get; init; }
}

/// <summary>
/// What can be written where the cursor is, from what the project binds the names around it to. Only what the
/// build accepts is offered: a tag offered resolves, an attribute offered is a property an attribute can set.
/// </summary>
internal static class Completion
{
    // What the protocol counts a completion item as.
    private const int ClassKind = 7, VariableKind = 6, PropertyKind = 10, KeywordKind = 14, ColorKind = 16, EnumMemberKind = 20, ConstantKind = 21, EventKind = 23;

    private static readonly SymbolDisplayFormat Minimal = SymbolDisplayFormat.MinimallyQualifiedFormat;
    private static readonly SymbolDisplayFormat Full = SymbolDisplayFormat.FullyQualifiedFormat;
    private const string Binding = "**双向绑定**：控件上的值写回目标，目标变了控件跟着变。";

    private static readonly Candidate[] Content =
    {
        new("Children", EnumMemberKind, "@content", null, "Children"), new("Items", EnumMemberKind, "@content", null, "Items"),
        new("Child", EnumMemberKind, "@content", null, "Child"), new("Content", EnumMemberKind, "@content", null, "Content"),
        new("Text", EnumMemberKind, "@content", null, "Text"),
    };

    /// <param name="parsed">
    /// The file as the project last parsed it whole, next to <paramref name="file"/> which is only what the cursor's
    /// surroundings are made into: what is said of the file as a whole — the classes its view gives its controls — is read from it.
    /// </param>
    public static IReadOnlyList<CompletionItem>? At(ArzBinder? binder, ArzFile file, CompletionCache cache, Spot spot, DocumentText document, ArzFile? parsed)
    {
        // The chosen text goes in place of the word the cursor is in.
        var range = document.RangeOf(spot.Start, spot.End - spot.Start);
        var items = spot.Kind switch
        {
            SpotKind.TagName => Tags(binder, file, cache, spot, range, document),
            SpotKind.AttributeName => Attributes(binder, file, cache, spot, range),
            _ => Values(binder, file, cache, spot, range, parsed, document),
        };
        return items.Count == 0 ? null : items;
    }

    // --- tags ---

    private static List<CompletionItem> Tags(ArzBinder? binder, ArzFile file, CompletionCache cache, Spot spot, TextRange range, DocumentText document)
    {
        var items = new List<CompletionItem>();
        if (binder == null) return items;
        // A tag whose ">" is not typed yet comes as a pair, the cursor between the two.
        var pair = !spot.TagClosed;
        string Text(string name) => pair ? name + ">$0</" + name + ">" : name;
        foreach (var candidate in cache.Made("tags", () => TagCandidates(binder, file)))
        {
            if (!Matches(candidate.Label, spot.Prefix)) continue;
            items.Add(new CompletionItem(candidate.Label, candidate.Kind, candidate.Detail, candidate.Documentation, candidate.Sort, Text(candidate.Label), pair, range));
        }
        // What no file sees, behind them all, and once three letters are typed: with the @using that brings it in scope.
        if (spot.Prefix.Length < 3) return InOrder(items);
        var (offset, head, tail) = Usings.WhereATypeIsImported(document.Text, document.Text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n");
        foreach (var type in binder.TagsOutOfScope(file))
        {
            if (!Matches(type.Name, spot.Prefix)) continue;
            var ns = type.ContainingNamespace.ToDisplayString();
            items.Add(new CompletionItem(type.Name, ClassKind, ns, SymbolText.Documentation(SymbolText.TypeLine(type), type)
                + (type.ContainingNamespace.IsGlobalNamespace ? string.Empty : "\n\n**接受后在本文件顶部加一行** `" + head + ns + Usings.Terminator(document.Text) + "`。"),
                "3" + type.Name, Text(type.Name), pair, range)
            {
                Additional = type.ContainingNamespace.IsGlobalNamespace ? [] : [new TextChange(document.RangeOf(offset, 0), head + ns + tail)],
            });
        }
        return InOrder(items);
    }

    /// <summary>The components of the project first, then the controls, each by name.</summary>
    private static IEnumerable<Candidate> TagCandidates(ArzBinder binder, ArzFile file)
        => binder.TagsInScope(file).Select(type =>
        {
            var declaration = binder.DeclarationOf(type);
            var place = declaration == null
                ? (type.ContainingNamespace.IsGlobalNamespace ? string.Empty : type.ContainingNamespace.ToDisplayString())
                : Path.GetFileName(declaration.File.Path);
            return new Candidate(type.Name, ClassKind, place, SymbolText.Documentation(SymbolText.TypeLine(type), type),
                (declaration == null ? "2" : "1") + type.Name);
        });

    // --- attributes ---

    private static List<CompletionItem> Attributes(ArzBinder? binder, ArzFile file, CompletionCache cache, Spot spot, TextRange range)
    {
        var items = new List<CompletionItem>();
        var prefix = spot.Prefix;
        var dot = prefix.LastIndexOf('.');
        IEnumerable<Candidate> candidates;
        if (binder != null && dot >= 0)
        {
            // "Grid.R": the attached properties of the owner typed so far, written with the owner.
            var owner = prefix.Substring(0, dot);
            candidates = cache.Made("attached:" + owner, () => Attached(binder, file, cache, owner));
        }
        else
        {
            var tag = binder?.ResolveTag(file, spot.Tag);
            var parent = binder != null && spot.Parent != null ? binder.ResolveTag(file, spot.Parent) : null;
            // A slot goes into a component, or into what is not known not to be one.
            var slotGoes = spot.Parent != null && (parent == null || parent.Type == null || parent.Kind == ArzKind.Component);
            // The slots of the component this element lies directly in, looked out once (the value of @slot asks for them again).
            var slots = parent is { Type: not null, Kind: ArzKind.Component }
                ? cache.Made("slots:" + spot.Parent, () => Slots(binder!, file, parent))
                : [];
            // The template parameters of the component this element lies directly in: its content is one of theirs.
            var templates = parent is { Type: not null, Kind: ArzKind.Component }
                ? cache.Made("templates:" + spot.Parent, () => binder!.SettableProperties(file, parent).Where(member => binder.ContextOf(member.Type) != null).Select(member => Property(member, member.Name, member.Name)))
                : [];
            candidates = Directives(binder, file, tag, slotGoes, slots.Length > 0, templates.Length > 0, spot);
            // Of a rule, only what a rule can say: no event, nothing to bind.
            if (tag != null) candidates = candidates.Concat(cache.Made((spot.InStyle ? "rule:" : "attributes:") + spot.Tag,
                () => spot.InStyle ? OfRule(binder!, file, tag) : OfTag(binder!, file, tag, cache)));
        }

        foreach (var candidate in candidates)
        {
            if (!Matches(candidate.Label, prefix) || spot.Written.Contains(candidate.Label)) continue;
            // The value comes with the name, in quotes the cursor is put inside; not behind an "=" that is there.
            // The list the value is picked from is asked for once the attribute is written, and only when there is one.
            var withValue = !candidate.Flag && !spot.ValueFollows;
            items.Add(new CompletionItem(candidate.Label, candidate.Kind, candidate.Detail, candidate.Documentation, candidate.Sort,
                withValue ? candidate.Label + "=\"$1\"$0" : candidate.Label, withValue, range) { Suggest = withValue && candidate.Chosen });
        }
        return InOrder(items);
    }

    private static IEnumerable<Candidate> Attached(ArzBinder binder, ArzFile file, CompletionCache cache, string owner)
        => binder.AttachedProperties(file, owner).Select(setter =>
        {
            var name = setter.Name.Substring(3);
            var member = new ArzMember { Name = name, Type = setter.Parameters[1].Type, IsAttached = true, AttachedSetter = setter };
            return new Candidate(owner + "." + name, PropertyKind, setter.Parameters[1].Type.ToDisplayString(Minimal),
                SymbolText.Documentation(SymbolText.PropertyLine(member), setter), "1" + owner + "." + name) { Chosen = PickedFromAList(binder, cache, member) };
        });

    /// <summary>
    /// The directives the element takes. Each is offered where the build accepts it, and only there: <c>@key</c>
    /// on the root element of a <c>@foreach</c>, <c>@slot</c> directly in a component (<paramref name="slotGoes"/>;
    /// <paramref name="hasSlots"/> when the component is known and has one), <c>@template</c> on an items control and on a
    /// child of a component that has a template parameter (<paramref name="hasTemplates"/>), <c>@bind</c> on a component
    /// that has the one parameter to bind, and <c>@bind:after</c> where a binding is written.
    /// </summary>
    private static IEnumerable<Candidate> Directives(ArzBinder? binder, ArzFile file, ArzTag? tag, bool slotGoes, bool hasSlots, bool hasTemplates, Spot spot)
    {
        if (spot.InStyle)
        {
            // The flags of a rule: where the rules nested in it find their controls.
            yield return new Candidate("@child", KeywordKind, null, Help("@child", inRule: true), "2@child") { Flag = true };
            yield return new Candidate("@template", KeywordKind, null, Help("@template", inRule: true), "2@template") { Flag = true };
            yield return new Candidate("@when", KeywordKind, "属性=值", "**`@when`**：按属性的值选择控件，写成 `@when=\"IsEnabled=true\"`（属性值和设置时一样在编译期转换）。一条规则一个条件，要更多条件就嵌套规则。", "2@when");
            yield break;
        }
        yield return new Candidate("@autofocus", KeywordKind, null, Help("@autofocus"), "2@autofocus") { Flag = true };
        // What a control binds by default is known by its name, types or no types.
        if (tag?.Kind != ArzKind.Component && ArzTarget.DefaultBindPropertyOf(spot.Tag) is { } byDefault)
            yield return new Candidate("@bind", KeywordKind, "默认属性 " + byDefault, "**双向绑定**，默认绑定的是 `" + byDefault + "`（写 `@bind-\"" + byDefault + "\"` 一样）：控件上的值写回目标，目标变了控件跟着变。", "2@bind");
        // A component binds the one parameter that has a callback handing its value back.
        if (tag is { Kind: ArzKind.Component, Type: not null } && binder != null && binder.BindableProperties(file, tag) is [var only])
            yield return new Candidate("@bind", KeywordKind, "默认参数 " + only.Name, "**双向绑定**，默认绑定的是 `" + only.Name + "`（写 `@bind-\"" + only.Name + "\"` 一样）：值交给组件的参数，组件用它的 `" + only.Name + "Changed" + "` 回调把新值交回来。", "2@bind");
        // What a binding listens to is one of the control's events; a component's callback is its own.
        if (tag?.Type != null && tag?.Kind != ArzKind.Component && spot.Written.Any(name => name == "@bind" || name.StartsWith("@bind-", StringComparison.Ordinal)))
            yield return new Candidate("@bind:event", KeywordKind, null, Help("@bind:event"), "2@bind:event") { Chosen = true };
        // What runs once the binding wrote the target back, and how the text of its two sides is written and read.
        if (spot.Written.Any(name => name == "@bind" || name.StartsWith("@bind-", StringComparison.Ordinal)))
        {
            yield return new Candidate("@bind:after", KeywordKind, null, Help("@bind:after"), "2@bind:after");
            yield return new Candidate("@bind:format", KeywordKind, null, Help("@bind:format"), "2@bind:format");
            yield return new Candidate("@bind:converter", KeywordKind, null, Help("@bind:converter"), "2@bind:converter");
        }
        yield return new Candidate("@content", KeywordKind, null, Help("@content"), "2@content") { Chosen = true };
        if (spot.RowRoot) yield return new Candidate("@key", KeywordKind, null, Help("@key"), "2@key");
        yield return new Candidate("@ref", KeywordKind, null, Help("@ref"), "2@ref");
        // A slot goes into a component; in a control of another kind there is nothing to put it into.
        if (slotGoes) yield return new Candidate("@slot", KeywordKind, null, Help("@slot"), "2@slot") { Chosen = hasSlots };
        if (tag?.Kind == ArzKind.Items) yield return new Candidate("@template", KeywordKind, null, Help("@template"), "2@template");
        else if (hasTemplates) yield return new Candidate("@template", KeywordKind, null, "**`@template`**：" + Directive.TemplateInSlot, "2@template") { Chosen = true };
    }

    /// <param name="inRule">The flag of a rule in a <c>@style</c> block, which means something else than the directive of a view.</param>
    private static string Help(string directive, bool inRule = false)
        => "**`" + directive + "`**：" + (inRule ? Directive.HelpInRule[directive] : Directive.Help[directive]);

    /// <summary>
    /// What a rule in a <c>@style</c> block may say of a type: the classes and the name it selects by, and the
    /// properties a setter can set — those with a key behind them, which a plain property has not.
    /// </summary>
    private static IEnumerable<Candidate> OfRule(ArzBinder binder, ArzFile file, ArzTag tag)
        => binder.SettableProperties(file, tag)
            .Where(member => member.IsClasses || member.PropertyKey != null)
            .Select(member => Property(member, member.Name, (member.IsClasses ? "0" : "1") + member.Name));

    /// <summary>The properties an attribute can set, the events, and what binding can be written for.</summary>
    private static IEnumerable<Candidate> OfTag(ArzBinder binder, ArzFile file, ArzTag tag, CompletionCache cache)
    {
        foreach (var member in binder.SettableProperties(file, tag))
            yield return Property(member, member.Name, "1" + member.Name) with { Chosen = PickedFromAList(binder, cache, member) };
        if (tag.Type == null) yield break;
        if (tag.Kind == ArzKind.Component)
        {
            // "@onTick" on a component is its property "Tick" or "OnTick".
            foreach (var (name, member) in binder.Callbacks(file, tag))
                yield return new Candidate("@on" + name, EventKind, member.Type.ToDisplayString(Minimal), SymbolText.Documentation(SymbolText.PropertyLine(member), member.Symbol), "3" + name);
            // "@bind-Value" where the component has "ValueChanged" to hand the value back.
            foreach (var member in binder.BindableProperties(file, tag))
                yield return new Candidate("@bind-" + member.Name, KeywordKind, member.Type.ToDisplayString(Minimal),
                    SymbolText.Documentation(SymbolText.PropertyLine(member), member.Symbol) + "\n\n" + Binding + "\n\n组件用它的 `" + binder.ChangeCallbackOf(file, tag, member.Name, member, out _)?.Name + "` 回调交回新值。", "2@bind-" + member.Name);
            // What gives the component a type argument ("TItem=\"TodoItem\""): one for each of its type parameters, before the rest.
            foreach (var parameter in tag.Type.TypeParameters)
                yield return new Candidate(parameter.Name, PropertyKind, "类型实参", Hover.TypeParameter(parameter), "0" + parameter.Name) { Chosen = true };
            yield break;
        }
        foreach (var handler in binder.Events(tag))
            yield return new Candidate("@on" + handler.Name, EventKind, handler.Type.ToDisplayString(Minimal), SymbolText.Documentation(SymbolText.EventLine(handler), handler), "3on" + handler.Name);
        foreach (var member in binder.BindableProperties(file, tag))
            yield return new Candidate("@bind-" + member.Name, KeywordKind, member.Type.ToDisplayString(Minimal),
                SymbolText.Documentation(SymbolText.PropertyLine(member), member.Symbol) + "\n\n" + Binding, "2@bind-" + member.Name);
    }

    private static Candidate Property(ArzMember member, string label, string sort)
        => new(label, PropertyKind, member.Type.ToDisplayString(Minimal), SymbolText.Documentation(SymbolText.PropertyLine(member), member.Symbol ?? (ISymbol?)member.Type), sort);

    /// <summary>
    /// Whether the value of a member is picked from a list, which is what <see cref="OfType"/> has for it when there
    /// is more to it than the one size "Auto". Only then is a list opened once the attribute is written. The list is
    /// the one the value itself is asked for, kept per type.
    /// </summary>
    private static bool PickedFromAList(ArzBinder binder, CompletionCache cache, ArzMember member)
        => cache.Made(ValuesOf(member), () => OfType(binder, member)).Length > 1;

    private static string ValuesOf(ArzMember member) => "values:" + member.Type.ToDisplayString(Full);

    // --- values ---

    private static List<CompletionItem> Values(ArzBinder? binder, ArzFile file, CompletionCache cache, Spot spot, TextRange range, ArzFile? parsed, DocumentText document)
    {
        var items = new List<CompletionItem>();
        // The value of @when is "Property=value", with | and ! around it: after the "=" a fixed list of the
        // property's values is what there is to complete, the word only.
        if (spot.Attribute == "@when" && spot.InStyle && binder != null) return WhenValues(binder, file, cache, spot, document);
        // A value begun as anything but a word is not a name from a list: an expression, a list of numbers.
        // var(... is the one prefix that is not a word: the design variables are offered inside its parentheses.
        var readingVariable = StartsVarRead(spot.Prefix, out var variableAt);
        if (spot.Attribute is not { } attribute || (!IsWord(spot.Prefix) && !readingVariable)) return items;

        Candidate[] made;
        var canReadVariable = false;
        var tag = binder?.ResolveTag(file, spot.Tag);
        if (attribute == "@content") made = Content;
        // Classes: the names the file already uses, the other way round — a control takes those its rules select by, a rule those its view gives.
        else if (attribute == ArzTarget.ClassesAttribute) made = cache.Made(spot.InStyle ? "classes:of-the-view" : "classes:of-the-rules", () => ClassNames(parsed, spot.InStyle));
        else if (binder == null) return items;
        else if (attribute == "@bind:event" && tag?.Type != null) made = cache.Made("events:" + spot.Tag, () => Events(binder, tag));
        else if (attribute == "@slot" && spot.Parent != null && binder.ResolveTag(file, spot.Parent) is { Type: not null, Kind: ArzKind.Component } parent)
            made = cache.Made("slots:" + spot.Parent, () => Slots(binder, file, parent));
        // What a component's tag gives for one of its type parameters is the name of a type the file can write.
        else if (tag?.Type is { TypeParameters.Length: > 0 } definition && definition.TypeParameters.Any(parameter => parameter.Name == attribute))
            made = cache.Made("type-argument:" + spot.Tag + ":" + attribute, () => binder.TypesNamedInScope(file)
                .Select(type => new Candidate(type.Name, CSharpCompletion.KindOf(type), CSharpCompletion.WhereOf(type), SymbolText.Documentation(SymbolText.TypeLine(type), type), type.Name)).ToArray());
        else if (tag?.Type != null && binder.ResolveProperty(file, tag, attribute, out _) is { } member)
        {
            made = cache.Made(ValuesOf(member), () => OfType(binder, member));
            // What a value can read of the application's theme: a design variable, for a property that takes the literal of
            // its type. Not kept: the theme of the project is read as it is now, each time it is asked for.
            if (binder.Variables.Count > 0 && binder.ReadsVariables(member))
            {
                made = made.Concat(VariableReads(binder)).ToArray();
                canReadVariable = true;
            }
        }
        else return items;

        var prefix = spot.Prefix;
        if (readingVariable)
        {
            // Only a property that can read a design variable has the var(...) candidates; replace the whole read, so
            // an existing name and its closing ")" are not left behind.
            if (!canReadVariable) return items;
            made = made.Where(candidate => candidate.Label.StartsWith("var(", StringComparison.Ordinal)).ToArray();
            // Spaces inside the call ("var( Surface") are the syntax's, not part of the name being typed.
            prefix = "var(" + spot.Prefix.Substring(variableAt + "var(".Length).Trim();
            range = VarReadRange(document, spot.Start + variableAt);
        }

        // Inside quotes that are typed already the value alone goes; after a "=" the quotes come with it. The list
        // keeps the order it was made in (the members of an enum as they were declared): an editor orders a list
        // by the text it is given for that, which is otherwise the label.
        var order = 0;
        foreach (var candidate in made)
        {
            if (!Matches(candidate.Label, prefix)) continue;
            items.Add(new CompletionItem(candidate.Label, candidate.Kind, candidate.Detail, candidate.Documentation, (order++).ToString("D4"),
                spot.Quoted ? candidate.Label : "\"" + candidate.Label + "\"", false, range));
        }
        return items;
    }

    /// <summary>
    /// The values after the "=" in one branch of a rule's <c>@when</c> ("IsEnabled=fa|" — the branch from the last
    /// pipe): those the property's type has a fixed list of, as a literal has them. A branch with no "=" yet has
    /// nothing to complete here.
    /// </summary>
    private static List<CompletionItem> WhenValues(ArzBinder binder, ArzFile file, CompletionCache cache, Spot spot, DocumentText document)
    {
        var items = new List<CompletionItem>();
        var prefix = spot.Prefix;
        var branchAt = prefix.LastIndexOf('|') + 1;
        var branch = prefix.Substring(branchAt);
        var equals = branch.IndexOf('=');
        if (equals < 0) return items;
        var name = branch.Substring(0, equals).Trim().TrimStart('!').Trim();
        var tag = binder.ResolveTag(file, spot.Tag);
        if (name.Length == 0 || tag.Type == null || binder.ResolveProperty(file, tag, name, out _) is not { } member) return items;
        var typedAt = equals + 1;
        while (typedAt < branch.Length && char.IsWhiteSpace(branch[typedAt])) typedAt++;
        var typed = branch.Substring(typedAt);
        if (!IsWord(typed)) return items;
        var start = spot.Start + branchAt + typedAt;
        var range = document.RangeOf(start, typed.Length);
        var order = 0;
        foreach (var candidate in cache.Made(ValuesOf(member), () => OfType(binder, member)))
        {
            if (!Matches(candidate.Label, typed)) continue;
            items.Add(new CompletionItem(candidate.Label, candidate.Kind, candidate.Detail, candidate.Documentation, (order++).ToString("D4"), candidate.Label, false, range));
        }
        return items;
    }

    /// <summary>Each design variable of the theme as a value reads it ("var(Surface)"), with what it is for each theme.</summary>
    private static IEnumerable<Candidate> VariableReads(ArzBinder binder)
        => binder.Variables.Select(variable => new Candidate("var(" + variable.Key + ")", VariableKind, "@theme",
            variable.Value.Light + (variable.Value.Dark is { } dark ? " / " + dark : null), "var(" + variable.Key + ")"));

    /// <summary>
    /// The class names a <c>Classes</c> attribute can be given here: in a rule, those the view of the file gives its
    /// controls; in the view, those the rules of its <c>@style</c> block select by.
    /// </summary>
    private static IEnumerable<Candidate> ClassNames(ArzFile? file, bool inRule)
    {
        if (file?.Document is not { } parsed) return [];
        var names = new List<string>();
        if (inRule)
        {
            var view = parsed.Root;
            var elements = view == null ? [] : Naming.Under(view).OfType<ArzElement>();
            foreach (var element in elements)
            {
                foreach (var byClass in element.Attributes.OfType<ArzLiteralAttribute>().Where(attribute => attribute.Name == ArzTarget.ClassesAttribute))
                {
                    foreach (var token in byClass.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (token.Length > 0 && !token.StartsWith(':')) names.Add(token.Split(':')[0]);
                    }
                }
            }
        }
        else
        {
            foreach (var element in parsed.Styles.SelectMany(rule => Naming.Under(rule)).OfType<ArzElement>())
            {
                foreach (var byClass in element.Attributes.OfType<ArzLiteralAttribute>().Where(attribute => attribute.Name == ArzTarget.ClassesAttribute))
                {
                    names.AddRange(byClass.Value.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)
                        .Select(token => token.Split(':')[0]).Where(name => name.Length > 0));
                }
            }
        }
        var where = inRule ? "视图里的类名" : "本文件 @style 里的规则";
        return names.Distinct().Select(name => new Candidate(name, ClassKind, where, null, name));
    }

    private static IEnumerable<Candidate> Events(ArzBinder binder, ArzTag tag)
        => binder.Events(tag).Select(handler => new Candidate(handler.Name, EventKind, "event", SymbolText.Documentation(SymbolText.EventLine(handler), handler), handler.Name));

    /// <summary>A slot is a property of the component that takes a factory: one that is delegate-typed.</summary>
    private static IEnumerable<Candidate> Slots(ArzBinder binder, ArzFile file, ArzTag component)
        => binder.SettableProperties(file, component)
            .Where(member => member.Type is INamedTypeSymbol { TypeKind: TypeKind.Delegate })
            .Select(member => Property(member, member.Name, member.Name));

    /// <summary>
    /// What a literal of a type can be when it is a fixed set: the members of an enum, <c>True</c> and <c>False</c>,
    /// <c>Auto</c> for a size, the brushes, the colors.
    /// </summary>
    private static Candidate[] OfType(ArzBinder binder, ArzMember member)
    {
        var type = member.Type;
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable) type = nullable.TypeArguments[0];
        if (type is INamedTypeSymbol { TypeKind: TypeKind.Enum } enumeration)
        {
            // By what the members are worth, which is the order they were declared in.
            return enumeration.GetMembers().OfType<IFieldSymbol>().Where(field => field.HasConstantValue).OrderBy(field => field.ConstantValue, Comparer<object?>.Default)
                .Select(field => new Candidate(field.Name, EnumMemberKind, enumeration.ToDisplayString(Minimal),
                    SymbolText.Documentation(enumeration.Name + "." + field.Name, field), field.Name)).ToArray();
        }
        if (type.SpecialType == SpecialType.System_Boolean)
            return [new("True", ConstantKind, "bool", null, "True"), new("False", ConstantKind, "bool", null, "False")];
        if (type.SpecialType is SpecialType.System_Double or SpecialType.System_Single)
            // What the build makes of "Auto": the size is the control's own, not a number.
            return [new("Auto", ConstantKind, type.ToDisplayString(Minimal) + ".NaN", null, "Auto")];
        return binder.ColorNames(member).OrderBy(name => name.Name, StringComparer.Ordinal)
            .Select(name => new Candidate(name.Name, ColorKind, name.Holder + "." + name.Name, null, name.Name)).ToArray();
    }

    // --- ---

    /// <summary>In the order the editor is told to show them in, which is the order they come in too.</summary>
    private static List<CompletionItem> InOrder(List<CompletionItem> items)
    {
        items.Sort((first, second) => string.CompareOrdinal(first.SortText, second.SortText));
        return items;
    }

    private static bool Matches(string label, string prefix) => label.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);

    private static bool IsWord(string text)
    {
        foreach (var c in text)
        {
            if (!ArzLex.IsIdentPart(c) && c != '#') return false;
        }
        return true;
    }

    /// <summary>
    /// Whether a value being written is inside a <c>var(…)</c> read: optional spaces, then "var(", then the
    /// identifier being typed. The position of the "var(" is relative to the start of the value.
    /// </summary>
    private static bool StartsVarRead(string prefix, out int start)
    {
        start = 0;
        while (start < prefix.Length && char.IsWhiteSpace(prefix[start])) start++;
        if (start + 4 > prefix.Length || string.CompareOrdinal(prefix, start, "var(", 0, 4) != 0) return false;
        for (var i = start + 4; i < prefix.Length; i++)
            if (!char.IsWhiteSpace(prefix[i]) && !ArzLex.IsIdentPart(prefix[i])) return false;
        return true;
    }

    /// <summary>The whole <c>var(Name)</c> a read is being completed in, through its ")" where it is written.</summary>
    private static TextRange VarReadRange(DocumentText document, int start)
    {
        var text = document.Text;
        var i = start + "var(".Length;
        while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
        while (i < text.Length && ArzLex.IsIdentPart(text[i])) i++;
        var end = i;
        var close = i;
        while (close < text.Length && char.IsWhiteSpace(text[close])) close++;
        if (close < text.Length && text[close] == ')') end = close + 1;
        return document.RangeOf(start, end - start);
    }
}
