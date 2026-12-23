using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Arazor.Demo.Components;
using Arazor.Runtime;
using Arazor.Tests.Fixtures.Reload;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// What hot reload makes of live components. There is no hot reload here: the types the fixtures declare to be new
/// versions of others stand in for the ones a reload would make (<c>Fixtures/Reload/Versions.cs</c>), and what the
/// runtime hands over is handed over by hand (HotReload.Apply).
/// </summary>
public sealed class HotReloadTests : IDisposable
{
    /// <summary>A component no generator made: what a hand-written one is, which hot reload patches in place.</summary>
    internal sealed class Patched : ArazorComponent
    {
        public static string Word = "before";

        private readonly Signal<int> _hits = new(0);

        public int Hits => _hits.Value;

        protected override Control Build()
        {
            var text = new TextBlock();
            Scope.Effect(() => text.Text = Word + " " + Hits);
            var button = new Button { Content = "+" };
            button.Click += (_, _) => _hits.Value++;
            var panel = new StackPanel();
            panel.Children.Add(text);
            panel.Children.Add(button);
            panel.Children.Add(new Kid { Step = 5 });
            return panel;
        }
    }

    /// <summary>
    /// A component with type parameters written by hand, as the generator makes them for hot reload: never a new type, patched
    /// in place whatever it is given.
    /// </summary>
    /// <summary>What <see cref="Typed{T}"/> shows, read by every type it is made with: a static of a generic class is one per type given.</summary>
    internal static class Said
    {
        public static string Word = "before";
    }

    internal sealed class Typed<T> : ArazorComponent
    {
        private readonly Signal<int> _hits = new(0);

        public T? Given { get; set; }

        public int Hits => _hits.Value;

        protected override Control Build()
        {
            var text = new TextBlock();
            Scope.Effect(() => text.Text = Said.Word + " " + Given + " " + Hits);
            var button = new Button { Content = "+" };
            button.Click += (_, _) => _hits.Value++;
            var panel = new StackPanel();
            panel.Children.Add(text);
            panel.Children.Add(button);
            return panel;
        }
    }

    public HotReloadTests()
    {
        HotReload.ResetForTests();
    }

    // After a test, the rest of the tests run as an app does that is not under dotnet watch: nothing is kept track of.
    public void Dispose() => HotReload.TrackAlways = false;

    [AvaloniaFact]
    public void Where_no_hot_reload_can_come_from_nothing_is_kept_of_any_component()
    {
        HotReload.TrackAlways = false;
        try
        {
            var old = new Old();
            var window = Show(old);
            Assert.Equal(0, HotReload.Tracked);
            // The view is what it is, slots included, and it works.
            Assert.Contains("kid 3 taps 0", Texts(old), StringComparison.Ordinal);
            Assert.Contains("tail old", Texts(old), StringComparison.Ordinal);
            Click(window, Find<Button>(old));
            Assert.Contains("kid 1 taps 0", Texts(old), StringComparison.Ordinal);
            Assert.Contains("count 1 double 2", Texts(old), StringComparison.Ordinal);
            Assert.Equal(0, HotReload.Tracked);
        }
        finally
        {
            HotReload.TrackAlways = true;
        }
    }

    private static IEnumerable<ILogical> Descendants(ILogical root)
    {
        foreach (var child in root.LogicalChildren)
        {
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    private static T[] FindAll<T>(Control root) where T : Control => Descendants(root).OfType<T>().ToArray();

    private static T Find<T>(Control root) where T : Control => Descendants(root).OfType<T>().First();

    private static string Texts(Control root) => string.Join(" | ", FindAll<TextBlock>(root).Select(text => text.Text));

    private static Window Show(Control content)
    {
        var window = new Window { Width = 560, Height = 560, Content = content };
        window.Show();
        Settle(window);
        return window;
    }

    private static void Settle(Window window) => AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);

    /// <summary>Runs what the reload queued for later: what no new view took over is let go of then.</summary>
    private static void RunQueued(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        Settle(window);
    }

    private static void Click(Window window, Control control)
    {
        Settle(window);
        var center = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window);
        Assert.True(center.HasValue, "the control must be laid out and visible before it can be clicked");
        window.MouseDown(center.Value, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(center.Value, MouseButton.Left, RawInputModifiers.None);
        RunQueued(window);
    }

    [AvaloniaFact]
    public void A_new_version_takes_the_place_of_the_old_one_with_its_state()
    {
        var old = new Old { Count = 5 };
        var window = Show(old);
        Assert.Contains("old", Texts(old), StringComparison.Ordinal);
        Assert.Contains("count 5 double 10", Texts(old), StringComparison.Ordinal);

        HotReload.Apply(new[] { typeof(New) });
        RunQueued(window);

        var fresh = Assert.IsType<New>(window.Content);
        Assert.True(old.IsDisposed);
        // The state came along; a derived value is the new code's, and nothing of the old one is cached.
        Assert.Equal(5, fresh.Count);
        Assert.Contains("new", Texts(fresh), StringComparison.Ordinal);
        Assert.Contains("count 5 double 15", Texts(fresh), StringComparison.Ordinal);
        // The new view follows the state: its effects are its own.
        Click(window, Find<Button>(fresh));
        Assert.Equal(6, fresh.Count);
        Assert.Contains("count 6 double 18", Texts(fresh), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void The_new_view_takes_over_the_components_that_were_in_the_old_one()
    {
        var old = new Old();
        var window = Show(old);
        var kids = FindAll<Kid>(old);
        Assert.Equal(3, kids.Length);
        kids[1].Taps = 4;

        HotReload.Apply(new[] { typeof(New) });
        RunQueued(window);

        // Two in the view itself, one in a slot of the Card: all three the very instances, with their own state. What
        // the markup of the one they are in sets is set again, as it is when a view is first built.
        var fresh = Assert.IsType<New>(window.Content);
        Assert.Equal(kids, FindAll<Kid>(fresh));
        Assert.Equal(new[] { 0, 4, 0 }, kids.Select(kid => kid.Taps).ToArray());
        Assert.Contains("kid 7 taps 4", Texts(fresh), StringComparison.Ordinal);
        // The slot of the taken-over Card was filled again, by the new markup, around the kid it took over.
        Assert.Contains("tail new", Texts(fresh), StringComparison.Ordinal);
        Assert.DoesNotContain("tail old", Texts(fresh), StringComparison.Ordinal);
        // And they still work: the first one shows the count of the component it is in.
        Click(window, Find<Button>(fresh));
        Assert.Equal(1, ((ICount)fresh).Count);
        Assert.Contains("kid 1 taps 0", Texts(fresh), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void What_the_new_view_does_not_have_any_more_goes()
    {
        var old = new Old();
        var window = Show(old);
        var kids = FindAll<Kid>(old);

        HotReload.Apply(new[] { typeof(NewFewer) });
        RunQueued(window);

        var fresh = Assert.IsType<NewFewer>(window.Content);
        Assert.Equal(new[] { kids[0], kids[2] }, FindAll<Kid>(fresh));
        Assert.True(kids[1].IsDisposed);
        Assert.False(kids[0].IsDisposed);
        // What the terminal is told of it: the old one replaced, three taken over (two kids and the Card, whole),
        // and the kid the new view has no place for gone.
        Assert.Equal((1, 0, 3, 1), (HotReload.Replaced, HotReload.Rebuilt, HotReload.TakenOver, HotReload.Gone));
    }

    [AvaloniaFact]
    public void A_component_with_a_newer_version_of_its_own_is_replaced_inside_the_new_view()
    {
        var old = new Old { Count = 4 };
        var window = Show(old);
        var kids = FindAll<Kid>(old);
        kids[1].Taps = 4;

        HotReload.Apply(new[] { typeof(NewKid) });
        RunQueued(window);

        // The new code names the new version of the kid: every place that had one has the new one. What the parent's
        // markup sets is set again; the kid's own state came along.
        var fresh = Assert.IsType<NewKid>(window.Content);
        var twice = FindAll<Kid2>(fresh);
        Assert.Equal(3, twice.Length);
        Assert.Equal(new[] { 4, 7, 3 }, twice.Select(kid => ((IStep)kid).Step).ToArray());
        Assert.Equal(new[] { 0, 4, 0 }, twice.Select(kid => ((IStep)kid).Taps).ToArray());
        Assert.All(kids, kid => Assert.True(kid.IsDisposed));
        Assert.Contains("kid two 7 taps 4", Texts(fresh), StringComparison.Ordinal);
        // Slot included: the content of the slot was made again by the new parent, out of what the old one had.
        Assert.Contains("tail new", Texts(fresh), StringComparison.Ordinal);
        var card = Find<Card>(fresh);
        Assert.Contains(twice[2], FindAll<Kid2>(card));
    }

    [AvaloniaFact]
    public void What_contains_a_replaced_component_is_replaced_first_and_builds_it_anew()
    {
        var sheet = new Sheet();
        var window = Show(sheet);
        var old = Assert.Single(FindAll<Old>(sheet));
        old.Count = 2;

        // The versions a reload makes come together: the sheet, because it has the component that changed.
        HotReload.Apply(new[] { typeof(New), typeof(Sheet2) });
        RunQueued(window);

        var freshSheet = Assert.IsType<Sheet2>(window.Content);
        Assert.True(sheet.IsDisposed);
        Assert.Contains("sheet two", Texts(freshSheet), StringComparison.Ordinal);
        var fresh = Assert.Single(FindAll<New>(freshSheet));
        Assert.Equal(2, ((ICount)fresh).Count);
        Assert.True(old.IsDisposed);
    }

    [AvaloniaFact]
    public void A_component_patched_in_place_builds_its_view_again_and_keeps_its_state()
    {
        Patched.Word = "before";
        var component = new Patched();
        var window = Show(component);
        var first = component.Content;
        Click(window, Find<Button>(component));
        Assert.Equal(1, component.Hits);

        // Its own type is what changed: nothing is replaced, the view is built again.
        Patched.Word = "after";
        HotReload.Apply(new[] { typeof(Patched) });
        RunQueued(window);

        Assert.Same(component, window.Content);
        Assert.NotSame(first, component.Content);
        Assert.Equal(1, component.Hits);
        Assert.Contains("after 1", Texts(component), StringComparison.Ordinal);
        // One effect for one state: the old view's went with its scope.
        Click(window, Find<Button>(component));
        Assert.Equal(2, component.Hits);
        Assert.Contains("after 2", Texts(component), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void A_component_with_type_parameters_is_patched_in_place_whatever_it_is_given()
    {
        Said.Word = "before";
        var number = new Typed<int> { Given = 3 };
        var text = new Typed<string> { Given = "three" };
        var panel = new StackPanel();
        panel.Children.Add(number);
        panel.Children.Add(text);
        var window = Show(panel);
        var first = number.Content;
        Click(window, Find<Button>(number));
        Assert.Contains("before 3 1", Texts(panel), StringComparison.Ordinal);

        // What the update names is the class (Typed<T>), not what it is made of: every instance of it, each made with
        // other type arguments, has its view built again where it is, with its state on it.
        Said.Word = "after";
        HotReload.Apply(new[] { typeof(Typed<>) });
        RunQueued(window);

        Assert.Same(panel, window.Content);
        Assert.NotSame(first, number.Content);
        Assert.Equal(1, number.Hits);
        Assert.Contains("after 3 1", Texts(panel), StringComparison.Ordinal);
        Assert.Contains("after three 0", Texts(panel), StringComparison.Ordinal);
        Assert.Equal(2, HotReload.Rebuilt);

        // A closure the compiler made in its markup comes as its own type: the class is found from it, and that is what
        // .NET names when only the markup changed. One effect for one state: the old view's went with its scope.
        Said.Word = "again";
        var closure = typeof(Typed<>).GetNestedTypes(BindingFlags.NonPublic).First(nested => nested.IsGenericTypeDefinition);
        Assert.Equal(typeof(Typed<>), closure.DeclaringType);
        HotReload.Apply(new[] { closure });
        RunQueued(window);

        Click(window, Find<Button>(number));
        Assert.Equal(2, number.Hits);
        Assert.Contains("again 3 2", Texts(panel), StringComparison.Ordinal);
        Assert.Contains("again three 0", Texts(panel), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void A_host_that_is_not_replaced_builds_its_view_again_and_keeps_what_its_code_names()
    {
        var old = new Old { Count = 1 };
        var window = Show(old);
        var kids = FindAll<Kid>(old);
        var view = old.Content;

        // Only the kid has a newer version, and what has it is not replaced: its view is built again, and its code,
        // which names the kid as it knew it, gets that one back.
        HotReload.Apply(new[] { typeof(Kid2) });
        RunQueued(window);

        Assert.Same(old, window.Content);
        Assert.NotSame(view, old.Content);
        Assert.Equal(kids, FindAll<Kid>(old));
        Assert.Contains("kid 1 taps 0", Texts(old), StringComparison.Ordinal);
        Assert.Contains("tail old", Texts(old), StringComparison.Ordinal);
        Assert.False(old.IsDisposed);
    }

    [AvaloniaFact]
    public void A_component_made_by_hand_is_replaced_where_it_is()
    {
        var host = new Patched();
        var window = Show(host);
        var kid = Assert.Single(FindAll<Kid>(host));
        kid.Taps = 3;
        var view = host.Content;

        // The code that made it is C#, not markup: nothing is built again for it. The new one is put right where the
        // old one was, with what the old one was given and what it kept.
        HotReload.Apply(new[] { typeof(Kid2) });
        RunQueued(window);

        Assert.Same(host, window.Content);
        Assert.Same(view, host.Content);
        var fresh = Assert.Single(FindAll<Kid2>(host));
        Assert.Equal(5, ((IStep)fresh).Step);
        Assert.Equal(3, ((IStep)fresh).Taps);
        Assert.True(kid.IsDisposed);
        Assert.Contains("kid two 5 taps 3", Texts(host), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void What_the_slots_of_a_component_hold_is_kept_when_the_component_is_replaced_too()
    {
        var old = new Old();
        var window = Show(old);
        var kids = FindAll<Kid>(old);
        kids[2].Taps = 4; // the one in the slot of the Card

        // The Card was changed as well: it is a new version too, made over by the new view. What its slot held
        // goes into the new one, the very instance, with what it kept and what the markup gives it.
        HotReload.Apply(new[] { typeof(NewCard) });
        RunQueued(window);

        var fresh = Assert.IsType<NewCard>(window.Content);
        var card = Find<Card2>(fresh);
        var inSlot = Assert.Single(FindAll<Kid>(card));
        Assert.Same(kids[2], inSlot);
        Assert.Equal(3, inSlot.Step);
        Assert.Equal(4, inSlot.Taps);
        Assert.Contains("kid 3 taps 4", Texts(card), StringComparison.Ordinal);
        Assert.Contains("head new", Texts(card), StringComparison.Ordinal);
        Assert.Contains("tail new", Texts(card), StringComparison.Ordinal);
        Assert.DoesNotContain("tail old", Texts(fresh), StringComparison.Ordinal);
        Assert.All(kids, kid => Assert.False(kid.IsDisposed));
    }

    [AvaloniaFact]
    public void A_typo_costs_no_state()
    {
        var old = new Old { Count = 5 };
        var window = Show(old);
        var kids = FindAll<Kid>(old);
        kids[1].Taps = 4;

        // A file that does not parse: what is made of it has no state and no components, and says so in the window.
        HotReload.Apply(new[] { typeof(Broken) });
        RunQueued(window);
        Assert.Contains("[Arazor] The template of this component could not be parsed.", Texts(window), StringComparison.Ordinal);
        Assert.Equal((1, 0, 0, 0), (HotReload.Replaced, HotReload.Rebuilt, HotReload.TakenOver, HotReload.Gone));

        // Then the file is as it was meant to be: the state of before is back, and the very components, with theirs.
        HotReload.Apply(new[] { typeof(New) });
        RunQueued(window);

        var fresh = Assert.IsType<New>(window.Content);
        Assert.Equal(5, ((ICount)fresh).Count);
        Assert.Equal(kids, FindAll<Kid>(fresh));
        Assert.Equal(new[] { 0, 4, 0 }, kids.Select(kid => kid.Taps).ToArray());
        Assert.Contains("count 5 double 15", Texts(fresh), StringComparison.Ordinal);
        Assert.Contains("tail new", Texts(fresh), StringComparison.Ordinal);
        Assert.DoesNotContain("tail old", Texts(fresh), StringComparison.Ordinal);
        Assert.Equal((1, 0, 4, 0), (HotReload.Replaced, HotReload.Rebuilt, HotReload.TakenOver, HotReload.Gone));
    }

    [AvaloniaFact]
    public void A_component_with_slots_whose_own_view_is_built_again_keeps_what_they_show()
    {
        // Its own code changed — hand-written, patched in place: the instance stays and its view is built again.
        // What its slots show is not its to make: it stays, the very instances.
        var old = new Old();
        var window = Show(old);
        var kids = FindAll<Kid>(old);
        kids[2].Taps = 4;
        var card = Find<Card>(old);
        Assert.True(card.Reload());
        RunQueued(window);
        Assert.Equal(kids, FindAll<Kid>(old));
        Assert.Contains("kid 3 taps 4", Texts(card), StringComparison.Ordinal);
        Assert.Contains("tail old", Texts(card), StringComparison.Ordinal);

        // And when what a slot shows is one component, the root of the slot itself.
        var only = new Only();
        var second = Show(only);
        var kid = Assert.Single(FindAll<Kid>(only));
        kid.Taps = 6;
        Assert.True(Find<Card>(only).Reload());
        RunQueued(second);
        Assert.Same(kid, Assert.Single(FindAll<Kid>(only)));
        Assert.Equal(6, kid.Taps);
        Assert.False(kid.IsDisposed);
        Assert.Contains("kid 3 taps 6", Texts(only), StringComparison.Ordinal);
    }

    [Fact]
    public void The_package_tells_dotnet_watch_to_look_at_markup()
    {
        // dotnet watch looks at what is compiled and at resources, not at additional files: left alone, saving a change
        // to an .arazor file starts no hot reload in a project that uses the package.
        var props = File.ReadAllText(Path.Combine(Repo(), "pack", "nuget", "Arazor.props"));
        Assert.Contains("""<Watch Include="**/*.arazor" Exclude="bin/**;obj/**" />""", props, StringComparison.Ordinal);
        // And the markup goes to the generator under the very same files.
        Assert.Contains("""<AdditionalFiles Include="**/*.arazor" Exclude="bin/**;obj/**" />""", props, StringComparison.Ordinal);
    }

    /// <summary>The folder of the solution: up from where the tests run until it is found.</summary>
    private static string Repo()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Arazor.slnx"))) return directory.FullName;
        }
        throw new FileNotFoundException("Arazor.slnx", AppContext.BaseDirectory);
    }
}
