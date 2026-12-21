using System;

namespace Arazor;

/// <summary>
/// Marks an instance field (<c>private string _name = "";</c>) or auto-property as reactive state.
/// The member keeps its name: reading it inside an effect, a [Derived] value or a [Effect] method registers a
/// dependency, writing it re-runs exactly those. The generator backs it with a hidden <c>Signal&lt;T&gt;</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
public sealed class StateAttribute : Attribute
{
}

/// <summary>
/// Marks a settable auto-property as a component parameter: the parent assigns it from markup
/// (<c>&lt;Counter Title="…" Step="@n" /&gt;</c>) and it is reactive on both sides.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class ParamAttribute : Attribute
{
}

/// <summary>Marks a read-only property as a lazily cached, dependency-tracked value (recomputed only when a signal it read changed).</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class DerivedAttribute : Attribute
{
}

/// <summary>
/// Marks a method as a side effect: it runs once when the component mounts and again whenever a signal it read
/// during the last run changes. Equivalent of <c>$effect()</c> in Jazor. The method takes nothing, or one
/// <c>CancellationToken</c> (cancelled when the effect has to run again and when the component is released), and
/// returns nothing, an <c>IDisposable</c> (let go before the next run and when the component is released), or a
/// <c>Task</c> / <c>ValueTask</c> for a body that awaits.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class EffectAttribute : Attribute
{
}

/// <summary>
/// Marks an instance field or auto-property of a component as what it offers to everything inside it: a store, a
/// service, the selection of the page. A component anywhere below takes it with <see cref="ContextAttribute"/>, with
/// nothing passed from one component to the next by hand. Written with <c>[State]</c> or <c>[Param]</c> on the same
/// member, it is that state that is handed down as it changes.
/// </summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
public sealed class ProvideAttribute : Attribute
{
}

/// <summary>
/// Marks an instance field or auto-property of a component as taken from the nearest component above it that offers
/// it (<see cref="ProvideAttribute"/>). The type is what is asked for: written nullable, the member stays null where
/// nobody offers it; otherwise a component that offers it has to be there, or the view cannot be built.
/// </summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
public sealed class ContextAttribute : Attribute
{
}

/// <summary>
/// Marks a method of a component that takes nothing as what runs when a key is pressed anywhere in the window the
/// component is shown in: <c>[Shortcut("Ctrl+S")] void Save() { ... }</c>. The gesture is a key with its modifiers
/// (<c>"Ctrl+Shift+K"</c>, <c>"Alt+F4"</c>, <c>"Delete"</c>); it may return a <c>Task</c>. A method may carry several,
/// one key for each platform: <c>[Shortcut("Ctrl+Z")] [Shortcut("Meta+Z")]</c>. Of two components that ask for the
/// same gesture, the one the focused control lies in runs. A key the platform binds to what is done with the text of a
/// text box (undo, redo, cut, copy, paste, select all, move to the start or the end) yields to the text box that has
/// the focus, as a key with no modifier does.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class ShortcutAttribute(string gesture) : Attribute
{
    /// <summary>The gesture as it was written.</summary>
    public string Gesture { get; } = gesture;
}
