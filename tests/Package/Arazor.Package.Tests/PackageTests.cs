using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Xunit;

namespace Arazor.Package.Tests;

/// <summary>
/// The package the way projects get it, which is what pack/nuget.sh runs before anything is published: a version
/// that goes to nuget.org cannot be taken back. This project has no project reference, no analyzer item and no
/// line for additional files, and it does not reference Arazor at all: it gets the package through the library
/// that is packed before it. The .arazor files in here are compiled by the generator of the package on its own.
/// </summary>
public sealed class PackageTests
{
    private static IEnumerable<ILogical> Descendants(ILogical root)
    {
        foreach (var child in root.LogicalChildren)
        {
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    private static T Find<T>(Control root, Func<T, bool>? predicate = null) where T : Control
        => Descendants(root).OfType<T>().First(control => predicate == null || predicate(control));

    private static string[] Texts(Control root) => Descendants(root).OfType<TextBlock>().Select(text => text.Text ?? "").ToArray();

    private static void Settle(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
    }

    private static Window Show(Control content)
    {
        var window = new Window { Width = 480, Height = 480, Content = content };
        window.Show();
        Settle(window);
        return window;
    }

    private static void Click(Window window, Control control)
    {
        Settle(window);
        var center = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window);
        Assert.True(center.HasValue, "the control must be laid out before it can be clicked");
        window.MouseDown(center.Value, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(center.Value, MouseButton.Left, RawInputModifiers.None);
        Settle(window);
    }

    [AvaloniaFact]
    public void An_arazor_file_of_this_project_is_compiled_by_the_package_alone()
    {
        // The class is Counter, in the namespace of this project and the folder of the file: the generator of the
        // package made it, and learned that namespace from the package's own wiring.
        var counter = new Components.Counter();
        var window = Show(counter);

        Assert.Contains("Count: 0", Texts(counter));
        Assert.DoesNotContain(Texts(counter), text => text.Contains("more than two"));

        var plus = Find<Button>(counter, button => Equals(button.Content, "+1"));
        for (var i = 0; i < 3; i++) Click(window, plus);

        Assert.Equal(3, counter.Count);
        Assert.Contains("Count: 3", Texts(counter));
        Assert.Contains("more than two", Texts(counter));
        window.Close();
    }

    [AvaloniaFact]
    public void Parameters_a_slot_a_callback_and_binding_work_on_the_runtime_of_the_package()
    {
        var sent = new List<string>();
        var greeting = new Views.Greeting
        {
            Who = "NuGet",
            OnSend = sent.Add,
            ChildContent = () => new TextBlock { Text = "from the page, through the slot" },
        };
        var window = Show(greeting);

        Assert.Contains("Hello, NuGet", Texts(greeting));
        Assert.Contains("from the page, through the slot", Texts(greeting));

        // Enter right behind the input, with nothing run in between: the state has to be in step by then.
        var box = Find<TextBox>(greeting);
        box.Focus();
        window.KeyTextInput("hello");
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Settle(window);

        Assert.Equal(new[] { "hello" }, sent);
        Assert.Equal(string.Empty, box.Text);
        window.Close();
    }

    [AvaloniaFact]
    public void Arazor_reaches_a_project_through_another_package()
    {
        // Arazor.Package.Widgets references Arazor; this project references only that library.
        var clock = new global::Arazor.Package.Widgets.Clock { Label = "seconds" };
        var window = Show(clock);

        Assert.Contains("seconds", Texts(clock));
        Assert.Contains("0", Texts(clock));
        var tick = Find<Button>(clock, button => Equals(button.Content, "Tick"));
        Click(window, tick);
        Click(window, tick);
        Assert.Equal(2, clock.Ticks);
        Assert.Contains("2", Texts(clock));
        window.Close();
    }

    [Fact]
    public void What_ran_is_the_package_not_the_projects_of_the_repository()
    {
        // The dependency manifest of this test run lists both assemblies under the id of their package, at the place
        // they have in it; a project reference would be listed with the version 1.0.0 of a project that has none.
        // That the generator came from the package too is what the other tests say: without it, this file would
        // not compile.
        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Arazor.Package.Tests.deps.json")));
        var entries = manifest.RootElement.GetProperty("targets").EnumerateObject().First().Value;

        foreach (var (id, assembly) in new[] { ("Arazor", "Arazor.Runtime"), ("Arazor.Package.Widgets", "Arazor.Package.Widgets") })
        {
            var entry = Assert.Single(entries.EnumerateObject(), property => property.Name.Split('/')[0] == id);
            Assert.NotEqual("1.0.0", entry.Name.Split('/')[1]);
            Assert.True(entry.Value.GetProperty("runtime").TryGetProperty($"lib/net10.0/{assembly}.dll", out _), entry.Name);
        }
        Assert.False(entries.TryGetProperty("Arazor.Runtime/1.0.0", out _));
    }
}
