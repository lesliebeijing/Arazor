using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Arazor.Generator;
using Microsoft.CodeAnalysis;

namespace Arazor.LanguageServer;

/// <summary>What a symbol of the user's project or of Avalonia looks like in documentation, and what its own documentation says.</summary>
internal static class SymbolText
{
    private static readonly SymbolDisplayFormat Qualified = new(typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters);
    private static readonly SymbolDisplayFormat Minimal = SymbolDisplayFormat.MinimallyQualifiedFormat;
    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.Compiled);

    /// <summary>"class Avalonia.Controls.ListBox : SelectingItemsControl", "enum Avalonia.Layout.HorizontalAlignment", "class App.Picker&lt;TItem&gt; : ArazorComponent".</summary>
    public static string TypeLine(INamedTypeSymbol type)
    {
        var keyword = type.TypeKind switch
        {
            TypeKind.Interface => "interface",
            TypeKind.Struct => "struct",
            TypeKind.Enum => "enum",
            TypeKind.Delegate => "delegate",
            _ => "class",
        };
        var bases = new List<string>();
        if (type.TypeKind == TypeKind.Interface) bases.AddRange(type.Interfaces.Select(built => built.ToDisplayString(Minimal)));
        else if (type.BaseType is { SpecialType: SpecialType.None } baseType) bases.Add(baseType.ToDisplayString(Minimal));
        return keyword + " " + type.ToDisplayString(Qualified) + (bases.Count == 0 ? string.Empty : " : " + string.Join(", ", bases));
    }

    /// <summary>"double Height { get; set; }", "IBrush? Foreground { get; set; }", "static void Grid.SetRow(Control element, int value)".</summary>
    public static string PropertyLine(ArzMember member)
    {
        var type = member.Type.ToDisplayString(Minimal);
        if (member.AttachedSetter is { } setter)
        {
            // Attached: a static method that assigns the property for another control.
            return "static " + setter.ReturnType.ToDisplayString(Minimal) + " " + setter.ContainingType.ToDisplayString(Minimal) + "." + setter.Name +
                   "(" + string.Join(", ", setter.Parameters.Select(parameter => parameter.Type.ToDisplayString(Minimal) + " " + parameter.Name)) + ")";
        }
        var accessors = string.Empty;
        if (member.Symbol is { } property)
        {
            var set = property.SetMethod == null ? string.Empty : property.SetMethod.IsInitOnly ? "init; " : "set; ";
            accessors = " { " + (property.GetMethod == null ? string.Empty : "get; ") + set + "}";
        }
        return type + " " + member.Name + accessors;
    }

    /// <summary>"event EventHandler<RoutedEventArgs> Click".</summary>
    public static string EventLine(IEventSymbol handler) => "event " + handler.Type.ToDisplayString(Minimal) + " " + handler.Name;

    /// <summary>The documentation of a symbol, as a paragraph under the signature.</summary>
    public static void Describe(ISymbol? symbol, StringBuilder markdown)
    {
        var summary = Summary(symbol);
        if (summary.Length > 0) markdown.AppendLine().AppendLine(summary);
    }

    /// <summary>A signature in a block of code, with the documentation of the symbol under it when it has any.</summary>
    public static string Documentation(string signature, ISymbol? symbol)
    {
        // Line feeds, whatever the platform: this goes to an editor, not to a file.
        var text = "```csharp\n" + signature + "\n```";
        var summary = Summary(symbol);
        return summary.Length == 0 ? text : text + "\n\n" + summary;
    }

    /// <summary>The text of the summary of a symbol's documentation on one line, or nothing when it has none.</summary>
    public static string Summary(ISymbol? symbol)
    {
        if (symbol == null) return string.Empty;
        string? xml;
        try
        {
            xml = symbol.GetDocumentationCommentXml();
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            return string.Empty;
        }
        if (string.IsNullOrWhiteSpace(xml)) return string.Empty;
        try
        {
            // Of what is in an assembly the compiler gives what is in the member; of what is in a file, the member around it.
            var documentation = XElement.Parse("<doc>" + xml + "</doc>");
            var summary = documentation.Element("summary") ?? documentation.Element("member")?.Element("summary");
            var text = OnOneLine(summary);
            return text == null ? string.Empty : Escape(text);
        }
        catch (XmlException)
        {
            // Documentation that is not XML is not shown.
            return string.Empty;
        }
    }

    /// <summary>What an element of a documentation says, on one line, or null where it is not there or says nothing.</summary>
    internal static string? OnOneLine(XElement? element)
    {
        var text = Whitespace.Replace(string.Concat(element?.Nodes().Select(Plain) ?? []).Trim(), " ");
        return text.Length == 0 ? null : text;
    }

    private static string Plain(XNode node) => node switch
    {
        XText text => text.Value,
        XElement { Name.LocalName: "see" or "seealso" } reference => ShortName((string?)reference.Attribute("cref") ?? string.Empty),
        XElement { Name.LocalName: "paramref" or "typeparamref" } parameter => (string?)parameter.Attribute("name") ?? string.Empty,
        XElement { Name.LocalName: "c" or "code" } code => "`" + code.Value + "`",
        XElement { Name.LocalName: "para" or "list" } => " ",
        XElement element => string.Concat(element.Nodes().Select(Plain)),
        _ => string.Empty,
    };

    /// <summary>"P:Avalonia.Controls.ListBox.ItemsSource" becomes "ListBox.ItemsSource".</summary>
    private static string ShortName(string cref)
    {
        var start = cref.Length > 2 && cref[1] == ':' ? 2 : 0;
        var end = cref.IndexOf('(');
        var name = (end < 0 ? cref : cref.Substring(0, end)).Substring(start);
        var dot = name.LastIndexOf('.');
        return dot < 0 ? name : name.Substring(dot + 1);
    }

    /// <summary>Angle brackets would be taken for HTML by the editor's markdown.</summary>
    internal static string Escape(string text) => text.Replace("<", "\\<", StringComparison.Ordinal).Replace(">", "\\>", StringComparison.Ordinal);
}

/// <summary>The directives the parser does not keep as attributes of their own, in the words of the README.</summary>
internal static class Directive
{
    public static readonly Dictionary<string, string> Help = new(StringComparer.Ordinal)
    {
        ["@key"] = "行的键，写在 `@foreach` 循环体的根元素上，或者 `@template` 行的根元素上（`@key=\"item.Id\"`）。集合变化时按它复用已有的行：没变的行不重建。行模板上带键的行滚出可视区后再滚回来还是原来那个控件。",
        ["@bind:event"] = "双向绑定监听的事件，和 `@bind-属性` 写在同一个元素上。不写的话优先用 `属性名Changed` 事件，没有就监听属性的变更。",
        ["@bind:after"] = "绑定把值写回目标之后要运行的：一个方法的名字，或几条语句。和 `@bind-属性` 写在同一个元素上。",
        ["@bind:format"] = "绑定跨过文本时的格式：`@bind:format=\"N0\"` 写数字，`yyyy-MM-dd` 写日期，`ToString` 和 `TryParseExact` 用的就是它。一边是 string、另一边是数字、日期时间、Guid、char 或枚举时用（bool 和枚举没有格式）；和 `@bind-属性` 写在同一个元素上。",
        ["@bind:converter"] = "绑定的转换器：写一个类名，类里有静态的 `Convert`（目标的值 → 控件要的值）和 `ConvertBack`（控件交回的值 → 目标的值）。读不了的文本让 `ConvertBack` 抛 `FormatException`，那一处就不写回；和 `@bind-属性` 写在同一个元素上，不能和 `@bind:format` 一起写。",
        ["@slot"] = "给子内容指明放进组件的哪个参数。组件里要有同名的插槽属性（`public Func<Control>? 名字 { get; set; }`）或模板参数（`Template<T>`）。",
        ["@content"] = "子内容放进哪，不用 Avalonia 的 `[Content]` 推断时写它：`Children` / `Items` / `Child` / `Content` / `Text`。",
        ["@template"] = "行模板：写在带 `ItemsSource=\"@…\"` 的 `ItemsControl` 类控件上，子元素是一行的样子，只为可视区里的行创建控件；值也可以是本视图一个 `Template<T>` 参数的名字，行用它来建。写在组件的子元素上，它是给组件的模板参数的内容。",
        ["@autofocus"] = "控件第一次进入窗口时获得焦点。不带值。",
        ["@ref"] = "把控件实例交给 `@code` 里的字段（`@ref=\"List\"`），相当于 XAML 的 `x:Name`。",
        ["@style"] = "样式规则，写在文件顶层：`@style { <Button Classes=\"primary\" Background=\"#2563EB\" /> }`。标签是选中的类型，`Classes` 是它要带的类名（`:pointerover` 这样的伪类写在里面），其它属性是要设置的值；嵌套的规则选的是外层规则里面的控件。没有标记、只有 `@style` 的文件是样式表，`Styles.Add(new 文件名())` 加到应用或窗口上。",
        ["@theme"] = "设计变量，写在样式表文件顶层：`@theme { Accent: #2563EB; }`。一行一个 `名字: 值`，`@dark { … }` 里是暗色主题下的值；在视图或 `@style` 规则里用 `var(名字)` 读取。",
        ["@dark"] = "`@theme` 里的暗色主题：`@dark { Accent: #60A5FA; }`，没有写的变量沿用外层亮色值。",
    };

    /// <summary><c>@template</c> on a child of a component: the content is what a template parameter of the component shows each thing with.</summary>
    public const string TemplateInSlot = "给组件的模板参数的内容：组件的参数是 `Template<T>`（`[Param] public Template<行数据的类型>? Row { get; set; }`），组件里用 `@Row(item)` 显示每一行。值是行数据的名字，在这段内容里用它；和 `@slot=\"参数名\"` 一起写，默认插槽（`ChildContent`）可以不写。";

    /// <summary>The same words where they are written on a rule of a <c>@style</c> block, and mean what a rule's can.</summary>
    public static readonly Dictionary<string, string> HelpInRule = new(StringComparer.Ordinal)
    {
        ["@child"] = "写在规则上，不带值：嵌套在它里面的规则选的是**直接**放在它选中的控件里的控件（否则选的是里面任意一层的）。",
        ["@template"] = "写在规则上，不带值：嵌套在它里面的规则选的是它选中的控件的**模板里**的控件，例如 `<Button @template><Border Name=\"PART_ContentPresenter\" CornerRadius=\"6\" /></Button>`。",
        ["@when"] = "按属性的值选择控件：写成 `@when=\"IsEnabled=false\"`，属性和值像这条规则设的值一样在编译期读。`|` 分隔的几支是或，`!` 放在前面取反，同一条规则写多个 `@when` 是并且（优先于或）。",
    };
}
