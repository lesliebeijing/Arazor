using System;
using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace Arazor.Generator;

/// <summary>
/// What a tag stands for: the UI framework a .arazor file is written for, as the binder and the emitter see it.
/// Every type of it they look for and every table of their syntactic fallbacks is named here, and nowhere else.
/// The lexer, the parser and the model know none of it: to them markup is markup and C# is C#, whatever a tag
/// resolves to. (Arazor's own types the binder needs, <c>ArazorComponent</c> and <c>ArazorHost</c>, are not the
/// target's and stay with the binder.)
/// </summary>
internal static class ArzTarget
{
    /// <summary>What every type below is declared under: what tells the framework's own types from any other's.</summary>
    public const string RootNamespace = "Avalonia";

    // --- types looked up by name in the compilation ---

    /// <summary>What a tag can be. Below it a <c>[Content]</c> property is looked for that says where children go.</summary>
    public const string Control = "Avalonia.Controls.Control";

    /// <summary>A control the user types in (a <c>TextBox</c>): a binding across text keeps what was typed while it has the focus.</summary>
    public const string InputElement = "Avalonia.Input.InputElement";

    /// <summary>Whose <c>Children</c> makes a tag a panel; generated code casts to it to add controls there.</summary>
    public const string Panel = "Avalonia.Controls.Panel";

    /// <summary>The bases a <c>Child</c> is looked for below, and what generated code casts to to set it.</summary>
    public const string Decorator = "Avalonia.Controls.Decorator";

    /// <summary>The bases a <c>Content</c> is looked for below, and what generated code casts to to set it.</summary>
    public const string ContentControl = "Avalonia.Controls.ContentControl";

    /// <summary>A control of this type or derived from it is what a reader presses: its content has to give it a name.</summary>
    public const string Button = "Avalonia.Controls.Button";

    /// <summary>Whether a type is <see cref="Button"/> or a subclass of it (CheckBox, RadioButton, a library button).</summary>
    public static bool IsButton(INamedTypeSymbol type)
    {
        for (INamedTypeSymbol? it = type; it != null; it = it.BaseType)
            if (it.Name == "Button" && it.ContainingNamespace?.ToDisplayString() == RootNamespace + ".Controls") return true;
        return false;
    }

    /// <summary>What raw text becomes: one with the text as its <c>Text</c>.</summary>
    public const string TextBlock = "Avalonia.Controls.TextBlock";

    /// <summary>What a stretch of text inside inline content becomes.</summary>
    public const string Run = "Avalonia.Controls.Documents.Run";

    /// <summary>What an inline element is: its children are inline objects, not controls.</summary>
    public const string Inline = "Avalonia.Controls.Documents.Inline";

    /// <summary>The type of the <c>Classes</c> collection: class names are appended to it, never assigned.</summary>
    public const string Classes = "Avalonia.Controls.Classes";

    /// <summary>What <c>ColumnDefinitions="*,Auto"</c> is a list of, and what its unit is named by.</summary>
    public const string GridLength = "Avalonia.Controls.GridLength";
    public const string GridUnitType = "Avalonia.Controls.GridUnitType";

    /// <summary>The attribute that names the property the children of a control go to.</summary>
    public const string ContentAttribute = "Avalonia.Metadata.ContentAttribute";

    // --- styles: what a rule of a @style block is made into ---

    /// <summary>What a rule is made into: a selector, and the properties it sets.</summary>
    public const string Style = "Avalonia.Styling.Style";

    /// <summary>What the selectors are made with. Called by static name: the generated code has no usings, and these are extension methods.</summary>
    public const string Selectors = "Avalonia.Styling.Selectors";

    /// <summary>
    /// The attributes of a rule that say what it selects rather than what it sets: the classes its control is to
    /// have (a "<c>:name</c>" among them a pseudo-class), and its name.
    /// </summary>
    public const string ClassesAttribute = "Classes";
    public const string NameAttribute = "Name";

    /// <summary>
    /// The flags of a rule that say where the rules nested in it find their controls: right in what it selects, or
    /// in the template of what it selects.
    /// </summary>
    public const string ChildAttribute = "child";
    public const string TemplateAttribute = "template";

    // --- the menu of a right click ---

    /// <summary>
    /// What a <c>&lt;ContextMenu&gt;</c> child of an element is: not its content but its right-click menu, set on the
    /// property of that name of the parent. Matched by type (a subclass of it is one too), by name where there are no types.
    /// </summary>
    public const string ContextMenu = "Avalonia.Controls.ContextMenu";

    /// <summary>The property of a control that holds its right-click menu.</summary>
    public const string ContextMenuAttribute = "ContextMenu";

    // --- shortcuts: what a [Shortcut("Ctrl+S")] of @code is made into ---

    /// <summary>What the gesture of a <c>[Shortcut]</c> is made into: a key with its modifiers, matched against what was pressed. Made at compile time, read by nothing at run time.</summary>
    public const string KeyGesture = "Avalonia.Input.KeyGesture";
    public const string Key = "Avalonia.Input.Key";
    public const string KeyModifiers = "Avalonia.Input.KeyModifiers";

    // --- types the literal conversions are written for ---

    /// <summary>What a literal such as <c>"Red"</c> or <c>"#FF0000"</c> becomes a <see cref="SolidColorBrush"/> of.</summary>
    public const string Brush = "Avalonia.Media.IBrush";
    public const string Brushes = "Avalonia.Media.Brushes";
    public const string SolidColorBrush = "Avalonia.Media.SolidColorBrush";
    public const string Color = "Avalonia.Media.Color";
    public const string Colors = "Avalonia.Media.Colors";

    /// <summary>What <c>"rotate(90deg)"</c> is read by, the way XAML's converters do.</summary>
    public const string Transform = "Avalonia.Media.ITransform";
    public const string TransformOperations = "Avalonia.Media.Transformation.TransformOperations";

    /// <summary>What an image path literal is loaded as.</summary>
    public const string Image = "Avalonia.Media.IImage";

    /// <summary>Types with a literal form of numbers, told by their display name.</summary>
    public const string Thickness = "Avalonia.Thickness";
    public const string CornerRadius = "Avalonia.CornerRadius";
    public const string Point = "Avalonia.Point";
    public const string Size = "Avalonia.Size";
    public const string Rect = "Avalonia.Rect";

    // --- generated code ---

    /// <summary>
    /// The name of one of the types above as generated code writes it: always in full, so that what the file's own
    /// <c>using</c> directives bring cannot change what the generated code means.
    /// </summary>
    public static string Global(string type) => "global::" + type;

    /// <summary>
    /// The namespaces in scope for the C# of every template, in the order they are written; those of a file's
    /// <c>@using</c> directives come after them. What a tag name can be is looked up among them.
    /// </summary>
    public static readonly string[] Usings =
    {
        "System", "Avalonia", "Avalonia.Controls", "Avalonia.Controls.Primitives", "Avalonia.Layout", "Avalonia.Media",
        "Avalonia.Input", "Avalonia.Interactivity", "Arazor", "Arazor.Runtime",
    };

    // --- syntactic fallbacks, used only when the semantic model has no answer (tag type unresolved, or Arazor / Avalonia not referenced) ---

    /// <summary>Where the children of a well-known control go, by tag name.</summary>
    public static readonly Dictionary<string, ArzKind> ContentTable = new Dictionary<string, ArzKind>(StringComparer.Ordinal)
    {
        { "Panel", ArzKind.Children }, { "StackPanel", ArzKind.Children }, { "Grid", ArzKind.Children }, { "DockPanel", ArzKind.Children },
        { "WrapPanel", ArzKind.Children }, { "Canvas", ArzKind.Children }, { "UniformGrid", ArzKind.Children }, { "RelativePanel", ArzKind.Children },
        { "VirtualizingStackPanel", ArzKind.Children }, { "ReversibleStackPanel", ArzKind.Children }, { "SimpleGrid", ArzKind.Children },
        { "Border", ArzKind.Child }, { "Viewbox", ArzKind.Child }, { "Decorator", ArzKind.Child }, { "LayoutTransformControl", ArzKind.Child },
        { "VisualLayerManager", ArzKind.Child }, { "InsetClip", ArzKind.Child },
        { "TextBlock", ArzKind.Text }, { "SelectableTextBlock", ArzKind.Text }, { "Run", ArzKind.Text },
        { "ItemsControl", ArzKind.Items }, { "ListBox", ArzKind.Items }, { "ComboBox", ArzKind.Items }, { "Menu", ArzKind.Items },
        { "TreeView", ArzKind.Items }, { "TabControl", ArzKind.Items }, { "MenuItem", ArzKind.Items }, { "TabItem", ArzKind.Items },
        { "ContentControl", ArzKind.Content }, { "Button", ArzKind.Content }, { "RepeatButton", ArzKind.Content }, { "ToggleButton", ArzKind.Content },
        { "CheckBox", ArzKind.Content }, { "RadioButton", ArzKind.Content }, { "HyperlinkButton", ArzKind.Content }, { "DropDownButton", ArzKind.Content },
        { "SplitButton", ArzKind.Content }, { "ToggleSplitButton", ArzKind.Content }, { "UserControl", ArzKind.Content }, { "ScrollViewer", ArzKind.Content },
        { "Expander", ArzKind.Content }, { "GroupBox", ArzKind.Content }, { "HeaderedContentControl", ArzKind.Content }, { "SplitView", ArzKind.Content },
        { "TransitioningContentControl", ArzKind.Content }, { "ContentPresenter", ArzKind.Content }, { "Label", ArzKind.Content },
    };

    /// <summary>Property that <c>@bind</c> (without a name) binds for the given tag.</summary>
    private static readonly Dictionary<string, string> DefaultBindProperty = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        { "TextBox", "Text" }, { "PasswordBox", "Password" }, { "CheckBox", "IsChecked" }, { "RadioButton", "IsChecked" },
        { "ToggleButton", "IsChecked" }, { "Switch", "IsChecked" }, { "Slider", "Value" }, { "NumericUpDown", "Value" },
        { "ListBox", "SelectedIndex" }, { "ComboBox", "SelectedIndex" }, { "TabControl", "SelectedIndex" },
        { "DatePicker", "SelectedDate" }, { "TimePicker", "SelectedTime" },
    };

    /// <summary>
    /// Properties whose "XxxChanged" event is not raised with the change but posted for a later pass of the UI
    /// thread, as Avalonia does with <c>TextBox.TextChanged</c>. A state bound through such an event is a pass
    /// behind what the control shows (Enter pressed right after typing reads the text without its last character),
    /// so these are bound to the property itself. Keyed by the static <c>XxxProperty</c> field.
    /// </summary>
    public static readonly HashSet<string> ChangedEventsPostedForLater = new(StringComparer.Ordinal)
    {
        "global::Avalonia.Controls.TextBox.TextProperty",
    };

    /// <summary>Enum-typed properties whose bare member names (Horizontal, Bold, …) get qualified when the property type is unknown.</summary>
    public static readonly Dictionary<string, string> EnumProperties = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        { "Orientation", "global::Avalonia.Layout.Orientation" },
        { "HorizontalAlignment", "global::Avalonia.Layout.HorizontalAlignment" },
        { "VerticalAlignment", "global::Avalonia.Layout.VerticalAlignment" },
        { "HorizontalContentAlignment", "global::Avalonia.Layout.HorizontalAlignment" },
        { "VerticalContentAlignment", "global::Avalonia.Layout.VerticalAlignment" },
        { "FontWeight", "global::Avalonia.Media.FontWeight" },
        { "TextWrapping", "global::Avalonia.Media.TextWrapping" },
    };

    /// <summary>Property that <c>@bind</c> without a name binds on a control, when the table knows the control.</summary>
    public static string? DefaultBindPropertyOf(string tag)
        => DefaultBindProperty.TryGetValue(tag, out var property) ? property : null;
}
