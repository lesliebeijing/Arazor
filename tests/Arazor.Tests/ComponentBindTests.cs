using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Arazor.Runtime;
using Arazor.Testing;
using Arazor.Tests.Fixtures.Bound;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// End to end: <c>@bind-Xxx</c> on a component. The value goes in through the parameter and comes back through the
/// component's callback; <c>@bind:after</c> says what runs once it was written back.
/// </summary>
public sealed class ComponentBindTests
{
    private static Window Show(Control content)
    {
        var window = new Window { Width = 400, Height = 300, Content = content };
        window.Show();
        TestUi.Settle(window);
        return window;
    }

    [AvaloniaFact]
    public void What_is_typed_in_the_component_is_written_back_and_then_what_after_says_runs()
    {
        var host = new NameBoxHost();
        var window = Show(host);
        var box = TestUi.ByName<TextBox>(host, "box");

        TestUi.Type(window, box, "abc");
        Assert.Equal("abc", host.Typed);
        Assert.Equal("abc", TestUi.ByName<TextBlock>(host, "shown").Text);
        Assert.Equal(1, host.After);

        // Given from outside: the component shows it, and nothing comes back for it.
        host.Give("x");
        TestUi.Settle(window);
        Assert.Equal("x", box.Text);
        Assert.Equal(1, host.After);

        // Typed again, after that.
        TestUi.Type(window, box, "y");
        Assert.Equal("xy", host.Typed);
        Assert.Equal(2, host.After);
    }

    [AvaloniaFact]
    public void Bind_alone_binds_the_one_parameter_that_has_a_callback()
    {
        var host = new NameBoxHost();
        var window = Show(host);
        var solo = TestUi.ByName<Arazor.Tests.Fixtures.Bound.NameBox>(host, "solo");
        var box = TestUi.ByName<TextBox>(solo, "box");

        TestUi.Type(window, box, "one");
        Assert.Equal("one", host.Other);
        Assert.Equal(1, host.After);

        host.GiveOther("two");
        TestUi.Settle(window);
        Assert.Equal("two", box.Text);
        Assert.Equal(1, host.After);
    }
}
