using Arazor.Runtime;

namespace Arazor.Tests.Fixtures;

/// <summary>
/// A base class for components, written by hand (what <c>@inherits</c> names in Inherited.arazor): what it has is the
/// component's, in the markup and in the code alike. Its state is a signal of its own: <c>[State]</c> is read from a
/// .arazor file only, never from a class written in C#.
/// </summary>
public abstract class TitledPage : ArazorComponent
{
    public readonly Signal<string> Title = new("from the base", "TitledPage.Title");

    public virtual string Greeting() => "from the base";
}

/// <summary>An interface a component made from a .arazor file says it has with <c>@implements</c>.</summary>
public interface ILabeled
{
    string Label { get; }
}
