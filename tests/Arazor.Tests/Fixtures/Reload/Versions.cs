using System.Runtime.CompilerServices;
using Arazor.Demo.Components;

namespace Arazor.Tests.Fixtures.Reload;

// What hot reload would say of a new version of a component, said by hand: the tests have no hot reload and use
// these types as the versions a reload would make (HotReloadTests).

public interface IStep
{
    int Step { get; set; }

    int Taps { get; set; }
}

public interface ICount
{
    int Count { get; set; }
}

[MetadataUpdateOriginalType(typeof(Kid))]
public partial class Kid2 : IStep
{
}

[MetadataUpdateOriginalType(typeof(Old))]
public partial class New : ICount
{
}

[MetadataUpdateOriginalType(typeof(Old))]
public partial class NewFewer : ICount
{
}

[MetadataUpdateOriginalType(typeof(Old))]
public partial class NewKid : ICount
{
}

[MetadataUpdateOriginalType(typeof(Sheet))]
public partial class Sheet2
{
}

[MetadataUpdateOriginalType(typeof(Ruled))]
public partial class Ruled2
{
}

[MetadataUpdateOriginalType(typeof(Card))]
public partial class Card2
{
}

[MetadataUpdateOriginalType(typeof(Old))]
public partial class NewCard : ICount
{
}

/// <summary>
/// What a file that does not parse is made into (Emitter.EmitBuild): the class of the component with the mark the
/// generator puts on it, and a view that says so.
/// </summary>
[MetadataUpdateOriginalType(typeof(Old))]
public sealed class Broken : Arazor.Runtime.ArazorComponent
{
    private const bool __arzUnparsed = true;

    protected override Avalonia.Controls.Control Build()
        => new Avalonia.Controls.TextBlock { Text = "[Arazor] The template of this component could not be parsed." };
}
