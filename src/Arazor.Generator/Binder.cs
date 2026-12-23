using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Arazor.Generator;

/// <summary>Where the children of an element go.</summary>
internal enum ArzKind
{
    /// <summary>A panel: children are added to <c>Panel.Children</c>.</summary>
    Children,

    /// <summary>A list content property (<c>ItemsControl.Items</c> and the like).</summary>
    Items,

    /// <summary>A single <c>object</c>-typed content property: raw text is allowed.</summary>
    Content,

    /// <summary>A single <c>Control</c>-typed content property: text is wrapped in a TextBlock.</summary>
    Child,

    /// <summary>Text content is assigned to the <c>Text</c> property (TextBlock, Run).</summary>
    Text,

    /// <summary>An inline collection (Span, Bold, …): children are Avalonia Inline objects in <c>Inlines</c>.</summary>
    Inlines,

    /// <summary>An Arazor component: attributes are its properties, children are slot factories.</summary>
    Component,

    /// <summary>No child content supported.</summary>
    Leaf,
}

/// <summary>
/// The class shell of one .arazor file (members only, no <c>Build()</c> body). It is added to a copy of the
/// user compilation so that Arazor components and their parameters are resolvable in the same generator pass.
/// </summary>
internal sealed class ArzDeclaration
{
    public ArzDeclaration(ArzFile file, string className, string ns, string source, int position)
    {
        File = file;
        ClassName = className;
        Namespace = ns;
        Source = source;
        Position = position;
    }

    public ArzFile File { get; }
    public string ClassName { get; }

    /// <summary>Namespace of the generated class, as written (<c>namespace X.Y</c>).</summary>
    public string Namespace { get; }

    public string Source { get; }

    /// <summary>Offset just inside the class body: template names are resolved as if written here (namespace + usings in scope).</summary>
    public int Position { get; }
}

/// <summary>A resolved tag.</summary>
internal sealed class ArzTag
{
    public string Name = "";

    /// <summary>The control / component type, or null when it could not be resolved.</summary>
    public INamedTypeSymbol? Type;

    /// <summary>"new global::Avalonia.Controls.Button()" (or "new Button()" when unresolved).</summary>
    public string NewExpression = "";

    public ArzKind Kind = ArzKind.Component;

    /// <summary>
    /// True when the type can be in a view: a control, a component (which is one), or an inline (a Run, a Bold: no
    /// control, but what a text control holds). What is none of these is no tag.
    /// </summary>
    public bool IsControl;

    /// <summary>True of a store (<see cref="ArazorStore"/>): state and logic with no view, to be made in code, not written as a tag.</summary>
    public bool IsStore;

    /// <summary>Property that stores the child content (for Items / Content / Child).</summary>
    public string? ContentProperty;

    /// <summary>True when the content property is declared on a Decorator / ContentControl derivative (cast-based adapters).</summary>
    public bool ContentIsDecorator;
    public bool ContentIsContentControl;

    /// <summary>
    /// The type arguments of a tag as the element uses it: for a component with type parameters (<c>@typeparam</c>), one for
    /// each of them; empty for any other tag. <see cref="Type"/> is then the type with them.
    /// </summary>
    public List<ArzTypeArgument> Arguments = new();

    /// <summary>
    /// What is wrong with the use of the tag: said by the emitter where it is written. A use whose type arguments cannot be
    /// told is <see cref="Broken"/>: that is all that is said of it, and nothing of the element is made.
    /// </summary>
    public List<(string Id, string Message, int Offset)> Said = new();

    /// <summary>True of a use of a component that has type parameters whose arguments cannot be told.</summary>
    public bool Broken;
}

/// <summary>
/// What a use of a component that has type parameters (<c>@typeparam</c>) gives for one of them: the type; and, where it was
/// written on the tag, the name of the type as the file has it (<c>TItem="TodoItem"</c>), where, and the attribute that gave
/// it — or null for the three where it was inferred from what the element gives a parameter (<c>Value="@selected"</c>).
/// </summary>
internal sealed class ArzTypeArgument
{
    public ArzTypeArgument(ITypeSymbol type, string? text, int offset, string? attribute)
    {
        Type = type;
        Text = text;
        Offset = offset;
        Attribute = attribute;
    }

    public ITypeSymbol Type { get; }
    public string? Text { get; }
    public int Offset { get; }
    public string? Attribute { get; }
}

/// <summary>A resolved settable property (plain or attached).</summary>
/// <summary>How one way of a binding goes between its target and what it is bound to.</summary>
internal enum ArzWay
{
    /// <summary>C# converts by itself: the value as it is.</summary>
    Direct,

    /// <summary>Written as text: <c>ToString()</c>, with the format where there is one.</summary>
    Text,

    /// <summary>Read from text, where it reads; where it does not (typed to half, as "12."), nothing is written.</summary>
    Read,

    /// <summary>A numeric cast.</summary>
    Cast,

    /// <summary>What an <c>object</c> holds, where it holds a <c>T</c>.</summary>
    Of,

    /// <summary>By the converter the binding names.</summary>
    Converter,
}

/// <summary>
/// The two ways of a binding (<see cref="ArzWay"/>), found where the types are known (<see cref="ArzBinder.BindingOf"/>):
/// from the target to what the control or the component takes, and back from what it hands back.
/// </summary>
internal sealed class ArzBinding
{
    public ArzWay Forward = ArzWay.Direct;

    public ArzWay Back = ArzWay.Direct;

    /// <summary>True where a way was asked for that cannot be: said of it, and nothing of the binding is emitted.</summary>
    public bool Broken;

    /// <summary>The format of <c>@bind:format</c>, when there is one.</summary>
    public string? Format;

    /// <summary>The kind of text the target has (<see cref="ArzBinder.FormOf"/>) when a way goes through text: a number, a date…</summary>
    public string? Form;

    /// <summary>The target's type without its null, as generated code writes it, when a way goes through text: what formats, what parses.</summary>
    public string FormType = "";

    /// <summary>True when the target is nullable and a way goes through text: empty text is null.</summary>
    public bool Nullable;

    /// <summary>The target's type as it is written, for a cast.</summary>
    public string TargetType = "";

    /// <summary>The target's type as a type test writes it (no null: a pattern cannot say <c>int?</c>).</summary>
    public string PatternType = "";

    /// <summary>What the control takes, as it is written, for a cast.</summary>
    public string ValueType = "";

    /// <summary>The converter of <c>@bind:converter</c>, as it is written.</summary>
    public string ConverterType = "";

    /// <summary>True when what hands the value back is nullable (<c>IsChecked</c> of a <c>CheckBox</c>): a cast reads its value or the default.</summary>
    public bool HandsNullable;

    /// <summary>True when the target takes null: an <c>object</c> that holds none of its type clears it.</summary>
    public bool AcceptsNull;

    /// <summary>True when either way is not <see cref="ArzWay.Direct"/>.</summary>
    public bool Converted => Forward != ArzWay.Direct || Back != ArzWay.Direct;
}

internal sealed class ArzMember
{
    public string Name = "";

    /// <summary>Declared property type.</summary>
    public ITypeSymbol Type = null!;

    public bool IsAttached;

    /// <summary>Fully qualified owner type, for attached properties.</summary>
    public string Owner = "";

    /// <summary>Fully qualified static <c>XxxProperty</c> field backing the property, when accessible.</summary>
    public string? PropertyKey;

    /// <summary>The read-only <c>Classes</c> collection: names are appended instead of assigned.</summary>
    public bool IsClasses;

    /// <summary>The property itself, for what an editor can say about it (null for an attached property).</summary>
    public IPropertySymbol? Symbol;

    /// <summary>The static <c>Set…</c> method behind an attached property.</summary>
    public IMethodSymbol? AttachedSetter;
}

/// <summary>
/// An expression in markup that is whole a call of a template that is a member of the file (<c>Row(item)</c> in
/// <c>@Row(item)</c>): the template as it is written, what it is called with as written and where each starts in the
/// file (-1 where it is not the file's own text), what the template is for, and what the call gives it.
/// </summary>
internal sealed class ArzTemplateCall
{
    public string Template = "";
    public int TemplateOffset = -1;
    public string Item = "";
    public int ItemOffset = -1;

    /// <summary>The <c>TItem</c> of the <c>Template&lt;TItem&gt;</c>.</summary>
    public ITypeSymbol Context = null!;

    /// <summary>The type of what it is called with; null where that has none (the C# compiler says so itself).</summary>
    public ITypeSymbol? ItemType;
}

/// <summary>
/// Type information for one generator run, backed by the Roslyn semantic model.
/// A source generator cannot add its output to the compilation it receives, so the class shells of all
/// .arazor files are added to a *copy* of that compilation. The copy is used for lookups only.
/// </summary>
internal sealed class ArzBinder
{
    internal static readonly SymbolDisplayFormat Fq = SymbolDisplayFormat.FullyQualifiedFormat;
    private static readonly Regex Number = new Regex(@"^[+-]?\d+(\.\d+)?$", RegexOptions.Compiled);
    private static readonly Regex Identifier = new Regex(@"^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.Compiled);
    private static readonly Regex TypeName = new Regex(@"^[A-Za-z_][A-Za-z0-9_.]*$", RegexOptions.Compiled);
    // The grammar of TransformOperations.Parse, so that a wrong literal fails at compile time instead of throwing
    // while the component is built: "rotate(90deg) translate(8px, 0px) scale(1.5) skew(5deg) matrix(1,0,0,1,8,0)".
    // matrix is stricter than the rest: no space after a comma.
    private const string TNumber = @"[+-]?(?:\d+\.?\d*|\.\d+)";
    private const string TAngle = TNumber + @"(?:deg|rad|grad|turn)";
    private const string TLength = TNumber + @"px";
    private const string TOperation =
        @"(?:rotate\(\s*" + TAngle + @"\s*\)" +
        @"|translate\(\s*" + TLength + @"\s*(?:,\s*" + TLength + @"\s*)?\)" +
        @"|scale\(\s*" + TNumber + @"\s*(?:,\s*" + TNumber + @"\s*)?\)" +
        @"|skew\(\s*" + TAngle + @"\s*(?:,\s*" + TAngle + @"\s*)?\)" +
        @"|translate[XY]\(\s*" + TLength + @"\s*\)" +
        @"|scale[XY]\(\s*" + TNumber + @"\s*\)" +
        @"|skew[XY]\(\s*" + TAngle + @"\s*\)" +
        @"|matrix\(" + TNumber + @"(?:," + TNumber + @"){5}\))";
    private static readonly Regex Transform = new Regex(@"^\s*(?:none|" + TOperation + @"(?:\s+" + TOperation + @")*)\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    // An image source literal: an assembly resource, an avares:// URL or an image file.
    private static readonly Regex ImagePath = new Regex(@"^(?:/[\w.\-/ ]+|avares://[\w\-.]+/[\w.\-/ ]+|[\w.\-:/ ]+\.(?:png|jpe?g|gif|webp|bmp|ico))$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly CSharpParseOptions ExpressionOptions = new CSharpParseOptions(LanguageVersion.Latest);

    private readonly Compilation _compilation;
    private readonly INamedTypeSymbol _componentBase;
    private readonly INamedTypeSymbol? _storeBase;
    private readonly INamedTypeSymbol _control;
    private readonly INamedTypeSymbol _panel;
    private readonly INamedTypeSymbol _decorator;
    private readonly INamedTypeSymbol _contentControl;
    private readonly INamedTypeSymbol _contentAttribute;
    private readonly INamedTypeSymbol _iList;
    private readonly INamedTypeSymbol? _brush;
    private readonly INamedTypeSymbol? _brushes;
    private readonly INamedTypeSymbol? _color;
    private readonly INamedTypeSymbol? _colors;
    private readonly string _solidColorBrush;
    private readonly string _gridUnitType;
    private readonly INamedTypeSymbol? _transform;
    private readonly INamedTypeSymbol? _image;
    private readonly INamedTypeSymbol? _inline;
    private readonly INamedTypeSymbol? _inputElement;
    private readonly INamedTypeSymbol? _classes;
    private readonly INamedTypeSymbol? _host;
    private readonly INamedTypeSymbol? _template;
    private INamedTypeSymbol? _keys;
    private INamedTypeSymbol? _contextMenu;
    private readonly string _transformOperations;
    private readonly Dictionary<ArzFile, (SemanticModel Model, int Position)> _scopes = new();
    private readonly Dictionary<ArzFile, ArzDeclaration> _declarations = new();
    private readonly Dictionary<ArzFile, Dictionary<string, ArzTag>> _tags = new();
    private readonly Dictionary<ArzElement, ArzTag> _uses = new();
    // Symbol keys need Roslyn's own comparer (symbols are not compared by reference).
    private readonly Dictionary<INamedTypeSymbol, Dictionary<string, IPropertySymbol?>> _properties = new(SymbolEqualityComparer.Default);
    private readonly Dictionary<INamedTypeSymbol, (string Name, IPropertySymbol Property)?> _content = new(SymbolEqualityComparer.Default);
    // The design variables of the @theme blocks of the compilation: the name, what it is for the light theme and for the dark one.
    private readonly Dictionary<string, (string? Light, string? Dark)> _theme = new(StringComparer.Ordinal);
    private readonly List<(ArzDeclaration Declaration, SyntaxTree Tree)> _with = new();

    private ArzBinder(Compilation merged, IEnumerable<(ArzDeclaration Declaration, SyntaxTree Tree)> declarations)
    {
        _compilation = merged;
        _componentBase = Required(merged, "Arazor.Runtime.ArazorComponent");
        _storeBase = merged.GetTypeByMetadataName("Arazor.Runtime.ArazorStore");
        _control = Required(merged, ArzTarget.Control);
        _panel = Required(merged, ArzTarget.Panel);
        _decorator = Required(merged, ArzTarget.Decorator);
        _contentControl = Required(merged, ArzTarget.ContentControl);
        _contentAttribute = Required(merged, ArzTarget.ContentAttribute);
        _iList = merged.GetTypeByMetadataName("System.Collections.IList") ?? throw new InvalidOperationException("Missing type System.Collections.IList");
        _brush = merged.GetTypeByMetadataName(ArzTarget.Brush);
        _brushes = merged.GetTypeByMetadataName(ArzTarget.Brushes);
        _color = merged.GetTypeByMetadataName(ArzTarget.Color);
        _colors = merged.GetTypeByMetadataName(ArzTarget.Colors);
        _solidColorBrush = merged.GetTypeByMetadataName(ArzTarget.SolidColorBrush)?.ToDisplayString(Fq) ?? ArzTarget.Global(ArzTarget.SolidColorBrush);
        _gridUnitType = merged.GetTypeByMetadataName(ArzTarget.GridUnitType)?.ToDisplayString(Fq) ?? ArzTarget.Global(ArzTarget.GridUnitType);
        _transform = merged.GetTypeByMetadataName(ArzTarget.Transform);
        _image = merged.GetTypeByMetadataName(ArzTarget.Image);
        _inline = merged.GetTypeByMetadataName(ArzTarget.Inline);
        _inputElement = merged.GetTypeByMetadataName(ArzTarget.InputElement);
        _classes = merged.GetTypeByMetadataName(ArzTarget.Classes);
        _host = merged.GetTypeByMetadataName("Arazor.Runtime.ArazorHost");
        _template = merged.GetTypeByMetadataName("Arazor.Runtime.Template`1");
        _transformOperations = merged.GetTypeByMetadataName(ArzTarget.TransformOperations)?.ToDisplayString(Fq)
                              ?? ArzTarget.Global(ArzTarget.TransformOperations);

        foreach (var (declaration, tree) in declarations)
        {
            _scopes[declaration.File] = (merged.GetSemanticModel(tree), declaration.Position);
            _declarations[declaration.File] = declaration;
            _with.Add((declaration, tree));
            // The design variables the file's @theme block defines: the application's, wherever in this compilation they are written.
            if (declaration.File.Document?.Theme is { } theme)
            {
                foreach (var variable in theme.Variables)
                {
                    var known = _theme.TryGetValue(variable.Name, out var before) ? before : (null, null);
                    _theme[variable.Name] = variable.Dark ? (known.Light, variable.Value) : (variable.Value, known.Dark);
                }
            }
        }
    }

    private static INamedTypeSymbol Required(Compilation compilation, string metadataName)
        => compilation.GetTypeByMetadataName(metadataName) ?? throw new InvalidOperationException("Missing type " + metadataName);

    private static SyntaxTree? ParseTree(ArzDeclaration declaration, Compilation compilation)
    {
        var options = compilation.SyntaxTrees.FirstOrDefault()?.Options as CSharpParseOptions
                      ?? CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Latest);
        var tree = CSharpSyntaxTree.ParseText(declaration.Source, options, declaration.File.Path + ".declarations.g.cs");
        return tree.TryGetRoot(out _) ? tree : null;
    }

    /// <summary>Returns null when Arazor / Avalonia are not referenced (the emitter then falls back to its name tables).</summary>
    public static ArzBinder? Create(Compilation compilation, IReadOnlyList<ArzDeclaration> declarations)
    {
        if (compilation.GetTypeByMetadataName("Arazor.Runtime.ArazorComponent") == null) return null;
        if (compilation.GetTypeByMetadataName(ArzTarget.Control) == null) return null;

        try
        {
            var trees = new List<(ArzDeclaration, SyntaxTree)>();
            foreach (var declaration in declarations)
            {
                if (ParseTree(declaration, compilation) is { } tree) trees.Add((declaration, tree));
            }

            var merged = trees.Count == 0 ? compilation : compilation.AddSyntaxTrees(trees.Select(pair => pair.Item2));
            return new ArzBinder(merged, trees);
        }
        catch
        {
            // A broken declaration tree must never take the build down: fall back to name tables.
            return null;
        }
    }

    // --- tags ---

    public ArzTag ResolveTag(ArzFile file, string tag)
    {
        if (!_tags.TryGetValue(file, out var perFile)) _tags[file] = perFile = new Dictionary<string, ArzTag>(StringComparer.Ordinal);
        if (perFile.TryGetValue(tag, out var cached)) return cached;

        var result = new ArzTag { Name = tag, Kind = ArzKind.Component, NewExpression = "new " + tag + "()" };
        var type = LookupType(file, tag);
        if (type != null && IsCompletelyResolved(type))
        {
            result.Type = type;
            result.NewExpression = "new " + type.ToDisplayString(Fq) + "()";
            result.Kind = KindOf(type, result);
            result.IsControl = DerivesFrom(type, _control) || (_inline != null && DerivesFrom(type, _inline));
            result.IsStore = _storeBase != null && DerivesFrom(type, _storeBase);
        }
        perFile[tag] = result;
        return result;
    }

    /// <summary>
    /// The tag of an element as this element uses it: a component with type parameters (<c>@typeparam</c>) with an argument
    /// for each of them. An argument is written on the tag — an attribute named as the parameter (<c>TItem="TodoItem"</c>) —
    /// or inferred from what the element gives a parameter whose type is that parameter or holds it in a type argument
    /// (<c>Value="@selected"</c>, <c>Items="@todos"</c>, <c>@bind-Text="name"</c>; a literal value is a string). Where one
    /// cannot be told, or two places tell different ones, it is said on <see cref="ArzTag.Said"/> and the use is
    /// <see cref="ArzTag.Broken"/>. Any other tag is as <see cref="ResolveTag"/> gives it.
    /// </summary>
    public ArzTag ResolveUse(ArzFile file, ArzElement element)
    {
        var tag = ResolveTag(file, element.Tag);
        if (tag.Type is not { TypeParameters.Length: > 0 } definition) return tag;
        if (_uses.TryGetValue(element, out var known)) return known;

        var use = new ArzTag
        {
            Name = tag.Name, Type = definition, Kind = tag.Kind, IsControl = tag.IsControl, IsStore = tag.IsStore,
            ContentProperty = tag.ContentProperty, ContentIsDecorator = tag.ContentIsDecorator, ContentIsContentControl = tag.ContentIsContentControl,
        };
        var taken = new ITypeSymbol?[definition.TypeParameters.Length];
        var told = new string?[definition.TypeParameters.Length];
        var written = new (string Text, int Offset)?[definition.TypeParameters.Length];
        // What was written for a parameter and was not a type: said of the attribute, and not again as what cannot be told.
        var failed = new bool[definition.TypeParameters.Length];
        var of = "<" + element.Tag + ">";
        var list = string.Join(", ", definition.TypeParameters.Select(parameter => parameter.Name));

        // Written on the tag first: what is inferred then either agrees or is said to disagree.
        foreach (var attribute in element.Attributes)
        {
            var index = IndexOfParameter(definition, attribute.Name);
            if (index < 0) continue;
            if (attribute is not ArzLiteralAttribute { ValueOffset: >= 0 } given)
            {
                use.Said.Add(("ARZ0002", of + " 的类型实参 " + attribute.Name + " 写一个类型名，如 " + attribute.Name + "=\"TodoItem\"", attribute.Offset));
                failed[index] = true;
                continue;
            }
            var text = given.Value.Trim();
            if (TypeAsWritten(file, text) is not { } type)
            {
                use.Said.Add(("ARZ0005", of + " 的类型实参 " + attribute.Name + "：找不到类型 '" + text + "'", given.ValueOffset));
                failed[index] = true;
                continue;
            }
            taken[index] = type;
            told[index] = attribute.Name + "=\"" + text + "\"";
            written[index] = (text, given.ValueOffset);
        }

        // Then what the element gives a parameter: the parameter's type tells where in the given type an argument is. What
        // is an expression is asked before what is a literal value: a literal is a string as any type reads it, and is
        // only what tells where nothing else does.
        foreach (var literals in new[] { false, true })
        {
            foreach (var attribute in element.Attributes)
            {
                if (IndexOfParameter(definition, attribute.Name) >= 0) continue;
                if (attribute is ArzLiteralAttribute != literals) continue;
                if (GoesTo(file, tag, attribute) is not { } parameter || Given(file, attribute) is not { } given) continue;
                foreach (var (index, there) in ArgumentsIn(parameter.Type, given, definition))
                {
                    if (taken[index] != null) continue;
                    taken[index] = there;
                    told[index] = attribute.Name + " 的值";
                }
            }
        }
        // An expression that says another type than the one written or told: one of the two is wrong.
        foreach (var attribute in element.Attributes)
        {
            if (IndexOfParameter(definition, attribute.Name) >= 0 || attribute is ArzLiteralAttribute) continue;
            if (GoesTo(file, tag, attribute) is not { } parameter || Given(file, attribute) is not { } given) continue;
            foreach (var (index, there) in ArgumentsIn(parameter.Type, given, definition))
            {
                if (taken[index] == null || SymbolEqualityComparer.Default.Equals(WithoutNull(taken[index]!), WithoutNull(there))) continue;
                use.Said.Add(("ARZ0018", of + " 的类型实参 " + definition.TypeParameters[index].Name + " 两处说的不一样：" + told[index] + " 是 "
                    + SaidName(taken[index]!) + "，" + attribute.Name + " 的值是 " + SaidName(there), attribute.Offset));
            }
        }

        for (var i = 0; i < taken.Length; i++)
        {
            if (taken[i] != null || failed[i]) continue;
            use.Said.Add(("ARZ0018", of + " 是泛型组件（@typeparam " + list + "），它的类型实参 " + definition.TypeParameters[i].Name
                + " 推不出来：在标签上写 " + definition.TypeParameters[i].Name + "=\"类型\"，或者给它一个参数传值，那个参数的类型是 " + definition.TypeParameters[i].Name
                + "，或者带着它（IEnumerable<" + definition.TypeParameters[i].Name + ">、Template<" + definition.TypeParameters[i].Name + "> …）", element.Offset));
        }

        if (use.Said.Count > 0)
        {
            use.Broken = true;
            use.NewExpression = tag.NewExpression;
        }
        else
        {
            use.Arguments.AddRange(taken.Select((type, i) => new ArzTypeArgument(type!, written[i]?.Text, written[i]?.Offset ?? -1, written[i] == null ? null : definition.TypeParameters[i].Name)));
            use.Type = definition.Construct(taken!);
            use.NewExpression = "new " + use.Type.ToDisplayString(Fq) + "()";
        }
        _uses[element] = use;
        return use;
    }

    /// <summary>Where a name is among the type parameters of a type, or -1.</summary>
    private static int IndexOfParameter(INamedTypeSymbol definition, string name)
    {
        for (var i = 0; i < definition.TypeParameters.Length; i++)
            if (definition.TypeParameters[i].Name == name) return i;
        return -1;
    }

    /// <summary>The parameter an attribute gives its value to, where the component has one so named — of a binding, the property bound (<c>@bind-Value</c>; the one there is where <c>@bind</c> names none).</summary>
    private IPropertySymbol? GoesTo(ArzFile file, ArzTag tag, ArzAttribute attribute)
        => FindProperty(tag.Type!, attribute is ArzBindAttribute bind ? bind.Property ?? OnlyBindable(file, tag) : attribute.Name);

    private string OnlyBindable(ArzFile file, ArzTag tag)
    {
        var bindable = BindableProperties(file, tag);
        return bindable.Count == 1 ? bindable[0].Name : "";
    }

    /// <summary>The type of what an element gives an attribute: an expression's type, a binding's target's, a string for a literal value. Null where there is none to read.</summary>
    private ITypeSymbol? Given(ArzFile file, ArzAttribute attribute) => attribute switch
    {
        ArzBoundAttribute bound => TypeOf(file, bound.Code),
        ArzBindAttribute bind => TypeOf(file, bind.Target),
        ArzLiteralAttribute => _compilation.GetSpecialType(SpecialType.System_String),
        _ => null,
    };


    /// <summary>
    /// Where the type parameters of a component are in the type of one of its parameters, and what the value given for the
    /// parameter has in the same place: in the type itself (<c>T</c>), in an element of an array (<c>T[]</c>), or in a type
    /// argument (<c>IEnumerable&lt;T&gt;</c>, <c>Template&lt;T&gt;</c>) — of the given type where it is that generic type, else
    /// of what it derives from or implements.
    /// </summary>
    private static IEnumerable<(int Index, ITypeSymbol There)> ArgumentsIn(ITypeSymbol parameter, ITypeSymbol given, INamedTypeSymbol definition)
    {
        parameter = WithoutNull(parameter);
        given = WithoutNull(given);
        if (parameter is ITypeParameterSymbol typeParameter)
        {
            // The parameter's type is the definition's own type parameter: it is told by the symbol, whatever else is so named.
            for (var i = 0; i < definition.TypeParameters.Length; i++)
                if (SymbolEqualityComparer.Default.Equals(definition.TypeParameters[i], typeParameter)) yield return (i, given);
            yield break;
        }
        if (parameter is IArrayTypeSymbol array && given is IArrayTypeSymbol givenArray && array.Rank == givenArray.Rank)
        {
            foreach (var found in ArgumentsIn(array.ElementType, givenArray.ElementType, definition)) yield return found;
            yield break;
        }
        if (parameter is INamedTypeSymbol { TypeArguments.Length: > 0 } generic)
        {
            for (var type = given as INamedTypeSymbol; type != null; type = type.BaseType)
            {
                if (IsSameGeneric(type, generic))
                    foreach (var k in Places(generic, type, definition)) yield return k;
            }
            if (given is INamedTypeSymbol named)
                foreach (var face in named.AllInterfaces)
                    if (IsSameGeneric(face, generic))
                        foreach (var k in Places(generic, face, definition)) yield return k;
        }
    }

    private static IEnumerable<(int Index, ITypeSymbol There)> Places(INamedTypeSymbol generic, INamedTypeSymbol there, INamedTypeSymbol definition)
    {
        for (var k = 0; k < generic.TypeArguments.Length; k++)
            foreach (var found in ArgumentsIn(generic.TypeArguments[k], there.TypeArguments[k], definition)) yield return found;
    }

    private static bool IsSameGeneric(INamedTypeSymbol type, INamedTypeSymbol generic)
        => SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, generic.OriginalDefinition) && type.TypeArguments.Length == generic.TypeArguments.Length;

    /// <summary>A type as it can be read in what is said of it: the name a file writes, with its type arguments.</summary>
    private static string SaidName(ITypeSymbol type)
        => type is INamedTypeSymbol { TypeArguments.Length: > 0 } named
            ? named.Name + "<" + string.Join(", ", named.TypeArguments.Select(SaidName)) + ">"
            : type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);

    /// <summary>
    /// A type as a file writes it, bound where the file's code is: a name with its namespace, with type arguments
    /// (<c>PageBase&lt;T&gt;</c>), or a type parameter of the file's own class. Null where it is no type there.
    /// </summary>
    public ITypeSymbol? TypeAsWritten(ArzFile file, string text)
    {
        if (text.Length == 0 || !_scopes.TryGetValue(file, out var scope)) return null;
        var expression = ParseExpression("default(" + text + ")");
        if (expression == null) return null;
        var info = scope.Model.GetSpeculativeTypeInfo(scope.Position, expression, SpeculativeBindingOption.BindAsExpression);
        return info.Type is { TypeKind: not TypeKind.Error } type ? type : null;
    }

    /// <summary>
    /// False when the type's own base types or interfaces could not be resolved (a reference is missing): its kind,
    /// enum-ness and content property are then unknown, and reporting errors about it would be wrong.
    /// </summary>
    private static bool IsCompletelyResolved(INamedTypeSymbol type)
    {
        if (type.TypeKind == TypeKind.Error) return false;
        for (var t = type.BaseType; t != null; t = t.BaseType)
        {
            if (t.TypeKind == TypeKind.Error) return false;
        }
        foreach (var interfaceType in type.AllInterfaces)
        {
            if (interfaceType.TypeKind == TypeKind.Error) return false;
        }
        return true;
    }

    private ArzKind KindOf(INamedTypeSymbol type, ArzTag tag)
    {
        for (var t = (INamedTypeSymbol?)type; t != null; t = t.BaseType)
        {
            if (Same(t, _componentBase)) return ArzKind.Component;
        }

        var content = FindContentProperty(type);
        if (content == null) return ArzKind.Leaf;
        var (propertyName, property) = content.Value;
        var contentType = WithoutNull(property.Type);
        tag.ContentProperty = propertyName;
        var decoratorContent = FindContentProperty(_decorator);
        var contentControlContent = FindContentProperty(_contentControl);
        tag.ContentIsDecorator = decoratorContent != null && decoratorContent.Value.Name == propertyName && DerivesFrom(type, _decorator);
        tag.ContentIsContentControl = contentControlContent != null && contentControlContent.Value.Name == propertyName && DerivesFrom(type, _contentControl);

        if (IsList(contentType, out var element))
        {
            var holdsControls = element != null && (IsImplicit(element, _control) || element.SpecialType == SpecialType.System_Object);
            if (!holdsControls)
            {
                if (element is INamedTypeSymbol elementType && _inline != null && DerivesFrom(elementType, _inline))
                {
                    // TextBlock has both Text and Inlines and keeps the classic Text path. Span/Bold/Italic/…
                    // have only Inlines, so their children become Inline objects rather than Controls.
                    var inlineText = FindProperty(type, "Text");
                    if (inlineText != null && WithoutNull(inlineText.Type).SpecialType == SpecialType.System_String) return ArzKind.Text;
                    return ArzKind.Inlines;
                }
                // Inline collections: plain text goes to the Text property when there is one (TextBlock).
                var text = FindProperty(type, "Text");
                return text != null && WithoutNull(text.Type).SpecialType == SpecialType.System_String ? ArzKind.Text : ArzKind.Leaf;
            }
            return propertyName == "Children" && DerivesFrom(type, _panel) ? ArzKind.Children : ArzKind.Items;
        }
        if (IsImplicit(contentType, _control)) return ArzKind.Child;
        if (contentType.SpecialType == SpecialType.System_Object) return ArzKind.Content;
        if (contentType.SpecialType == SpecialType.System_String) return ArzKind.Text;
        return ArzKind.Leaf;
    }

    /// <summary>Avalonia's inline document types (Run, Span/Bold/Italic/Underline, LineBreak).</summary>
    public bool IsInlineType(ITypeSymbol? type)
        => type is INamedTypeSymbol named && _inline != null && DerivesFrom(named, _inline);

    /// <summary><c>bool</c>, as what a nullable <c>IsChecked</c> reads as once compared (<c>== true</c>).</summary>
    public ITypeSymbol Boolean => _compilation.GetSpecialType(SpecialType.System_Boolean);

    /// <summary>True of a control the user types in (Avalonia's <c>InputElement</c>): a converted binding to its text leaves what was typed as it is while it has the focus.</summary>
    public bool IsInput(ITypeSymbol? type) => type is INamedTypeSymbol named && _inputElement != null && DerivesFrom(named, _inputElement);

    /// <summary>The target accepts an <c>Avalonia.Media.IImage</c> (for example Image.Source).</summary>
    public bool IsImageType(ITypeSymbol? type)
        => type != null && _image != null && Same(WithoutNull(type), _image);

    /// <summary>The property carrying Avalonia's <c>[Content]</c>, nearest declaration first.</summary>
    private (string Name, IPropertySymbol Property)? FindContentProperty(INamedTypeSymbol type)
    {
        if (_content.TryGetValue(type, out var cached)) return cached;
        (string, IPropertySymbol)? result = null;
        for (var t = (INamedTypeSymbol?)type; t != null && result == null; t = t.BaseType)
        {
            foreach (var property in t.GetMembers().OfType<IPropertySymbol>())
            {
                if (property.IsStatic) continue;
                if (property.GetAttributes().Any(attribute => Same(attribute.AttributeClass, _contentAttribute)))
                {
                    result = (property.Name, property);
                    break;
                }
            }
        }
        _content[type] = result;
        return result;
    }

    private static bool Same(ITypeSymbol? type, INamedTypeSymbol expected)
        => type != null && SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, expected);

    private static bool DerivesFrom(INamedTypeSymbol type, INamedTypeSymbol baseType)
    {
        for (var t = (INamedTypeSymbol?)type; t != null; t = t.BaseType)
        {
            if (Same(t, baseType)) return true;
        }
        return false;
    }

    private bool IsImplicit(ITypeSymbol from, ITypeSymbol to)
    {
        var conversion = _compilation.ClassifyCommonConversion(from, to);
        return conversion.Exists && conversion.IsImplicit;
    }

    /// <summary>
    /// True for non-generic <c>IList</c> implementations; <paramref name="element"/> is the item type from <c>IList&lt;T&gt;</c>.
    /// The whole interface list is scanned: ItemCollection lists IList before IList&lt;object?&gt;, Controls the other way round.
    /// </summary>
    private bool IsList(ITypeSymbol type, out ITypeSymbol? element)
    {
        var all = new List<ITypeSymbol> { type };
        all.AddRange(type.AllInterfaces);
        element = null;
        for (var rank = 0; element == null && rank < ElementSources.Length; rank++)
        {
            foreach (var candidate in all)
            {
                element ??= ListElement(candidate, rank);
            }
        }
        return all.Any(candidate => Same(candidate, _iList));
    }

    /// <summary>Generic collection interfaces that reveal the element type, most specific first.</summary>
    private static readonly string[] ElementSources = { "IList`1", "IReadOnlyList`1", "ICollection`1", "IReadOnlyCollection`1", "IEnumerable`1" };

    /// <summary>
    /// The element type of a generic collection interface. ItemCollection (ItemsControl.Items) only implements
    /// IReadOnlyList&lt;object?&gt; besides the non-generic IList, so IList&lt;T&gt; alone is not enough.
    /// </summary>
    private static ITypeSymbol? ListElement(ITypeSymbol type, int rank)
        => type is INamedTypeSymbol { TypeKind: TypeKind.Interface, TypeArguments.Length: 1 } generic &&
           generic.OriginalDefinition.MetadataName == ElementSources[rank] &&
           generic.OriginalDefinition.ContainingNamespace?.ToDisplayString() == "System.Collections.Generic"
            ? generic.TypeArguments[0]
            : null;

    // --- members ---

    /// <summary>Resolves a settable property ("FontWeight") or attached property ("Grid.Row").</summary>
    public ArzMember? ResolveProperty(ArzFile file, ArzTag tag, string name, out string? error)
    {
        error = null;
        var dot = name.IndexOf('.');
        if (dot > 0)
        {
            var shortName = name.Substring(dot + 1);
            var owner = LookupType(file, name.Substring(0, dot));
            if (owner != null)
            {
                IMethodSymbol? setter = null;
                for (var t = (INamedTypeSymbol?)owner; t != null && setter == null; t = t.BaseType)
                {
                    setter = t.GetMembers("Set" + shortName).OfType<IMethodSymbol>().FirstOrDefault(method =>
                        method.IsStatic && method.Parameters.Length == 2 && IsAccessible(method.DeclaredAccessibility));
                }
                if (setter != null)
                {
                    return new ArzMember
                    {
                        Name = shortName,
                        Type = setter.Parameters[1].Type,
                        IsAttached = true,
                        Owner = owner.ToDisplayString(Fq),
                        PropertyKey = PropertyKeyOf(owner, shortName),
                        AttachedSetter = setter,
                    };
                }
                error = "类型 '" + owner.ToDisplayString() + "' 上没有附加属性 '" + shortName + "'（缺少 static Set" + shortName + " 方法）";
                return null;
            }
        }

        if (tag.Type == null) return null;
        var property = FindProperty(tag.Type, name);
        if (property == null)
        {
            error = "类型 '" + tag.Type.Name + "' 上没有属性 '" + name + "'";
            return null;
        }
        // Classes has no setter: XAML appends to it, and so does Arazor (one Classes.Add per name).
        if (property.SetMethod == null && _classes != null && Same(WithoutNull(property.Type), _classes))
            return new ArzMember { Name = name, Type = property.Type, IsClasses = true, Symbol = property };
        var set = property.SetMethod;
        if (set == null) error = "属性 '" + name + "' 是只读的";
        else if (set.IsInitOnly) error = "属性 '" + name + "' 只能在初始化时设置";
        else if (!IsAccessible(set.DeclaredAccessibility)) error = "属性 '" + name + "' 的 setter 不可访问";
        if (error != null) return null;
        return new ArzMember { Name = name, Type = property.Type, PropertyKey = PropertyKeyOf(property), Symbol = property };
    }

    /// <summary>The base class of a component, where the compilation has it.</summary>
    public INamedTypeSymbol? ComponentBase => _componentBase;

    /// <summary>The base class of a store, where the compilation has it.</summary>
    public INamedTypeSymbol? StoreBase => _storeBase;

    /// <summary>
    /// What <c>@inherits</c> names, asked of the types: wrong where no type of that name is in scope (<see cref="Error"/>
    /// then says so), where it is a class that does not derive from <paramref name="baseType"/> (a component's, or a
    /// store's), and where it is a component made from another .arazor file — its generated half would fight with the
    /// one this file is made into. <paramref name="what"/> names the file's kind in what is said.
    /// </summary>
    public (INamedTypeSymbol? Type, string? Error) BaseOf(ArzFile file, string name, INamedTypeSymbol? baseType, string what)
    {
        if (TypeAsWritten(file, name) is not { } looked) return (null, "找不到类型 '" + name + "'");
        if (looked is not INamedTypeSymbol type) return (null, "'" + name + "' 是类型参数，不是类");
        if (DeclarationOf(type) is { } declaration)
            return (type, "'" + name + "' 是 " + Path.GetFileName(declaration.File.Path) + " 生成的组件：@inherits 的基类要手写，是一个继承 ArazorComponent 的 C# 类");
        if (baseType != null && !DerivesFrom(type, baseType))
            return (type, "'" + name + "' 不继承 " + baseType.Name + "：" + what + "的 @inherits 要一个继承它的类");
        return (type, null);
    }

    /// <summary>What <c>@implements</c> names: the interface, wrong where no type of that name is in scope or where it is not an interface.</summary>
    public (INamedTypeSymbol? Type, string? Error) InterfaceOf(ArzFile file, string name)
    {
        if (TypeAsWritten(file, name) is not { } looked) return (null, "找不到类型 '" + name + "'");
        if (looked is not INamedTypeSymbol type) return (null, "'" + name + "' 是类型参数，不是接口");
        if (type.TypeKind != TypeKind.Interface) return (type, "'" + name + "' 不是接口");
        return (type, null);
    }

    /// <summary>The .arazor file a component type is generated from, when it is one of the files of this run.</summary>
    public ArzDeclaration? DeclarationOf(INamedTypeSymbol type)
    {
        var ns = type.ContainingNamespace.IsGlobalNamespace ? string.Empty : type.ContainingNamespace.ToDisplayString();
        foreach (var declaration in _declarations.Values)
        {
            if (declaration.ClassName == type.Name && declaration.Namespace == ns) return declaration;
        }
        return null;
    }

    /// <summary>The class shell the .arazor file is made into, when it is one of the files of this run.</summary>
    public ArzDeclaration? DeclarationOf(ArzFile file) => _declarations.TryGetValue(file, out var declaration) ? declaration : null;

    /// <summary>True for string-typed members: dynamic values get <c>ToText(...)</c> so numbers and enums render.</summary>
    public static bool IsText(ArzMember member) => WithoutNull(member.Type).SpecialType == SpecialType.System_String;

    public static bool IsNullableBoolean(ArzMember member)
        => member.Type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable
           && nullable.TypeArguments[0].SpecialType == SpecialType.System_Boolean;

    /// <summary>Public CLR event with that name, declared on the type or one of its bases.</summary>
    public IEventSymbol? ResolveEvent(ArzTag tag, string name)
    {
        for (var t = (INamedTypeSymbol?)tag.Type; t != null; t = t.BaseType)
        {
            var found = t.GetMembers(name).OfType<IEventSymbol>().FirstOrDefault(e => !e.IsStatic && IsAccessible(e.DeclaredAccessibility));
            if (found != null) return found;
        }
        return null;
    }

    /// <summary>True when the member is a delegate-typed property with an invocation list of <paramref name="parameters"/> parameters.</summary>
    public static bool IsDelegateWith(ArzMember member, int parameters)
        => member.Type is INamedTypeSymbol { TypeKind: TypeKind.Delegate } type && type.DelegateInvokeMethod?.Parameters.Length == parameters;

    private string? PropertyKeyOf(IPropertySymbol property) => PropertyKeyOf(property.ContainingType, property.Name);

    private string? PropertyKeyOf(INamedTypeSymbol owner, string name)
    {
        for (var t = (INamedTypeSymbol?)owner; t != null; t = t.BaseType)
        {
            var field = t.GetMembers(name + "Property").OfType<IFieldSymbol>()
                .FirstOrDefault(f => f.IsStatic && IsAccessible(f.DeclaredAccessibility) && f.Type.Name.Contains("Property"));
            if (field != null) return Qualified(field);
        }
        return null;
    }

    private IPropertySymbol? FindProperty(INamedTypeSymbol type, string name)
    {
        if (!_properties.TryGetValue(type, out var perType)) _properties[type] = perType = new Dictionary<string, IPropertySymbol?>(StringComparer.Ordinal);
        if (perType.TryGetValue(name, out var cached)) return cached;
        IPropertySymbol? result = null;
        for (var t = (INamedTypeSymbol?)type; t != null && result == null; t = t.BaseType)
            result = t.GetMembers(name).OfType<IPropertySymbol>().FirstOrDefault(p => !p.IsStatic && p.GetMethod != null);
        perType[name] = result;
        return result;
    }

    // --- what can be written, for an editor that completes ---

    /// <summary>
    /// This binder with another declaration for the file of it, in place of the one it has, or of none (a file that
    /// did not parse): an editor asks about a file as it has it now, which is not what the compiler last ran on.
    /// The declarations of the other files stay.
    /// </summary>
    public ArzBinder WithDeclaration(ArzDeclaration declaration)
    {
        if (ParseTree(declaration, _compilation) is not { } tree) return this;
        var previous = _compilation.SyntaxTrees.FirstOrDefault(candidate => string.Equals(candidate.FilePath, tree.FilePath, StringComparison.Ordinal));
        var merged = previous == null ? _compilation.AddSyntaxTrees(tree) : _compilation.ReplaceSyntaxTree(previous, tree);
        var all = _with.Where(pair => !string.Equals(pair.Tree.FilePath, tree.FilePath, StringComparison.Ordinal)).ToList();
        all.Add((declaration, tree));
        return new ArzBinder(merged, all);
    }

    /// <summary>
    /// The types a tag can be in this file: a Control that is made with no arguments the user's code can call, which
    /// is the rule of the README for using Avalonia's controls. A tag is a type name, looked up where the generated
    /// class is: in the namespaces it is in, in what every file sees, and in what the file's <c>@using</c> brings.
    /// </summary>
    public IReadOnlyList<INamedTypeSymbol> TagsInScope(ArzFile file)
        => TypesInScope(file, type => CanBeTag(type, _compilation.Assembly));

    /// <summary>
    /// The classes a file's class can be made to inherit from (<c>@inherits</c>), in the file's scope: deriving from the base of
    /// what the file is — a component's, a store's — and not one of the two itself, and not a component made from another
    /// .arazor file of this run (its generated half would fight with this one's). For an editor.
    /// </summary>
    public IReadOnlyList<INamedTypeSymbol> BasesInScope(ArzFile file, bool store)
    {
        if ((store ? _storeBase : _componentBase) is not { } bases) return Array.Empty<INamedTypeSymbol>();
        return TypesInScope(file, type => type.TypeKind == TypeKind.Class && !type.IsSealed && type.TypeParameters.Length == 0 && DerivesFrom(type, bases) && !Same(type, bases)
            && IsCompletelyResolved(type) && DeclarationOf(type) == null && _compilation.IsSymbolAccessibleWithin(type, _compilation.Assembly));
    }

    /// <summary>
    /// The types a file can name by their name alone — of every kind, with no type parameters of their own — in its scope, top-level and
    /// once by name: for what the tag of a component can give for one of its type parameters (<c>T="TodoItem"</c>).
    /// </summary>
    public IReadOnlyList<INamedTypeSymbol> TypesNamedInScope(ArzFile file)
        => TypesInScope(file, type => type.TypeParameters.Length == 0
            && type.TypeKind is TypeKind.Class or TypeKind.Struct or TypeKind.Interface or TypeKind.Enum or TypeKind.Delegate
            && _compilation.IsSymbolAccessibleWithin(type, _compilation.Assembly));

    /// <summary>The interfaces in a file's scope, by name as the file would write them: for what <c>@implements</c> can name.</summary>
    public IReadOnlyList<INamedTypeSymbol> InterfacesInScope(ArzFile file)
        => TypesInScope(file, type => type.TypeKind == TypeKind.Interface && type.TypeParameters.Length == 0
            && _compilation.IsSymbolAccessibleWithin(type, _compilation.Assembly));

    /// <summary>A type by the name a file would write it, looked up where the file's code is; null where none is so named in scope.</summary>
    public INamedTypeSymbol? TypeIn(ArzFile file, string name) => LookupType(file, name);

    /// <summary>
    /// The class a file is made into, as the compilation has it — with the type parameters its <c>@typeparam</c> names; null
    /// where the compilation does not have it.
    /// </summary>
    public INamedTypeSymbol? TypeOfDeclaration(ArzFile file)
    {
        if (DeclarationOf(file) is not { } declaration) return null;
        return _compilation.GetTypeByMetadataName((declaration.Namespace.Length > 0 ? declaration.Namespace + "." : string.Empty) + declaration.ClassName)
            ?? LookupType(file, declaration.ClassName);
    }

    /// <summary>The type parameter a file's <c>@typeparam</c> names, of the class the file is made into.</summary>
    public ITypeParameterSymbol? TypeParameterOf(ArzFile file, string name)
        => TypeOfDeclaration(file)?.TypeParameters.FirstOrDefault(parameter => parameter.Name == name);

    /// <summary>
    /// The types of the namespaces a tag name can be looked up in for this file (see <see cref="TagsInScope"/>), top-level and once
    /// by name, that <paramref name="keep"/> takes.
    /// </summary>
    private IReadOnlyList<INamedTypeSymbol> TypesInScope(ArzFile file, Func<INamedTypeSymbol, bool> keep)
    {
        if (!_declarations.TryGetValue(file, out var declaration)) return Array.Empty<INamedTypeSymbol>();
        var namespaces = new List<string>();
        for (var ns = declaration.Namespace; ns.Length > 0; ns = ParentNamespace(ns)) namespaces.Add(ns);
        if (file.Document is { } document)
        {
            foreach (var name in Emitter.UsingsOf(document))
            {
                if (!namespaces.Contains(name)) namespaces.Add(name);
            }
        }
        namespaces.Add(string.Empty);

        var within = _compilation.Assembly;
        var assemblies = _compilation.SourceModule.ReferencedAssemblySymbols.Append(_compilation.Assembly);
        var found = new List<INamedTypeSymbol>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in namespaces)
        {
            foreach (var assembly in assemblies)
            {
                if (NamespaceOf(assembly, name) is not { } ns) continue;
                foreach (var type in ns.GetTypeMembers())
                {
                    if (seen.Contains(type.Name) || !keep(type)) continue;
                    // Only as what the build makes of the name: of two "Button" in what the file sees, the tag is the nearer.
                    if (!SymbolEqualityComparer.Default.Equals(ResolveTag(file, type.Name).Type, type)) continue;
                    seen.Add(type.Name);
                    found.Add(type);
                }
            }
        }
        return found;
    }

    /// <summary>
    /// The controls that can be written as a tag and are not in scope where the file is (<see cref="TagsInScope"/>): every one
    /// the project references, whatever namespace it is in. Left out is what the file sees by that name already, the tag being
    /// that one. For an editor, which offers them with the <c>@using</c> line that brings them in scope.
    /// </summary>
    public IReadOnlyList<INamedTypeSymbol> TagsOutOfScope(ArzFile file)
    {
        var within = _compilation.Assembly;
        var seen = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        var found = new List<INamedTypeSymbol>();
        foreach (var assembly in _compilation.SourceModule.ReferencedAssemblySymbols.Append(_compilation.Assembly)) Collect(assembly.GlobalNamespace);
        return found;

        void Collect(INamespaceSymbol ns)
        {
            foreach (var type in ns.GetTypeMembers())
            {
                if (seen.Contains(type) || !CanBeTag(type, within) || ResolveTag(file, type.Name).Type != null) continue;
                seen.Add(type);
                found.Add(type);
            }
            foreach (var child in ns.GetNamespaceMembers()) Collect(child);
        }
    }

    private bool CanBeTag(INamedTypeSymbol type, IAssemblySymbol within)
    {
        if (type.TypeKind != TypeKind.Class || type.IsAbstract) return false;
        // Only a component's arguments can be told from what an element gives it (<see cref="ResolveUse"/>).
        if (type.TypeParameters.Length > 0 && (_componentBase == null || !DerivesFrom(type, _componentBase))) return false;
        if (!DerivesFrom(type, _control) || !IsCompletelyResolved(type)) return false;
        // The runtime's container for a dynamic child is what generated code writes, never something written by hand.
        if (_host != null && Same(type, _host)) return false;
        return _compilation.IsSymbolAccessibleWithin(type, within) &&
               type.InstanceConstructors.Any(constructor => constructor.Parameters.Length == 0 && _compilation.IsSymbolAccessibleWithin(constructor, within));
    }

    /// <summary>
    /// Whether a type as it is written in a file (<c>Theme?</c>) is a nullable reference type: it is written with a
    /// "?", and what is under the "?" is a reference type — asked of the compiler with a <c>default(...)</c> of it,
    /// bound where the file's code is. (Binding the nullable form itself says no longer which it was.)
    /// </summary>
    public bool IsNullableReference(ArzFile file, string type)
    {
        if (!type.EndsWith("?", StringComparison.Ordinal)) return false;
        if (ParseExpression("default(" + type.TrimEnd('?') + ")") is not { } expression) return false;
        var scope = Scope(file);
        var info = scope.Model.GetSpeculativeTypeInfo(scope.Position, expression, SpeculativeBindingOption.BindAsExpression);
        return info.Type is { IsReferenceType: true };
    }

    /// <summary>Whether a tag type is the context menu of the target, or a subclass of it.</summary>
    public bool IsContextMenu(INamedTypeSymbol type)
    {
        var menu = _contextMenu ??= _compilation.GetTypeByMetadataName(ArzTarget.ContextMenu);
        return menu != null && DerivesFrom(type, menu);
    }

    /// <summary>
    /// The name as the key enum of the target writes it (<c>"s"</c> is <c>"S"</c>), or null when no key has that name.
    /// Where the enum cannot be found there is nothing to say, and the name goes as it was written.
    /// </summary>
    public string? KeyNameOf(ArzFile file, string name)
    {
        var keys = _keys ??= _compilation.GetTypeByMetadataName(ArzTarget.Key);
        if (keys == null) return name;
        return keys.GetMembers().FirstOrDefault(member => member is IFieldSymbol && string.Equals(member.Name, name, StringComparison.OrdinalIgnoreCase))?.Name;
    }

    private static string ParentNamespace(string ns)
    {
        var dot = ns.LastIndexOf('.');
        return dot > 0 ? ns.Substring(0, dot) : string.Empty;
    }

    private static INamespaceSymbol? NamespaceOf(IAssemblySymbol assembly, string name)
    {
        var ns = assembly.GlobalNamespace;
        if (name.Length == 0) return ns;
        foreach (var part in name.Split('.')) ns = ns?.GetNamespaceMembers().FirstOrDefault(member => member.Name == part);
        return ns;
    }

    /// <summary>
    /// The properties an attribute can set on a tag's type, the type's own first. Each is what
    /// <see cref="ResolveProperty"/> gives for its name, and none has a setter the user's code could not call.
    /// </summary>
    public IReadOnlyList<ArzMember> SettableProperties(ArzFile file, ArzTag tag)
    {
        var result = new List<ArzMember>();
        if (tag.Type is not { } type) return result;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var within = _compilation.Assembly;
        for (var t = (INamedTypeSymbol?)type; t != null && t.SpecialType != SpecialType.System_Object; t = t.BaseType)
        {
            foreach (var property in t.GetMembers().OfType<IPropertySymbol>())
            {
                if (property.IsStatic || property.IsIndexer || !seen.Add(property.Name)) continue;
                if (ResolveProperty(file, tag, property.Name, out _) is not { } member) continue;
                // The build tries what the binder lets it; an attribute the generated code could not write is not offered.
                if (member.Symbol?.SetMethod is { } set && !_compilation.IsSymbolAccessibleWithin(set, within)) continue;
                result.Add(member);
            }
        }
        return result;
    }

    /// <summary>The events a handler can be written for on a tag's type (<c>@onXxx</c>), the type's own first.</summary>
    public IReadOnlyList<IEventSymbol> Events(ArzTag tag)
    {
        var result = new List<IEventSymbol>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var within = _compilation.Assembly;
        for (var t = tag.Type; t != null && t.SpecialType != SpecialType.System_Object; t = t.BaseType)
        {
            foreach (var handler in t.GetMembers().OfType<IEventSymbol>())
            {
                if (!handler.IsStatic && seen.Add(handler.Name) && _compilation.IsSymbolAccessibleWithin(handler, within)) result.Add(handler);
            }
        }
        return result;
    }

    /// <summary>
    /// The attached properties an owner has for any element, as the static <c>Set…</c> methods behind them
    /// (<c>Grid.SetRow</c>, <c>ScrollViewer.SetVerticalScrollBarVisibility</c>), the owner's own first.
    /// </summary>
    public IReadOnlyList<IMethodSymbol> AttachedProperties(ArzFile file, string owner)
    {
        var result = new List<IMethodSymbol>();
        if (LookupType(file, owner) is not { } type) return result;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var within = _compilation.Assembly;
        for (var t = (INamedTypeSymbol?)type; t != null && t.SpecialType != SpecialType.System_Object; t = t.BaseType)
        {
            foreach (var method in t.GetMembers().OfType<IMethodSymbol>())
            {
                if (!method.IsStatic || method.Name.Length <= 3 || !method.Name.StartsWith("Set", StringComparison.Ordinal) || method.Parameters.Length != 2) continue;
                if (!IsAccessible(method.DeclaredAccessibility) || !_compilation.IsSymbolAccessibleWithin(method, within)) continue;
                if (seen.Add(method.Name)) result.Add(method);
            }
        }
        return result;
    }

    /// <summary>
    /// What <c>@onXxx</c> can name on a component: its delegate-typed properties, with the name to write after
    /// <c>@on</c>. A property "OnTick" is written <c>@onTick</c>, unless the component also has one named "Tick",
    /// which is found first.
    /// </summary>
    public IReadOnlyList<(string Name, ArzMember Member)> Callbacks(ArzFile file, ArzTag tag)
    {
        var found = new Dictionary<string, ArzMember>(StringComparer.Ordinal);
        foreach (var member in SettableProperties(file, tag))
        {
            if (member.Type is not INamedTypeSymbol { TypeKind: TypeKind.Delegate }) continue;
            var name = member.Name.Length > 2 && member.Name.StartsWith("On", StringComparison.Ordinal) ? member.Name.Substring(2) : member.Name;
            // Which of "Tick" and "OnTick" is written for is not a matter of order: it is the one named as written.
            if (!found.TryGetValue(name, out var other) || other.Name != name) found[name] = member;
        }
        return found.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => (pair.Key, pair.Value)).ToList();
    }

    /// <summary>
    /// The properties <c>@bind-…</c> is written for. On a component: its parameters that have a callback handing the new
    /// value back (<see cref="ChangeCallbackOf"/>). On a control: those with an <c>XxxChanged</c> event to listen to, and the one
    /// <c>@bind</c> alone binds by default. Any settable property with change notification can be bound; these are
    /// the ones made for input, so only those whose value is something typed in or chosen (a number, a boolean,
    /// a text, a point), not what a control is made of (<c>DataContext</c> has a Changed event too).
    /// </summary>
    public IReadOnlyList<ArzMember> BindableProperties(ArzFile file, ArzTag tag)
    {
        var settable = SettableProperties(file, tag);
        // A component: a parameter with a callback that hands the new value back (XxxChanged, or OnXxxChanged).
        if (tag.Kind == ArzKind.Component)
            return settable.Where(member => ChangeCallbackOf(file, tag, member.Name, member, out _) is { } callback && ReturnsNothingOrTask((INamedTypeSymbol)callback.Type)).ToList();
        var result = settable.Where(member => ResolveEvent(tag, member.Name + "Changed") != null && IsAValue(member)).ToList();
        if (ArzTarget.DefaultBindPropertyOf(tag.Name) is { } byDefault && result.All(member => member.Name != byDefault))
        {
            if (settable.FirstOrDefault(member => member.Name == byDefault) is { } member) result.Add(member);
        }
        return result;
    }

    /// <summary>
    /// The names a literal can be made of for a member, when they are a fixed set: the brushes for a brush, the
    /// colors for a color, each with the class it is a member of (<c>Brushes.Red</c>, <c>Colors.Red</c>). Enum
    /// members and booleans are read off the member's type by whoever asks.
    /// </summary>
    public IReadOnlyList<(string Holder, string Name)> ColorNames(ArzMember member)
    {
        var type = WithoutNull(member.Type);
        if (_brush != null && _brushes != null && (Same(type, _brush) || IsImplicit(type, _brush))) return StaticProperties(_brushes);
        if (_color != null && _colors != null && Same(type, _color)) return StaticProperties(_colors);
        return Array.Empty<(string, string)>();
    }

    private static bool IsAValue(ArzMember member)
    {
        var type = WithoutNull(member.Type);
        return type.IsValueType || type.SpecialType == SpecialType.System_String;
    }

    private static (string Holder, string Name)[] StaticProperties(INamedTypeSymbol holder)
        => holder.GetMembers().OfType<IPropertySymbol>().Where(property => property.IsStatic && property.GetMethod != null)
            .Select(property => (holder.Name, property.Name)).ToArray();

    // --- name lookup ---

    private (SemanticModel Model, int Position) Scope(ArzFile file)
    {
        if (_scopes.TryGetValue(file, out var scope)) return scope;
        throw new InvalidOperationException("No declaration was built for " + file.Path);
    }

    /// <summary>
    /// Binds a tag name the way the emitted <c>new X()</c> does. A component is a Control, whose members include
    /// <c>ContextMenu</c> and <c>Cursor</c>: binding the bare name as an expression would find those properties.
    /// </summary>
    private INamedTypeSymbol? LookupType(ArzFile file, string name)
    {
        if (!TypeName.IsMatch(name)) return null;
        var creation = ParseExpression("new " + name + "()");
        if (creation == null) return null;
        var scope = Scope(file);
        var info = scope.Model.GetSpeculativeSymbolInfo(scope.Position, creation, SpeculativeBindingOption.BindAsExpression);
        // The selected constructor; when the type cannot be instantiated, the candidates still name it.
        var symbol = info.Symbol ?? info.CandidateSymbols.FirstOrDefault();
        var type = symbol switch
        {
            IMethodSymbol constructor => constructor.ContainingType,
            INamedTypeSymbol candidate => candidate,
            _ => null,
        };
        return type != null && type.TypeKind != TypeKind.Error ? type : null;
    }

    /// <summary>Binds <paramref name="text"/> as a C# expression in the template context; returns it when it implicitly converts to the target type.</summary>
    public string? TryExpression(ArzFile file, string text, ITypeSymbol targetType)
    {
        var expression = ParseExpression(text);
        if (expression == null) return null;
        var scope = Scope(file);
        var info = scope.Model.GetSpeculativeTypeInfo(scope.Position, expression, SpeculativeBindingOption.BindAsExpression);
        if (info.Type == null || info.Type.TypeKind == TypeKind.Error) return null;
        return IsImplicit(info.Type, targetType) ? text : null;
    }

    // --- templates ---

    /// <summary>What a type is a template for: the <c>TItem</c> of a <c>Template&lt;TItem&gt;</c>, or null where the type is not a template.</summary>
    public ITypeSymbol? ContextOf(ITypeSymbol? type)
        => _template != null && type is INamedTypeSymbol { TypeKind: TypeKind.Delegate } named
           && SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, _template) ? named.TypeArguments[0] : null;

    /// <summary>
    /// What the member a name in the markup of a file names is a template for (<c>Row</c> in <c>@Row(item)</c>, <c>Row</c> in
    /// <c>@template="Row"</c>): null where it is no member of the file, or a member that is not a <c>Template&lt;TItem&gt;</c>.
    /// </summary>
    public ITypeSymbol? TemplateOf(ArzFile file, string name)
    {
        if (_template == null || !_scopes.TryGetValue(file, out var scope)) return null;
        var expression = ParseExpression(name);
        return expression == null ? null : ContextOf(TypeOfMember(scope, expression));
    }

    /// <summary>
    /// The expression <paramref name="text"/> as a call of a template that is a member of the file (<c>Row(item)</c>), where
    /// it is whole that: the template as written, what it is called with, and what each is. <paramref name="inside"/> is
    /// true where a template is called in it but the expression is more than the call (<c>Row(item) as Border</c>): that
    /// is not a place a template can be shown. <paramref name="error"/> says what is wrong with the call where the call
    /// gives the template something it is not for. <paramref name="textOffset"/> is where the expression starts in the
    /// file, or -1 where it is not the file's own text.
    /// </summary>
    public ArzTemplateCall? TemplateCall(ArzFile file, string text, int textOffset, out bool inside, out string? error)
    {
        inside = false;
        error = null;
        var expression = ParseExpression(text);
        if (expression == null || _template == null || !_scopes.TryGetValue(file, out var scope)) return null;
        var called = expression.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
            .Where(candidate => ContextOf(TypeOfMember(scope, candidate.Expression)) != null).ToArray();
        if (called.Length == 0) return null;
        var invocation = called[0];
        var context = ContextOf(TypeOfMember(scope, invocation.Expression))!;
        var templateText = invocation.Expression.ToString();
        if (!ReferenceEquals(invocation, expression))
        {
            inside = true;
            return null;
        }
        var arguments = invocation.ArgumentList.Arguments;
        if (arguments.Count != 1 || arguments[0].NameColon != null || arguments[0].RefKindKeyword.RawKind != 0)
        {
            error = "模板 " + templateText + " 用一个参数调用，是要显示的那一个：" + templateText + "(item)";
            return null;
        }
        var call = new ArzTemplateCall { Template = templateText, Context = context };
        var item = arguments[0].Expression;
        call.Item = item.ToString();
        if (textOffset >= 0)
        {
            // The parse keeps the text as it is, so where a piece is in the expression is where it is in the file.
            if (text.StartsWith(templateText, StringComparison.Ordinal)) call.TemplateOffset = textOffset;
            var at = text.IndexOf(call.Item, StringComparison.Ordinal);
            if (at >= 0) call.ItemOffset = textOffset + at;
        }
        var info = scope.Model.GetSpeculativeTypeInfo(scope.Position, item, SpeculativeBindingOption.BindAsExpression);
        call.ItemType = info.Type == null || info.Type.TypeKind == TypeKind.Error ? null : WithoutNull(info.Type);
        var wanted = WithoutNull(context);
        if (call.ItemType != null && !SymbolEqualityComparer.Default.Equals(call.ItemType, wanted) && !IsImplicit(call.ItemType, wanted))
            error = templateText + " 是给 " + wanted.ToDisplayString() + " 的模板，这里给它的 (" + call.Item + ") 是 " + call.ItemType.ToDisplayString();
        return call;
    }

    /// <summary>The type of what an expression in the markup names, where it names a member that holds one: a field, a property, a parameter, a local.</summary>
    private ITypeSymbol? TypeOfMember((SemanticModel Model, int Position) scope, ExpressionSyntax expression)
    {
        var info = scope.Model.GetSpeculativeSymbolInfo(scope.Position, expression, SpeculativeBindingOption.BindAsExpression);
        return info.Symbol switch
        {
            IFieldSymbol field => field.Type,
            IPropertySymbol property => property.Type,
            IParameterSymbol parameter => parameter.Type,
            ILocalSymbol local => local.Type,
            _ => null,
        };
    }

    /// <summary>
    /// What is wrong with the template a member of the file is (<c>@template="Row"</c>) being the template of the rows of a
    /// list whose items come from <paramref name="items"/>: null where nothing is. The list has to have what the template
    /// is for as its items.
    /// </summary>
    public string? TemplateOfList(ArzFile file, string template, string items)
    {
        var context = TemplateOf(file, template);
        if (context == null || !_scopes.TryGetValue(file, out var scope)) return null;
        var expression = ParseExpression(items);
        if (expression == null) return null;
        var info = scope.Model.GetSpeculativeTypeInfo(scope.Position, expression, SpeculativeBindingOption.BindAsExpression);
        if (info.Type == null || info.Type.TypeKind == TypeKind.Error || !IsList(info.Type, out var element) || element == null) return null;
        element = WithoutNull(element);
        var wanted = WithoutNull(context);
        if (SymbolEqualityComparer.Default.Equals(element, wanted) || IsImplicit(element, wanted)) return null;
        return template + " 是给 " + wanted.ToDisplayString() + " 的模板，条目 (" + items + ") 是 " + element.ToDisplayString();
    }

    /// <summary>Whether a control (what a template builds) can go where <paramref name="type"/> takes its value.</summary>
    public bool TakesControl(ITypeSymbol? type) => type != null && IsImplicit(_control, WithoutNull(type));

    /// <summary>
    /// The parameter a <c>@bind-Xxx</c> on a component gives the new value to: <c>XxxChanged</c>, or <c>OnXxxChanged</c>, whose
    /// delegate takes the type of <paramref name="member"/> as its last parameter. Null where there is none;
    /// <paramref name="near"/> is the one named so that takes something else, for the message.
    /// </summary>
    public ArzMember? ChangeCallbackOf(ArzFile file, ArzTag tag, string property, ArzMember member, out ArzMember? near)
    {
        near = null;
        var type = WithoutNull(member.Type);
        foreach (var name in new[] { property + "Changed", "On" + property + "Changed" })
        {
            var callback = ResolveProperty(file, tag, name, out _);
            if (callback?.Type is not INamedTypeSymbol { DelegateInvokeMethod: { } invoke }) continue;
            var last = invoke.Parameters.Length == 0 ? null : WithoutNull(invoke.Parameters[invoke.Parameters.Length - 1].Type);
            if (last != null && (SymbolEqualityComparer.Default.Equals(last, type) || IsImplicit(type, last))) return callback;
            near ??= callback;
        }
        return null;
    }

    /// <summary>The parameters a value bound on a component is given to and taken from: of <c>Xxx</c>, what it is set with; of the callback, what it hands back (its last parameter).</summary>
    public static (ITypeSymbol Value, ITypeSymbol? Back) TypesOfBind(ArzMember member, ArzMember? callback)
        => (WithoutNull(member.Type), callback?.Type is INamedTypeSymbol { DelegateInvokeMethod: { Parameters.Length: > 0 } invoke } ? WithoutNull(invoke.Parameters[invoke.Parameters.Length - 1].Type) : null);

    /// <summary>A type as it is said in a message: <c>int</c>, <c>DateTime</c>, <c>ImageEntry</c>.</summary>
    private static readonly SymbolDisplayFormat Short = SymbolDisplayFormat.MinimallyQualifiedFormat;

    /// <summary>A type as generated code writes it in a type position: <c>int</c>, <c>int?</c>, <c>global::App.ImageEntry?</c>.</summary>
    private static readonly SymbolDisplayFormat Declared = SymbolDisplayFormat.FullyQualifiedFormat
        .WithMiscellaneousOptions(SymbolDisplayFormat.FullyQualifiedFormat.MiscellaneousOptions | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    private static bool Numeric(ITypeSymbol type)
        => WithoutNull(type).SpecialType is SpecialType.System_Byte or SpecialType.System_SByte or SpecialType.System_Int16 or SpecialType.System_UInt16
            or SpecialType.System_Int32 or SpecialType.System_UInt32 or SpecialType.System_Int64 or SpecialType.System_UInt64 or SpecialType.System_IntPtr
            or SpecialType.System_UIntPtr or SpecialType.System_Single or SpecialType.System_Double or SpecialType.System_Decimal;

    private static bool IsSystem(ITypeSymbol type, string name)
        => type is INamedTypeSymbol named && named.MetadataName == name && named.ContainingNamespace is { Name: "System", ContainingNamespace.IsGlobalNamespace: true };

    /// <summary>
    /// What kind of text a type is written as and read as (<see cref="ArzBinding.Form"/>): numbers, dates and times, <c>Guid</c>,
    /// <c>bool</c>, <c>char</c> and enums; null for a type that has no text form of its own.
    /// </summary>
    public static string? FormOf(ITypeSymbol type)
    {
        type = WithoutNull(type);
        if (Numeric(type)) return type.SpecialType is SpecialType.System_IntPtr or SpecialType.System_UIntPtr ? "nint" : "number";
        if (type.SpecialType == SpecialType.System_DateTime) return "date";
        if (IsSystem(type, "TimeSpan")) return "span";
        if (type.SpecialType == SpecialType.System_Boolean) return "bool";
        if (type.SpecialType == SpecialType.System_Char) return "char";
        if (type.TypeKind == TypeKind.Enum) return "enum";
        if (IsSystem(type, "DateTimeOffset")) return "offset";
        if (IsSystem(type, "DateOnly")) return "dateOnly";
        if (IsSystem(type, "TimeOnly")) return "timeOnly";
        if (IsSystem(type, "Guid")) return "guid";
        return null;
    }

    /// <summary>True of a kind of text that takes a format string (<c>@bind:format</c>): everything but <c>bool</c>, <c>char</c> and enums.</summary>
    public static bool TakesFormat(string form) => form is not ("bool" or "char" or "enum");

    private const string HowConverter = "数字、日期时间、布尔、枚举、Guid、char 能直接绑；别的类型写 @bind:converter=\"类型名\"（一个类，里面有静态的 Convert 和 ConvertBack）";

    /// <summary>
    /// How a binding goes both ways between its target and what it is bound to, where the types are known: by C# itself
    /// where it converts; through the string form where one side is a string — written with the format of
    /// <c>@bind:format</c>, read by it where the type reads by one and by the culture otherwise; typed to half, nothing is
    /// written —; by a numeric cast; by the type test of what an <c>object</c> holds (<paramref name="of"/>: the
    /// <c>SelectedItem</c> of a list, a thing the component's callback hands back is not); or by the converter the binding
    /// names (<c>@bind:converter</c>: a class with a static <c>Convert</c> taking the target and a static <c>ConvertBack</c>
    /// taking what the control hands back, which throws <c>FormatException</c> for text that does not read). What cannot be
    /// is said through <paramref name="say"/>, at the target or the attribute that asked for it, and the binding is
    /// <see cref="ArzBinding.Broken"/>. <paramref name="target"/> null: nothing is known of the types, and nothing is said.
    /// </summary>
    /// <param name="value">What the control's property, or the component's parameter, takes.</param>
    /// <param name="back">What hands the value back: the type of what is read from the property, or of the callback's last parameter.</param>
    /// <param name="takes">What it is bound to, for the messages: <c>TextBox.Text</c>, or <c>参数 'Value'</c>.</param>
    /// <param name="handsBack">What hands it back, for the messages: the same, or <c>回调 'ValueChanged'</c>.</param>
    public ArzBinding BindingOf(ArzFile file, ITypeSymbol? target, ITypeSymbol value, ITypeSymbol back, ArzBindAttribute bind, bool of, string takes, string handsBack,
        int targetOffset, Action<string, string, int> say)
    {
        var plan = new ArzBinding { Format = bind.Format, ValueType = value.ToDisplayString(Declared) };
        if (bind.Format != null && bind.Converter != null) say("ARZ0002", "@bind:format 和 @bind:converter 写一个就行：转换器自己定格式", bind.FormatOffset);
        if (bind.Converter is { } named)
        {
            var at = bind.ConverterOffset >= 0 ? bind.ConverterOffset : bind.Offset;
            if (TypeAsWritten(file, named) is not { } looked)
            {
                say("ARZ0005", "@bind:converter：找不到类型 '" + named + "'", at);
                plan.Broken = true;
                return plan;
            }
            if (looked is not INamedTypeSymbol converter)
            {
                say("ARZ0002", "@bind:converter '" + named + "' 是类型参数，不是类：转换器是一个类，里面有静态的 Convert 和 ConvertBack", at);
                plan.Broken = true;
                return plan;
            }
            plan.ConverterType = converter.ToDisplayString(Fq);
            plan.Forward = plan.Back = ArzWay.Converter;
            if (target != null)
            {
                var said = converter.ToDisplayString(Short);
                var forward = Method(converter, "Convert", target, value, said, "把目标 (" + bind.Target + ") 变成 " + takes + " 要的", say, at);
                plan.Broken = forward == null
                    || Method(converter, "ConvertBack", back, target, said, "把 " + handsBack + " 的值变成目标 (" + bind.Target + ") 的类型 " + target.ToDisplayString(Short), say, at) == null;
            }
            return plan;
        }
        if (target == null) return plan;
        plan.TargetType = target.ToDisplayString(Declared);
        plan.PatternType = WithoutNull(target).WithNullableAnnotation(NullableAnnotation.None).ToDisplayString(Declared);
        plan.Nullable = target.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;
        plan.AcceptsNull = plan.Nullable || target.IsReferenceType;

        // The target goes to what the control takes.
        if (value.SpecialType == SpecialType.System_String && target.SpecialType != SpecialType.System_String)
        {
            if (FormOf(target) is not { } form)
            {
                say("ARZ0007", "目标 (" + bind.Target + ") 是 " + target.ToDisplayString(Short) + "，" + takes + " 是 string：" + HowConverter, targetOffset);
                plan.Broken = true;
                return plan;
            }
            plan.Forward = ArzWay.Text;
            plan.Form = form;
            plan.FormType = WithoutNull(target).ToDisplayString(Declared);
        }
        else if (!Fits(target, value) || (plan.Nullable && value.IsValueType && value.OriginalDefinition.SpecialType != SpecialType.System_Nullable_T))
        {
            if (!Numeric(target) || !Numeric(value))
            {
                say("ARZ0007", "目标 (" + bind.Target + ") 是 " + target.ToDisplayString(Short) + "，给不了 " + takes + "（" + value.ToDisplayString(Short) + "）：" + HowConverter, targetOffset);
                plan.Broken = true;
                return plan;
            }
            plan.Forward = ArzWay.Cast;
        }

        // What hands it back goes to the target.
        if (back.SpecialType == SpecialType.System_String && target.SpecialType != SpecialType.System_String)
        {
            var form = plan.Form ?? FormOf(target);
            if (form == null)
            {
                say("ARZ0007", handsBack + " 是 string，写不进目标 (" + bind.Target + "：" + target.ToDisplayString(Short) + ")：" + HowConverter, targetOffset);
                plan.Broken = true;
                return plan;
            }
            plan.Form = form;
            plan.FormType = WithoutNull(target).ToDisplayString(Declared);
            plan.Back = ArzWay.Read;
        }
        else if (!Fits(back, target) || (plan.Nullable && back.IsValueType && back.OriginalDefinition.SpecialType != SpecialType.System_Nullable_T))
        {
            var nullableBack = back.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;
            var inner = nullableBack ? ((INamedTypeSymbol)back).TypeArguments[0] : back;
            if (nullableBack && !plan.Nullable && (Fits(inner, target) || (Numeric(inner) && Numeric(target))))
            {
                plan.Back = ArzWay.Cast;
                plan.HandsNullable = true;
            }
            else if (Numeric(inner) && Numeric(target)) plan.Back = ArzWay.Cast;
            else if (of && back.SpecialType == SpecialType.System_Object) plan.Back = ArzWay.Of;
            else
            {
                say("ARZ0007", handsBack + " 是 " + back.ToDisplayString(Short) + "，写不进目标 (" + bind.Target + "：" + target.ToDisplayString(Short) + ")：" + HowConverter, targetOffset);
                plan.Broken = true;
                return plan;
            }
        }
        if (bind.Format != null)
        {
            var at = bind.FormatOffset >= 0 ? bind.FormatOffset : bind.Offset;
            if (plan.Forward != ArzWay.Text && plan.Back != ArzWay.Read)
                say("ARZ0002", "@bind:format 用在一边是 string 的绑定上（TextBox.Text 这类）：这里 " + takes + " 是 " + value.ToDisplayString(Short) + "，目标是 " + target.ToDisplayString(Short), at);
            else if (!TakesFormat(plan.Form!))
                say("ARZ0002", "@bind:format：bool、char、枚举没有格式可写（数字、日期时间、Guid 有）", at);
        }
        return plan;
    }

    /// <summary>
    /// The converter's method of that name: static, public, taking one value of the type it is given and returning what is
    /// asked for; of several, the one that does. Null where there is none, or where it does not fit — said then, with
    /// <paramref name="forWhat"/> as what it is for.
    /// </summary>
    private IMethodSymbol? Method(INamedTypeSymbol converter, string name, ITypeSymbol given, ITypeSymbol result, string said, string forWhat, Action<string, string, int> say, int at)
    {
        var methods = converter.GetMembers(name).OfType<IMethodSymbol>()
            .Where(method => method.IsStatic && method.TypeParameters.Length == 0 && method.Parameters.Length == 1 && IsAccessible(method.DeclaredAccessibility)).ToArray();
        if (methods.Length == 0)
        {
            say("ARZ0007", "@bind:converter '" + said + "' 上没有静态方法 " + name + "(" + given.ToDisplayString(Short) + ")，" + forWhat
                + "：转换器是一个类，里面有静态的 Convert 和 ConvertBack，各一个参数", at);
            return null;
        }
        foreach (var method in methods)
        {
            if (Fits(given, method.Parameters[0].Type) && Fits(method.ReturnType, result)) return method;
        }
        var taking = methods.FirstOrDefault(method => Fits(given, method.Parameters[0].Type));
        if (taking != null)
        {
            say("ARZ0007", "@bind:converter '" + said + "' 的 " + name + " 返回 " + taking.ReturnType.ToDisplayString(Short) + "，给不了 " + result.ToDisplayString(Short) + "，" + forWhat, at);
            return null;
        }
        var first = methods[0];
        say("ARZ0007", "@bind:converter '" + said + "' 的 " + name + "(" + first.Parameters[0].Type.ToDisplayString(Short) + ") 收不了 " + given.ToDisplayString(Short) + "，" + forWhat, at);
        return null;
    }

    /// <summary>The type an expression written in the markup has, where the compiler can say: null for an error type, or where it cannot.</summary>
    public ITypeSymbol? TypeOf(ArzFile file, string text)
    {
        if (!_scopes.TryGetValue(file, out var scope)) return null;
        var expression = ParseExpression(text);
        if (expression == null) return null;
        var info = scope.Model.GetSpeculativeTypeInfo(scope.Position, expression, SpeculativeBindingOption.BindAsExpression);
        return info.Type == null || info.Type.TypeKind == TypeKind.Error ? null : info.Type;
    }

    /// <summary>Whether a value of one type can be given where the other is asked for, the way C# converts by itself.</summary>
    public bool Fits(ITypeSymbol from, ITypeSymbol to) => IsImplicit(from, to);

    /// <summary>
    /// Whether a delegate, when called, is done when it returns void or a task that can be waited for: what a handler of
    /// it can be written as (plain, or <c>async</c> where it returns a task).
    /// </summary>
    public static bool ReturnsNothingOrTask(INamedTypeSymbol delegateType)
    {
        var type = delegateType.DelegateInvokeMethod?.ReturnType;
        if (type == null) return false;
        return type.SpecialType == SpecialType.System_Void ||
               type is INamedTypeSymbol named && named.ContainingNamespace.ToDisplayString() == "System.Threading.Tasks" && (named.Name == "Task" || named.Name == "ValueTask");
    }

    /// <summary>Whether a delegate hands back a task a handler can wait for (it returns Task or ValueTask).</summary>
    public static bool ReturnsTask(INamedTypeSymbol delegateType)
        => delegateType.DelegateInvokeMethod?.ReturnType is INamedTypeSymbol named &&
           named.ContainingNamespace.ToDisplayString() == "System.Threading.Tasks" && (named.Name == "Task" || named.Name == "ValueTask");

    /// <summary>Whether an already-written binding expression has the C# type string (a dynamic image path).</summary>
    public bool IsStringExpression(ArzFile file, string text)
    {
        var expression = ParseExpression(text);
        if (expression == null) return false;
        var scope = Scope(file);
        var info = scope.Model.GetSpeculativeTypeInfo(scope.Position, expression, SpeculativeBindingOption.BindAsExpression);
        return info.Type != null && info.Type.SpecialType == SpecialType.System_String;
    }

    // --- design variables (@theme) ---

    private static readonly Regex ThemeVariable = new Regex(@"^var\(\s*([A-Za-z_]\w*)\s*\)$", RegexOptions.Compiled);

    /// <summary>
    /// The design variables the <c>@theme</c> blocks of this compilation define: the name, and what it is for the light
    /// theme and for the dark one where written.
    /// </summary>
    public IReadOnlyDictionary<string, (string? Light, string? Dark)> Variables => _theme;

    /// <summary>Whether a design variable can be given to a property: it is a string, read as the literal form of the property's type.</summary>
    public bool ReadsVariables(ArzMember member)
    {
        var type = WithoutNull(member.Type);
        return IsText(member) || type.SpecialType == SpecialType.System_Object || StringForm(type, type.ToDisplayString(Fq)) != null;
    }

    /// <summary>The design variable an attribute value reads ("var(Surface)"), or null where the value reads none.</summary>
    public static string? ThemeName(string text)
    {
        var match = ThemeVariable.Match(text.Trim());
        return match.Success ? match.Groups[1].Value : null;
    }

    /// <summary>
    /// The C# that gives <paramref name="member"/> the value of the design variable <paramref name="name"/>: the variable
    /// is a string, read as the literal form of the member's type is, the way a string expression is
    /// (<see cref="ExpressionFor"/>). It is read where it stands, in an effect, and again when the theme being shown
    /// changes. Where the <c>@theme</c> blocks of this compilation say what the variable is, each value is checked now
    /// against the property (<paramref name="error"/>); where none defines it while some define others, that is said
    /// as a warning (<paramref name="doubt"/>): the theme may be written in another project.
    /// </summary>
    public string? ThemeValue(ArzFile file, ArzMember member, string name, out string? error, out string? doubt)
    {
        error = null;
        doubt = null;
        var type = WithoutNull(member.Type);
        var form = IsText(member) || type.SpecialType == SpecialType.System_Object ? "{0}" : StringForm(type, type.ToDisplayString(Fq));
        if (form == null)
        {
            error = "属性 " + member.Name + " 的类型 " + type.Name + " 没有字面量形式，读不了主题变量 var(" + name + ")（用 @(...) 表达式）";
            return null;
        }
        if (_theme.TryGetValue(name, out var known))
        {
            foreach (var (shown, value) in new[] { ("亮色", known.Light), ("暗色", known.Dark) })
            {
                if (value == null || form == "{0}") continue;
                if (ConvertLiteral(file, member, value, out var said) == null)
                {
                    error = "主题变量 '" + name + "' 的" + shown + "值 '" + value + "' 读不了：" + said;
                    return null;
                }
            }
        }
        else if (_theme.Count > 0) doubt = "主题变量 '" + name + "' 没有定义：@theme 里没有它";

        var read = "global::Arazor.Runtime.ThemeVariables.Value(" + ArzCode.Str(name) + ", static __arzT => " + string.Format(CultureInfo.InvariantCulture, form, "__arzT") + ")";
        return IsText(member) ? "global::Arazor.Runtime.ArazorRuntime.ToText(" + read + ")" : read;
    }

    // --- classes and the rules that select them, over every file of the compilation ---

    /// <summary>A rule of a <c>@style</c> block: the file it is written in, where its Classes is, the type it selects (where that resolved), and the classes it asks for, pseudo-classes left out.</summary>
    internal sealed class Rule
    {
        public Rule(ArzFile file, int offset, INamedTypeSymbol? type, HashSet<string> classes)
        {
            File = file;
            Offset = offset;
            Type = type;
            Classes = classes;
        }

        public ArzFile File { get; }
        public int Offset { get; }
        public INamedTypeSymbol? Type { get; }
        public HashSet<string> Classes { get; }
    }

    private List<Rule>? _rules;
    private int _withMarkup;

    /// <summary>
    /// Every rule of every <c>@style</c> block of the compilation with every class an element of the markup writes: gathered
    /// once, in one walk over every file — a class an element writes is asked of the rules of every file, and a rule's
    /// classes are asked of what every file writes.
    /// </summary>
    private List<Rule> Rules
    {
        get
        {
            if (_rules is { } gathered) return gathered;
            var rules = _rules = new List<Rule>();
            foreach (var file in _declarations.Keys)
            {
                var document = file.Document;
                if (document == null) continue;
                foreach (var node in document.Styles) Walk(node, file, rules, rule: true);
                if (document.Root is not { } root) continue;
                _withMarkup++;
                Walk(root, file, rules, rule: false);
            }
            return rules;
        }
    }

    private readonly HashSet<string> _written = new(StringComparer.Ordinal);

    /// <summary>What the elements of a file write as classes, and what its rules ask for: an element inside a rule is a rule.</summary>
    private void Walk(ArzNode node, ArzFile file, List<Rule> rules, bool rule)
    {
        switch (node)
        {
            case ArzElement element:
                foreach (var attribute in element.Attributes)
                {
                    if (attribute is not ArzLiteralAttribute { Name: ArzTarget.ClassesAttribute } byClass || NamesOfRule(byClass.Value) is not { } names) continue;
                    if (rule) rules.Add(new Rule(file, byClass.Offset, ResolveTag(file, element.Tag).Type, names));
                    else foreach (var name in names) _written.Add(name);
                }
                foreach (var child in element.Children) Walk(child, file, rules, rule);
                break;
            case ArzIf branchy:
                foreach (var branch in branchy.Branches) foreach (var child in branch.Children) Walk(child, file, rules, rule);
                break;
            case ArzForeach loop:
                foreach (var child in loop.Children) Walk(child, file, rules, rule);
                break;
        }
    }

    /// <summary>The class names a Classes asks for, without its pseudo-classes; null where none is a name.</summary>
    internal static HashSet<string>? NamesOfRule(string raw)
    {
        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (var token in raw.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var name = token.Split(':')[0];
            if (name.Length > 0) names.Add(name);
        }
        return names.Count == 0 ? null : names;
    }

    /// <summary>A class an element writes that no rule selects: what the rules say of it.</summary>
    internal sealed class UnselectedClass
    {
        /// <summary>The class as written.</summary>
        public string Name = "";
        /// <summary>What the rules ask for that is near enough to be it mistyped.</summary>
        public string[] Near = [];
        /// <summary>The types the rules asking for the class select, where none selects this element.</summary>
        public string[] Types = [];
    }

    /// <summary>
    /// The classes written on an element of <paramref name="type"/> that no rule of any <c>@style</c> block selects — said
    /// of only where the rules themselves say something is wrong. Rules ask for the class, and select other types
    /// (<see cref="UnselectedClass.Types"/>): the type of a rule is wrong, or the element is. Or a rule asks for one near
    /// enough to be the class mistyped (<see cref="UnselectedClass.Near"/>: what the rules that would select this element
    /// ask for first). A class no rule asks for, nor one near it, is not said of: it is a mark the code finds the control
    /// by, or its rules are XAML's or another project's. Nothing where no rule asks for any class, nor of a type that did
    /// not resolve.
    /// </summary>
    public IReadOnlyList<UnselectedClass> Unselected(INamedTypeSymbol? type, string raw)
    {
        var result = new List<UnselectedClass>();
        if (type == null) return result;
        var asked = Rules.Where(rule => rule.Classes.Count > 0).ToArray();
        if (asked.Length == 0) return result;
        var mine = asked.Where(rule => rule.Type == null || DerivesFrom(type, rule.Type)).ToArray();
        foreach (var name in NamesOfRule(raw) ?? [])
        {
            var ofName = asked.Where(rule => rule.Classes.Contains(name)).ToArray();
            // A rule whose type did not resolve is taken to select anything: what it is, is not known.
            if (ofName.Any(rule => rule.Type == null || DerivesFrom(type, rule.Type))) continue;
            if (ofName.Length > 0)
            {
                result.Add(new UnselectedClass { Name = name, Types = ofName.Select(rule => rule.Type!.Name).Distinct().ToArray() });
                continue;
            }
            var near = NearTo(name, mine.Length > 0 ? mine : asked);
            if (near.Length > 0) result.Add(new UnselectedClass { Name = name, Near = near });
        }
        return result;

        static string[] NearTo(string name, Rule[] rules)
        {
            var near = new List<string>();
            foreach (var candidate in rules.SelectMany(rule => rule.Classes))
                if (!near.Contains(candidate) && Close(name, candidate)) near.Add(candidate);
            return near.ToArray();
        }
    }

    /// <summary>
    /// The classes a rule asks for that nothing in the project writes while an element writes one near enough to be it
    /// that no rule selects: the rule and the element disagree, and one of them is mistyped — each with what the elements
    /// write that was meant. A rule whose class is simply written nowhere is not said of: the class may be added by XAML,
    /// or by another project the style sheet is for. Nothing is said of a project with no markup.
    /// </summary>
    public IEnumerable<(string Name, string[] Like)> Mistyped(IEnumerable<string> classes)
    {
        var rules = Rules;
        var selected = new HashSet<string>(rules.SelectMany(rule => rule.Classes), StringComparer.Ordinal);
        foreach (var name in Unwritten(classes))
        {
            var like = _written.Where(other => !selected.Contains(other) && Close(name, other)).ToArray();
            if (like.Length > 0) yield return (name, like);
        }
    }

    /// <summary>
    /// The classes nothing in the project writes: no element of any file's markup, and no string in any file of the
    /// compilation (a class the code adds is a string somewhere). Nothing of a project with no markup.
    /// </summary>
    private IReadOnlyList<string> Unwritten(IEnumerable<string> classes)
    {
        _ = Rules;
        if (_withMarkup == 0) return [];
        var left = classes.Where(name => !_written.Contains(name)).Distinct().ToList();
        foreach (var tree in _compilation.SyntaxTrees)
        {
            if (left.Count == 0) break;
            WrittenIn(tree.GetText().ToString(), left);
        }
        foreach (var declaration in _declarations.Values)
        {
            if (left.Count == 0) break;
            // The file's own text, its rules left out (a rule asks for a class, it does not write it): a class the code
            // of a view adds.
            var document = declaration.File.Document;
            var source = declaration.File.Source;
            if (document != null && document.StyleOffset >= 0)
            {
                WrittenIn(source.Substring(0, document.StyleOffset), left);
                if (document.StyleEnd > document.StyleOffset && document.StyleEnd <= source.Length) WrittenIn(source.Substring(document.StyleEnd), left);
            }
            else WrittenIn(source, left);
        }
        return left;

        static void WrittenIn(string text, List<string> left)
            => left.RemoveAll(name => text.IndexOf("\"" + name + "\"", StringComparison.Ordinal) >= 0);
    }

    /// <summary>
    /// Whether two names are near enough that one may be the other mistyped: a letter apart, or two swapped, or two
    /// apart when long; never tiny.
    /// </summary>
    private static bool Close(string one, string other)
    {
        if (string.Equals(one, other, StringComparison.OrdinalIgnoreCase)) return !string.Equals(one, other, StringComparison.Ordinal);
        if (one.Length < 3 || other.Length < 3) return false;
        var limit = Math.Min(one.Length, other.Length) <= 4 ? 1 : 2;
        if (Math.Abs(one.Length - other.Length) > limit) return false;
        var earlier = new int[0];
        var previous = new int[other.Length + 1];
        for (var j = 0; j <= other.Length; j++) previous[j] = j;
        for (var i = 1; i <= one.Length; i++)
        {
            var current = new int[other.Length + 1];
            current[0] = i;
            var best = i;
            for (var j = 1; j <= other.Length; j++)
            {
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + (one[i - 1] == other[j - 1] ? 0 : 1));
                // Two letters swapped are one slip.
                if (i > 1 && j > 1 && one[i - 1] == other[j - 2] && one[i - 2] == other[j - 1]) current[j] = Math.Min(current[j], earlier[j - 2] + 1);
                best = Math.Min(best, current[j]);
            }
            if (best > limit) return false;
            earlier = previous;
            previous = current;
        }
        return previous[other.Length] <= limit;
    }

    // --- string expressions ---

    private const string Literals = "global::Arazor.Runtime.Literals";

    /// <summary>
    /// The C# that gives <paramref name="member"/> the value the expression <paramref name="code"/> writes for it in an
    /// attribute: <paramref name="tracked"/>, the expression as the generated code has it, where the expression is of the
    /// member's type, or of a type the C# compiler is to judge. Where the expression is a string and the member is of a
    /// type with a literal form — a brush, a color, a thickness, a font — it is what reads that form at run time, as the
    /// literal is read when the generator compiles it (<c>Foreground="@(_failed ? "#EF4444" : "#22C55E")"</c>).
    /// A string written out in the expression is read now, as a literal is: what would be read wrong at run time is
    /// said here (<paramref name="error"/>), and nothing is given back for it.
    /// </summary>
    public string? ExpressionFor(ArzFile file, ArzMember member, string code, string tracked, out string? error)
    {
        error = null;
        var type = WithoutNull(member.Type);
        // Text and raw content are given as they are (ToText is the emitter's); an image path too (ToImageSource).
        if (type.SpecialType is SpecialType.System_String or SpecialType.System_Object || IsImageType(type)) return null;
        var form = StringForm(type, type.ToDisplayString(Fq));
        if (form == null) return null;

        var expression = ParseExpression(code);
        if (expression == null) return null;
        var scope = Scope(file);
        var info = scope.Model.GetSpeculativeTypeInfo(scope.Position, expression, SpeculativeBindingOption.BindAsExpression);
        if (info.Type == null || info.Type.SpecialType != SpecialType.System_String) return null;

        // A string written out whole is a literal, and is made into the value as one is.
        if (expression is LiteralExpressionSyntax { Token.Value: string written })
        {
            var literal = ConvertLiteral(file, member, written, out error);
            return literal;
        }
        // The arms of a conditional written out are read as literals too: the generator says what is wrong with them,
        // not a run time.
        if (expression is ConditionalExpressionSyntax { WhenTrue: LiteralExpressionSyntax { Token.Value: string yes }, WhenFalse: LiteralExpressionSyntax { Token.Value: string no } })
        {
            if (ConvertLiteral(file, member, yes, out var saidYes) == null) { error = saidYes; return null; }
            if (ConvertLiteral(file, member, no, out var saidNo) == null) { error = saidNo; return null; }
        }
        return string.Format(CultureInfo.InvariantCulture, form, "(" + tracked + ")");
    }

    /// <summary>
    /// How a string is read as the literal form of <paramref name="type"/>: a format whose <c>{0}</c> is where the string
    /// expression goes, or null where the type has none. They are the forms the literal of an attribute is read with
    /// (<see cref="ConvertLiteral"/>), read at run time by <c>Arazor.Runtime.Literals</c> and the type's own Parse.
    /// </summary>
    private string? StringForm(ITypeSymbol type, string display)
    {
        // A number or an enum is written in text the way its literal is: a number in the invariant culture,
        // an enum by a name (or several separated by commas), ignoring the case as the literal does.
        if (IsNumberType(type.SpecialType))
            return "global::System." + type.Name + ".Parse({0}, global::System.Globalization.CultureInfo.InvariantCulture)";
        if (type.TypeKind == TypeKind.Enum)
            return "global::System.Enum.Parse<" + display + ">({0}, true)";
        switch (type.ToDisplayString())
        {
            case ArzTarget.Thickness:
            case ArzTarget.CornerRadius:
            case ArzTarget.Point:
            case ArzTarget.Size:
            case ArzTarget.Rect:
            case ArzTarget.GridLength:
                return Literals + "." + type.Name + "({0})";
            case "System.TimeSpan":
                return "global::System.TimeSpan.Parse({0}, global::System.Globalization.CultureInfo.InvariantCulture)";
            case "System.Globalization.CultureInfo":
                return "new global::System.Globalization.CultureInfo({0})";
        }
        // The reader gives an IBrush: it is for a member that takes one (not for one typed SolidColorBrush).
        if (_brush != null && IsImplicit(_brush, type)) return Literals + ".Brush({0})";
        if (_color != null && Same(type, _color)) return Literals + ".Color({0})";
        if (_transform != null && Same(type, _transform)) return _transformOperations + ".Parse({0})";

        // A public constructor taking a single string: the string is that argument (FontFamily("Inter")).
        var constructor = (type as INamedTypeSymbol)?.Constructors.FirstOrDefault(c =>
            c.DeclaredAccessibility == Accessibility.Public && c.Parameters.Length == 1 && c.Parameters[0].Type.SpecialType == SpecialType.System_String);
        if (constructor != null) return "new " + display + "({0})";

        // A type of the UI framework that reads its own XAML literal form: Geometry, BoxShadows, KeyGesture…
        var parser = (type as INamedTypeSymbol)?.GetMembers("Parse").OfType<IMethodSymbol>().FirstOrDefault(method =>
            method.IsStatic && method.DeclaredAccessibility == Accessibility.Public && method.Parameters.Length == 1 &&
            method.Parameters[0].Type.SpecialType == SpecialType.System_String && IsImplicit(method.ReturnType, type));
        if (parser != null && type.ContainingNamespace?.ToDisplayString().StartsWith(ArzTarget.RootNamespace, StringComparison.Ordinal) == true)
            return display + ".Parse({0})";
        return null;
    }

    private static ExpressionSyntax? ParseExpression(string text)
    {
        if (text.Length == 0) return null;
        try
        {
            var expression = SyntaxFactory.ParseExpression(text, options: ExpressionOptions);
            return expression.ContainsDiagnostics ? null : expression;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Qualified access to a member: a member symbol's own display string is only its name ("Red").</summary>
    private static string Qualified(ISymbol member) => member.ContainingType.ToDisplayString(Fq) + "." + member.Name;

    private static bool IsAccessible(Accessibility accessibility)
        => accessibility is Accessibility.Public or Accessibility.Internal or Accessibility.ProtectedOrInternal;

    private static ITypeSymbol WithoutNull(ITypeSymbol type)
        => type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T ? ((INamedTypeSymbol)type).TypeArguments[0] : type;

    // --- literal conversion ---

    /// <summary>
    /// Converts an XAML-style attribute literal into a C# expression for the property's real type.
    /// Returns null (with <paramref name="error"/>) when the text is not valid for that type.
    /// </summary>
    public string? ConvertLiteral(ArzFile file, ArzMember member, string raw, out string? error)
    {
        error = null;
        var text = raw.Trim();
        var type = WithoutNull(member.Type);
        var display = type.ToDisplayString(Fq);

        if (type.TypeKind == TypeKind.Enum) return ConvertEnum(file, type, text, out error);

        if (type.SpecialType == SpecialType.System_Boolean)
        {
            if (string.Equals(text, "true", StringComparison.OrdinalIgnoreCase)) return "true";
            if (string.Equals(text, "false", StringComparison.OrdinalIgnoreCase)) return "false";
            error = "需要 true / false（动态值请写成 @(...) 表达式）";
            return null;
        }

        if (IsNumberType(type.SpecialType)) return ConvertNumber(file, member.Type, type.SpecialType, text, out error);

        // Text is text: it is never treated as a C# expression.
        if (type.SpecialType == SpecialType.System_String || type.SpecialType == SpecialType.System_Object) return ArzCode.Str(text);

        // A qualified name ("Brushes.Red", "FontFamily.Default") is always an expression; "1.5" is not one.
        if (text.IndexOf('.') >= 0 && !Number.IsMatch(text))
        {
            var qualified = TryExpression(file, text, member.Type);
            if (qualified != null) return qualified;
        }

        switch (type.ToDisplayString())
        {
            case ArzTarget.Thickness:
                return ConvertNumbers(text, new[] { 1, 2, 4 }, "new " + display + "({0})", "'16'、'16,8' 或 '左,上,右,下'", out error);
            case ArzTarget.CornerRadius:
                return ConvertNumbers(text, new[] { 1, 2, 4 }, "new " + display + "({0})", "'8'、'8,4' 或 '左上,右上,右下,左下'", out error);
            case ArzTarget.Point:
                return ConvertNumbers(text, new[] { 2 }, "new " + display + "({0})", "'x,y'", out error);
            case ArzTarget.Size:
                return ConvertNumbers(text, new[] { 2 }, "new " + display + "({0})", "'宽,高'", out error);
            case ArzTarget.Rect:
                return ConvertNumbers(text, new[] { 4 }, "new " + display + "({0})", "'x,y,宽,高'", out error);
            case ArzTarget.GridLength:
                return ConvertGridLength(text, display, out error);
            case "System.TimeSpan":
                return "global::System.TimeSpan.Parse(" + ArzCode.Str(text) + ", global::System.Globalization.CultureInfo.InvariantCulture)";
            case "System.Globalization.CultureInfo":
                return "new global::System.Globalization.CultureInfo(" + ArzCode.Str(text) + ")";
        }

        if (_brush != null && (Same(type, _brush) || IsImplicit(type, _brush))) return ConvertBrush(file, member.Type, text, out error);
        if (_color != null && Same(type, _color)) return ConvertColor(text, out error);

        // An interface has no Parse of its own: the literal forms of these two are read the way XAML's converters do.
        if (_transform != null && Same(type, _transform) && Transform.IsMatch(text))
            return _transformOperations + ".Parse(" + ArzCode.Str(text) + ")";
        if (_image != null && Same(type, _image) && ImagePath.IsMatch(text) && _declarations.TryGetValue(file, out var owner))
            return "global::Arazor.Runtime.ArazorRuntime.LoadImage(" + ArzCode.Str(text) + ", typeof(" + owner.ClassName + ").Assembly)";

        // A bare word for a type with a one-argument constructor taking an enum: Cursor(StandardCursorType.Hand).
        var constructor = (type as INamedTypeSymbol)?.Constructors.FirstOrDefault(c =>
            c.DeclaredAccessibility == Accessibility.Public && c.Parameters.Length == 1 && c.Parameters[0].Type.TypeKind == TypeKind.Enum);
        if (constructor != null && Identifier.IsMatch(text))
        {
            var enumMember = EnumMember(constructor.Parameters[0].Type, text);
            if (enumMember != null) return "new " + display + "(" + constructor.Parameters[0].Type.ToDisplayString(Fq) + "." + enumMember.Name + ")";
        }

        // A public constructor taking a single string: the text is that argument (Grid.ColumnDefinitions("*,Auto"), FontFamily("Inter")).
        var stringConstructor = (type as INamedTypeSymbol)?.Constructors.FirstOrDefault(c =>
            c.DeclaredAccessibility == Accessibility.Public && c.Parameters.Length == 1 && c.Parameters[0].Type.SpecialType == SpecialType.System_String);
        if (stringConstructor != null) return "new " + display + "(" + ArzCode.Str(text) + ")";

        // A type of the UI framework that reads its own XAML literal form: Geometry, BoxShadows, KeyGesture, RelativePoint…
        var parser = (type as INamedTypeSymbol)?.GetMembers("Parse").OfType<IMethodSymbol>().FirstOrDefault(method =>
            method.IsStatic && method.DeclaredAccessibility == Accessibility.Public && method.Parameters.Length == 1 &&
            method.Parameters[0].Type.SpecialType == SpecialType.System_String && IsImplicit(method.ReturnType, type));
        if (parser != null && constructor == null && text.Length > 0 && type.ContainingNamespace?.ToDisplayString().StartsWith(ArzTarget.RootNamespace, StringComparison.Ordinal) == true)
            return display + ".Parse(" + ArzCode.Str(text) + ")";

        var expression = TryExpression(file, text, member.Type);
        if (expression != null) return expression;
        if (_transform != null && Same(type, _transform))
            error = "RenderTransform 需要 rotate(90deg) / translate(8px, 0px) / scale(1.5) / skew(5deg) / matrix(…)，用空格分隔；动态值写成 @(...) 表达式";
        else error = "无法把 '" + text + "' 转换为 " + type.Name + "：请写成 C# 表达式（@(...) 或 类型.成员）";
        return null;
    }

    private static bool IsNumberType(SpecialType type)
        => type is SpecialType.System_Byte or SpecialType.System_SByte or SpecialType.System_Int16 or SpecialType.System_Int32
            or SpecialType.System_Int64 or SpecialType.System_UInt16 or SpecialType.System_UInt32 or SpecialType.System_UInt64
            or SpecialType.System_Single or SpecialType.System_Double or SpecialType.System_Decimal;

    private string? ConvertEnum(ArzFile file, ITypeSymbol type, string text, out string? error)
    {
        error = null;
        var display = type.ToDisplayString(Fq);
        var result = new List<string>();
        foreach (var part in text.Split(',').Select(part => part.Trim()))
        {
            var member = EnumMember(type, part);
            if (member != null)
            {
                result.Add(display + "." + member.Name);
                continue;
            }
            var expression = TryExpression(file, part, type); // "FontWeight.Bold", "Dock.Left"
            if (expression != null)
            {
                result.Add("(" + expression + ")");
                continue;
            }
            error = "枚举 " + type.Name + " 没有成员 '" + part + "'（可用：" +
                    string.Join(", ", type.GetMembers().OfType<IFieldSymbol>().Where(field => field.HasConstantValue).Select(field => field.Name)) + "）";
            return null;
        }
        return string.Join(" | ", result);
    }

    private static IFieldSymbol? EnumMember(ITypeSymbol type, string name)
        => type.GetMembers().OfType<IFieldSymbol>().FirstOrDefault(field => field.HasConstantValue && string.Equals(field.Name, name, StringComparison.OrdinalIgnoreCase));

    private string? ConvertNumber(ArzFile file, ITypeSymbol targetType, SpecialType type, string text, out string? error)
    {
        error = null;
        var floating = type is SpecialType.System_Single or SpecialType.System_Double;
        if (floating && string.Equals(text, "Auto", StringComparison.OrdinalIgnoreCase)) return "double.NaN";
        if (floating && string.Equals(text, "NaN", StringComparison.OrdinalIgnoreCase)) return "double.NaN";
        if (floating && text == "Infinity") return "double.PositiveInfinity";
        if (floating && text == "-Infinity") return "double.NegativeInfinity";
        if (!Number.IsMatch(text))
        {
            var expression = TryExpression(file, text, targetType);
            if (expression != null) return expression;
            error = "需要数字" + (floating ? "（Auto 表示自动大小）" : string.Empty) + "，动态值请写成 @(...) 表达式";
            return null;
        }
        var value = double.Parse(text, CultureInfo.InvariantCulture);
        switch (type)
        {
            case SpecialType.System_Single: return Format(value) + "f";
            case SpecialType.System_Double: return Format(value);
            case SpecialType.System_Decimal: return text + "m";
        }
        if (!long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
        {
            error = "需要整数";
            return null;
        }
        return text;
    }

    private string? ConvertGridLength(string text, string display, out string? error)
    {
        error = null;
        if (string.Equals(text, "Auto", StringComparison.OrdinalIgnoreCase)) return display + ".Auto";
        if (text == "*") return display + ".Star";
        if (text.EndsWith("*", StringComparison.Ordinal) && Number.IsMatch(text.Substring(0, text.Length - 1)))
            return "new " + display + "(" + Format(double.Parse(text.Substring(0, text.Length - 1), CultureInfo.InvariantCulture)) + ", " + _gridUnitType + ".Star)";
        if (Number.IsMatch(text)) return "new " + display + "(" + Format(double.Parse(text, CultureInfo.InvariantCulture)) + ")";
        error = "GridLength 需要 'Auto'、'*'、'2*' 或像素数";
        return null;
    }

    private string? ConvertNumbers(string text, int[] allowed, string pattern, string hint, out string? error)
    {
        error = null;
        var parts = text.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
        if (!allowed.Contains(parts.Length))
        {
            error = "需要 " + hint + " 形式的数字";
            return null;
        }
        var numbers = new string[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!Number.IsMatch(parts[i]))
            {
                error = "'" + parts[i] + "' 不是数字";
                return null;
            }
            numbers[i] = Format(double.Parse(parts[i], CultureInfo.InvariantCulture));
        }
        return string.Format(CultureInfo.InvariantCulture, pattern, string.Join(", ", numbers));
    }

    private string? ConvertBrush(ArzFile file, ITypeSymbol targetType, string text, out string? error)
    {
        if (_brushes != null && Identifier.IsMatch(text))
        {
            var named = _brushes.GetMembers(text).OfType<IPropertySymbol>().FirstOrDefault(property => property.IsStatic);
            if (named != null)
            {
                error = null;
                return Qualified(named); // cached by Avalonia, no allocation
            }
        }
        var color = ConvertColor(text, out _);
        if (color != null)
        {
            error = null;
            return "new " + _solidColorBrush + "(" + color + ")";
        }
        var expression = TryExpression(file, text, targetType);
        if (expression != null)
        {
            error = null;
            return expression;
        }
        error = "未知的画刷 '" + text + "'：请使用 #RRGGBB / #AARRGGBB、颜色名或 C# 表达式";
        return null;
    }

    private string? ConvertColor(string text, out string? error)
    {
        error = null;
        if (text.Length > 0 && text[0] == '#')
        {
            var hex = text.Substring(1);
            if (hex.Length == 3) hex = string.Concat(hex.SelectMany(c => new[] { c, c }).ToArray());
            if (hex.Length == 6) hex = "FF" + hex;
            if (hex.Length != 8 || !uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var argb))
            {
                error = "颜色应为 #RRGGBB 或 #AARRGGBB";
                return null;
            }
            if (_color == null) return null;
            return _color.ToDisplayString(Fq) + ".FromArgb(" + Byte(argb >> 24) + ", " + Byte(argb >> 16) + ", " + Byte(argb >> 8) + ", " + Byte(argb) + ")";
        }
        if (_colors != null && Identifier.IsMatch(text))
        {
            var named = _colors.GetMembers(text).OfType<IPropertySymbol>().FirstOrDefault(property => property.IsStatic);
            if (named != null) return _colors.ToDisplayString(Fq) + "." + named.Name;
        }
        error = "未知的颜色 '" + text + "'";
        return null;
    }

    private static string Byte(uint value) => "0x" + (value & 0xFF).ToString("X2", CultureInfo.InvariantCulture);

    private static string Format(double value) => value.ToString("R", CultureInfo.InvariantCulture);
}
