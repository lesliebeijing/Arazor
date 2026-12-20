using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Media;
using Avalonia.VisualTree;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;

namespace Arazor.Runtime;

/// <summary>Zero-size-neutral container used for a single dynamic child inside a panel.</summary>
public sealed class ArazorHost : Decorator
{
}

public static class ArazorRuntime
{
    /// <summary>Converts a dynamic child value into a control: Control → itself, string → TextBlock, slot factory → invoked.</summary>
    public static Control? ToControl(object? value)
    {
        switch (value)
        {
            case null: return null;
            case Control control: return control;
            case string text: return new TextBlock { Text = text };
            case Func<Control?> factory: return factory();
            default: return new TextBlock { Text = value.ToString() };
        }
    }

    /// <summary>
    /// The image of a string literal such as <c>Source="/Assets/logo.png"</c>. A leading slash is an Avalonia
    /// resource (<c>AvaloniaResource</c>) of the owner assembly, <c>avares://</c> names the assembly itself,
    /// anything else is a file on disk. Decoded images are shared: every build of the component reuses them.
    /// </summary>
    public static IImage LoadImage(string path, Assembly? owner)
    {
        var key = (owner?.GetName().Name ?? string.Empty) + "|" + path;
        lock (Images)
        {
            if (Images.TryGetValue(key, out var cached)) return cached;
        }

        var resource = path.StartsWith("/", StringComparison.Ordinal);
        if (resource)
        {
            if (owner == null) throw new ArgumentException("[Arazor] An image path starting with '/' needs the assembly that owns the resource.", nameof(owner));
            path = "avares://" + owner.GetName().Name + path;
        }

        // A resource URL names its assembly as the host; anything else (absolute or relative) is a file on disk.
        IImage image = resource || path.StartsWith("avares:", StringComparison.OrdinalIgnoreCase)
            ? new Bitmap(AssetLoader.Open(new Uri(path, UriKind.Absolute)))
            : new Bitmap(path);

        lock (Images)
        {
            Images[key] = image;
        }
        return image;
    }

    /// <summary>
    /// The binding counterpart of a literal image path. A dynamic string (a file path or avares:// URL)
    /// is decoded through the same cache as a literal Source; a Bitmap/IImage expression passes through.
    /// </summary>
    public static IImage? ToImageSource(IImage? value, Assembly? owner) => value;

    /// <summary>Loads a dynamic image path; null or whitespace clears the source.</summary>
    public static IImage? ToImageSource(string? path, Assembly? owner)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        // On Unix an absolute file path also starts with '/', which LoadImage treats as an avares resource.
        // For a dynamic path, prefer an existing file; a nonexistent /Assets/... still goes to the resource loader.
        if (Path.IsPathRooted(path) && File.Exists(path))
        {
            var key = (owner?.GetName().Name ?? string.Empty) + "|" + path;
            lock (Images)
            {
                if (Images.TryGetValue(key, out var cached)) return cached;
            }
            var image = new Bitmap(path);
            lock (Images) Images[key] = image;
            return image;
        }
        return LoadImage(path, owner);
    }

    private static readonly Dictionary<string, IImage> Images = new(StringComparer.Ordinal);

    private static readonly char[] ClassSeparators = { ' ', '\t' };

    /// <summary>
    /// The style classes of a control from a bound value: a "a b" string or any sequence of names
    /// (<c>Classes="row @(Selected ? "selected" : "")"</c>).
    /// </summary>
    public static void SetClasses(Control control, object? classes)
    {
        control.Classes.Clear();
        if (classes is string text)
        {
            foreach (var name in text.Split(ClassSeparators, StringSplitOptions.RemoveEmptyEntries)) control.Classes.Add(name);
        }
        else if (classes is System.Collections.IEnumerable names)
        {
            foreach (var name in names)
            {
                if (name != null) control.Classes.Add(name.ToString()!);
            }
        }
    }

    /// <summary>String coercion for text-typed properties (never null, no reflection).</summary>
    public static string ToText(object? value)
    {
        switch (value)
        {
            case null: return string.Empty;
            case string text: return text;
            case IFormattable formattable: return formattable.ToString(null, CultureInfo.CurrentCulture);
            default: return value.ToString() ?? string.Empty;
        }
    }

    /// <summary>
    /// What one attribute of a rule in a <c>@style</c> block sets: a setter typed by the property, so that the value
    /// has to be of the property's type for the code to compile, as an attribute's value has. An expression in a
    /// rule is thus checked when the project is built, not when the style is first shown.
    /// </summary>
    public static global::Avalonia.Styling.Setter Setter<T>(global::Avalonia.AvaloniaProperty<T> property, T value) => new(property, value);

    /// <summary>
    /// Gives a control the focus the first time it joins a window (<c>@autofocus</c>); one that is in a window
    /// already is asked for right away. Not at that moment itself: a control has no size until it is laid out and
    /// Avalonia focuses only what has a size, so the focus is asked for in the next pass of the UI thread. A
    /// control that <c>@if</c> shows is built again every time it is shown, which is what gives a dialog the focus
    /// each time it opens. One that is only taken out and put back (a row that moved) is not asked for again.
    /// </summary>
    public static void FocusWhenShown(Control control)
    {
        if (TopLevel.GetTopLevel(control) != null)
        {
            AskForFocus(control);
            return;
        }
        control.AttachedToVisualTree += Joined;
    }

    private static void Joined(object? sender, VisualTreeAttachmentEventArgs e)
    {
        var control = (Control)sender!;
        control.AttachedToVisualTree -= Joined;
        AskForFocus(control);
    }

    private static void AskForFocus(Control control)
        => Dispatcher.UIThread.Post(() => control.Focus(), DispatcherPriority.Background);

    /// <summary>
    /// What the nearest component above <paramref name="from"/> offers under <paramref name="type"/> (<c>[Provide]</c>):
    /// looked for from the one that holds it up to the window, through as many components as it takes, and out of a
    /// popup to what the popup was opened on. Null where nobody offers it — and, when <paramref name="required"/> is
    /// true, an exception that says what is missing: the view is then not built, as with any exception of a build.
    /// </summary>
    public static object? ContextOf(ArazorComponent from, Type type, bool required)
    {
        var at = Above(from);
        while (at != null)
        {
            // Out of a popup: to what it was opened on, which is asked like any other.
            if (at is Popup { PlacementTarget: { } target }) at = target;
            if (at is ArazorComponent component && component.__offers(type, out var value)) return value;
            // The window is as far as a view goes: above it is the platform's, and that leads back to it.
            if (at is TopLevel) break;
            at = Above(at);
        }
        if (!required) return null;
        throw new InvalidOperationException("No component above a " + from.GetType().Name + " offers a " + type.Name +
                                            " ([Provide]). Offer it in a component that contains this one, or make the [Context] nullable.");
    }

    /// <summary>What holds <paramref name="element"/>: logically where it has a logical parent, else visually.</summary>
    private static StyledElement? Above(StyledElement element) => element.Parent ?? (element as Visual)?.GetVisualParent() as StyledElement;

    /// <summary>
    /// The template of the rows of an items control (<c>@template</c>): a row is made when its item comes into
    /// view and released when the item leaves view or the list. The source is passed for its type only: it names
    /// the type of an item, and is not read.
    /// </summary>
    public static RowTemplate<TItem> ItemTemplate<TItem>(
        ReactiveScope owner,
        ItemsControl control,
        Func<IEnumerable<TItem>> source,
        RowTemplate<TItem>.BuildRow build)
        => RowTemplate<TItem>.Create(owner, control, source, build);

    /// <summary>
    /// The panel that gives an <c>ItemsControl</c> rows for what is in view only (a <c>ListBox</c> has one by
    /// default): <c>ItemsPanel="@ArazorRuntime.VirtualizingPanel()"</c>.
    /// </summary>
    public static ITemplate<Panel?> VirtualizingPanel() => new FuncTemplate<Panel?>(() => new VirtualizingStackPanel());
}

public static class ArazorDisposal
{
    /// <summary>Disposes a removed subtree: components, effects and slots go away with it.</summary>
    public static void DisposeTree(Control control)
    {
        switch (control)
        {
            case Panel panel:
                foreach (var child in panel.Children.ToArray()) DisposeTree(child);
                break;
            case Decorator { Child: Control child }:
                DisposeTree(child);
                break;
            case ContentControl { Content: Control content }:
                DisposeTree(content);
                break;
        }

        (control as IDisposable)?.Dispose();
    }
}

/// <summary>
/// Adapt event handlers to any <c>EventHandler&lt;T&gt;</c>-shaped event at compile time.
/// Overload resolution picks the shape; no reflection, no dynamic code.
/// </summary>
public static class ArazorHandlers
{
    public static void Invoke<TArgs>(object? sender, TArgs args, Action handler) => handler();
    public static void Invoke<TArgs>(object? sender, TArgs args, Action<TArgs> handler) => handler(args);
    public static void Invoke<TSender, TArgs>(TSender sender, TArgs args, Action<TSender, TArgs> handler) => handler(sender, args);

    public static void Invoke<TArgs>(object? sender, TArgs args, Func<Task> handler) => Observe(handler());
    public static void Invoke<TArgs>(object? sender, TArgs args, Func<TArgs, Task> handler) => Observe(handler(args));
    public static void Invoke<TSender, TArgs>(TSender sender, TArgs args, Func<TSender, TArgs, Task> handler) => Observe(handler(sender, args));

    /// <summary>Explicit shapes let overload resolution pick the right one for a lambda: a statement lambda returning nothing is an Action, an <c>async</c> lambda is a Func&lt;Task&gt;.</summary>
    public static void Lambda<TArgs>(object? sender, TArgs args, Action handler) => handler();
    public static void Lambda<TArgs>(object? sender, TArgs args, Action<TArgs> handler) => handler(args);
    public static void Lambda<TSender, TArgs>(TSender sender, TArgs args, Action<TSender, TArgs> handler) => handler(sender, args);
    public static void Lambda<TArgs>(object? sender, TArgs args, Func<Task> handler) => Observe(handler());
    public static void Lambda<TArgs>(object? sender, TArgs args, Func<TArgs, Task> handler) => Observe(handler(args));
    public static void Lambda<TSender, TArgs>(TSender sender, TArgs args, Func<TSender, TArgs, Task> handler) => Observe(handler(sender, args));

    /// <summary>What a handler that awaits throws goes to <see cref="Rx.OnError"/>, as a synchronous handler's exception would; rethrown where nobody takes it.</summary>
    internal static async void Observe(Task task)
    {
        try
        {
            await task;
        }
        catch (Exception ex)
        {
            if (Rx.OnError is { } handler) handler(ex);
            else throw;
        }
    }
}

/// <summary>XAML-style literal conversion for a small set of well-known property names (no reflection).</summary>
public static class Literals
{
    private static readonly Dictionary<string, string> NamedColors = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Transparent"] = "#00FFFFFF",
        ["Black"] = "#FF000000", ["White"] = "#FFFFFFFF", ["Gray"] = "#FF808080", ["Grey"] = "#FF808080",
        ["Red"] = "#FFFF0000", ["Green"] = "#FF008000", ["Blue"] = "#FF0000FF", ["Yellow"] = "#FFFFFF00",
        ["Orange"] = "#FFFFA500", ["Purple"] = "#FF800080", ["Cyan"] = "#FF00FFFF", ["Aqua"] = "#FF00FFFF",
        ["Magenta"] = "#FFFF00FF", ["Pink"] = "#FFFFC0CB", ["Brown"] = "#FFA52A2A", ["Teal"] = "#FF008080",
        ["Navy"] = "#FF000080", ["Gold"] = "#FFFFD700", ["Silver"] = "#FFC0C0C0", ["Lime"] = "#FF00FF00",
        ["Olive"] = "#FF808000", ["Maroon"] = "#FF800000", ["Crimson"] = "#FFDC143C", ["Tomato"] = "#FFFF6347",
        ["Coral"] = "#FFFF7F50", ["Salmon"] = "#FFFA8072", ["Chocolate"] = "#FFD2691E", ["Indigo"] = "#FF4B0082",
        ["Violet"] = "#FFEE82EE", ["Lavender"] = "#FFE6E6FA", ["SkyBlue"] = "#FF87CEEB", ["SteelBlue"] = "#FF4682B4",
        ["DodgerBlue"] = "#FF1E90FF", ["RoyalBlue"] = "#FF4169E1", ["LightGray"] = "#FFD3D3D3", ["LightGrey"] = "#FFD3D3D3",
        ["DarkGray"] = "#FFA9A9A9", ["DarkGrey"] = "#FFA9A9A9", ["WhiteSmoke"] = "#FFF5F5F5", ["Gainsboro"] = "#FFDCDCDC",
    };

    public static Thickness Thickness(string value)
    {
        var parts = value.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
        switch (parts.Length)
        {
            case 1: return new Thickness(Number(parts[0]));
            case 2: return new Thickness(Number(parts[0]), Number(parts[1]));
            case 4: return new Thickness(Number(parts[0]), Number(parts[1]), Number(parts[2]), Number(parts[3]));
            default: throw new FormatException($"[Arazor] Invalid Thickness literal '{value}'. Use '16', '16,8' or '1,2,3,4'.");
        }
    }

    public static CornerRadius CornerRadius(string value)
    {
        var parts = value.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
        switch (parts.Length)
        {
            case 1: return new CornerRadius(Number(parts[0]));
            case 2: return new CornerRadius(Number(parts[0]), Number(parts[1]));
            case 4: return new CornerRadius(Number(parts[0]), Number(parts[1]), Number(parts[2]), Number(parts[3]));
            default: throw new FormatException($"[Arazor] Invalid CornerRadius literal '{value}'.");
        }
    }

    public static IBrush Brush(string value)
    {
        var text = value.Trim();
        if (text.Length > 0 && text[0] != '#')
        {
            if (!NamedColors.TryGetValue(text, out var hex))
                throw new FormatException($"[Arazor] Unknown color name '{text}'. Use a #RRGGBB / #AARRGGBB literal.");
            text = hex;
        }
        return new SolidColorBrush(Color.Parse(text));
    }

    private static double Number(string text) => double.Parse(text, CultureInfo.InvariantCulture);
}
