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
