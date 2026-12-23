using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Threading;
using Avalonia.VisualTree;

// What .NET Hot Reload applies is put to use here (HotReload.UpdateApplication). The runtime calls it, by this
// attribute, where hot reload is on; what it does by reflection is marked as such below, and that mark is what the
// warning is about: nothing in a published app reaches it.
#pragma warning disable IL2026
[assembly: MetadataUpdateHandler(typeof(Arazor.Runtime.HotReload))]
#pragma warning restore IL2026

namespace Arazor.Runtime;

/// <summary>
/// What .NET Hot Reload sends is put to use here. A generated component that changed is, by the attribute the generator
/// puts on its class, a new type (<c>CreateNewOnMetadataUpdate</c>): the old one is left as it was, and the live instances
/// of it are replaced by instances of the new one, where they were, keeping their state and the components inside them.
/// Nothing of this is reached in an app that was not started by <c>dotnet watch</c> (or by a debugger applying changes):
/// the handler is called then and only then.
/// </summary>
internal static class HotReload
{
    private static readonly List<WeakReference<ArazorComponent>> Live = new();
    private static readonly List<WeakReference<StyleSheet>> LiveSheets = new();
    private static readonly Dictionary<Type, Type> Newest = new();
    private static readonly Dictionary<Type, Type?> Originals = new();
    private static readonly object Gate = new();

    /// <summary>
    /// True when this process takes metadata updates. Looked at once, the first time it is asked: it does not change
    /// while the process runs. <see cref="ArazorComponent"/> asks for it when it is constructed, and keeps nothing when
    /// it is false — an app that was not started by <c>dotnet watch</c> pays one look at a field for each component.
    /// </summary>
    internal static bool Supported { get; } = SupportedNow();

    private static bool SupportedNow()
    {
#pragma warning disable SYSLIB0025 // for use by debugger and hot reload tooling only, which is what this is
        return MetadataUpdater.IsSupported;
#pragma warning restore SYSLIB0025
    }

    /// <summary>Tests have no hot reload and want the instances tracked all the same.</summary>
    internal static bool TrackAlways { get; set; }

    /// <summary>
    /// True when instances are kept track of: where hot reload can ask for them, or where a test wants them.
    /// </summary>
    internal static bool Tracking => Supported || TrackAlways;

    /// <summary>A test begins where an app begins: nothing tracked, no version known of anything.</summary>
    internal static void ResetForTests()
    {
        lock (Gate)
        {
            Live.Clear();
            LiveSheets.Clear();
            Newest.Clear();
            Originals.Clear();
        }
        TrackAlways = true;
        Pass = 0;
    }

    /// <summary>
    /// Counts the reloads. What is taken over from a view built in an earlier reload is told apart from what the
    /// current one made by it.
    /// </summary>
    internal static long Pass { get; set; }

    internal static void Track(ArazorComponent component)
    {
        lock (Gate) Live.Add(new WeakReference<ArazorComponent>(component));
    }

    internal static void TrackSheet(StyleSheet sheet)
    {
        lock (Gate) LiveSheets.Add(new WeakReference<StyleSheet>(sheet));
    }

    /// <summary>How many instances are kept track of (a test looks).</summary>
    internal static int Tracked
    {
        get
        {
            lock (Gate) return Live.Count;
        }
    }

    /// <summary>Called by the runtime once the update is in. Not on the UI thread.</summary>
    [RequiresUnreferencedCode("Hot reload: reads the new versions of components by reflection. Only reached under dotnet watch.")]
    public static void UpdateApplication(Type[]? types)
    {
        if (types == null || types.Length == 0) return;
        Dispatcher.UIThread.Post(() => Apply(types));
    }

    /// <summary>
    /// Replaces what was changed, top down: an instance made by another component that is replaced too is left to that
    /// one, whose new code builds it anew (<see cref="ReusePool"/>); one made by the markup of a component that is not
    /// replaced gets that one's view built again; one made by hand is put anew where it is. A component patched in
    /// place, a hand-written one, has its view built again.
    /// </summary>
    [RequiresUnreferencedCode("Hot reload: reads the new versions of components by reflection. Only reached under dotnet watch.")]
    internal static void Apply(Type[]? types)
    {
        if (types == null || types.Length == 0) return;
        List<ArazorComponent> live;
        List<StyleSheet> sheets;
        lock (Gate)
        {
            Live.RemoveAll(weak => !weak.TryGetTarget(out _));
            live = Live.Select(weak => weak.TryGetTarget(out var component) ? component : null!).Where(component => component != null).ToList();
            LiveSheets.RemoveAll(weak => !weak.TryGetTarget(out _));
            sheets = LiveSheets.Select(weak => weak.TryGetTarget(out var sheet) ? sheet : null!).Where(sheet => sheet != null && !sheet.IsFiller).ToList();
        }
        var inPlace = new HashSet<Type>();
        foreach (var type in types)
        {
            var original = OriginalOf(type);
            if (original != null)
            {
                Newest[original] = type;
                continue;
            }
            // A closure the compiler made for the markup comes as its own type; the component is the nearest one enclosing it.
            for (var root = type; root != null; root = root.DeclaringType)
            {
                if (!typeof(ArazorComponent).IsAssignableFrom(root)) continue;
                inPlace.Add(Definition(root));
                break;
            }
        }

        Pass++;
        Replaced = Rebuilt = TakenOver = Gone = Sheets = 0;
        var clock = Stopwatch.StartNew();
        var counts = new Dictionary<string, int>();
        var hosts = new List<ArazorComponent>();
        foreach (var component in live)
        {
            if (component.IsDisposed) continue;
            if (Newer(component.GetType()) is { } newer)
            {
                Count(counts, Key(component.GetType()).Name);
                // Made by the markup of another component: that one makes it anew. Replaced as well, it does so from
                // its new code; not, its view is built again for it.
                if (component.BuiltBy is { } maker && !maker.IsDisposed)
                {
                    if (Newer(maker.GetType()) == null && !hosts.Contains(maker)) hosts.Add(maker);
                }
                // Made by hand (C#): nothing is built again for it. The new one is put where the old one is.
                else Replace(component, newer);
            }
            else if (inPlace.Contains(Definition(component.GetType())) && !hosts.Contains(component))
            {
                if (component.Reload()) { Rebuilt++; Count(counts, component.GetType().Name); }
            }
        }
        foreach (var host in hosts)
        {
            if (host.IsDisposed) continue;
            if (host.Reload()) Rebuilt++;
        }
        // A style sheet is not put anywhere anew: it stays where it was added, and the new version of its class makes
        // what it shows from now on. Its class is not a component's, so the rounds above leave it alone.
        foreach (var sheet in sheets)
        {
            // The newest version known of a class stays known from the reload before, and a reload of something else may
            // name it again: it is the one filling the sheet already, then.
            if (Newer(sheet.GetType()) is not { } newer || sheet.FilledBy == newer) continue;
            if (Activator.CreateInstance(newer) is not StyleSheet fresh) continue;
            sheet.RefilledBy(fresh);
            Sheets++;
            Count(counts, Key(sheet.GetType()).Name);
        }
        if (counts.Count > 0)
        {
            var what = string.Join(", ", counts.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Key + " ×" + pair.Value));
            // Said once everything the reload queued has run: what no new view took over is let go of then.
            Dispatcher.UIThread.Post(() => Console.WriteLine("[arazor] hot reload: " + what
                + $" ({Replaced} replaced, {TakenOver} taken over, {Gone} gone"
                + (Rebuilt > 0 ? $", {Rebuilt} built again" : string.Empty)
                + (Sheets > 0 ? $", {Sheets} sheet" + (Sheets == 1 ? string.Empty : "s") + " filled anew" : string.Empty)
                + $") in {clock.ElapsedMilliseconds} ms"), DispatcherPriority.Background);
        }
    }

    /// <summary>
    /// What the reload that ran came to: instances replaced by ones of the new version, components a new view took
    /// over as they were, views built in place, and components no new view wanted.
    /// </summary>
    internal static int Replaced { get; private set; }
    internal static int Rebuilt { get; private set; }
    internal static int TakenOver { get; private set; }
    internal static int Gone { get; private set; }

    /// <summary>Style sheets of the reload: filled anew by the new version of their class, where they were.</summary>
    internal static int Sheets { get; private set; }

    internal static void ReplacedOne() => Replaced++;

    internal static void TookOver() => TakenOver++;

    internal static void LetGo(int count) => Gone += count;

    private static void Count(Dictionary<string, int> counts, string name) => counts[name] = counts.TryGetValue(name, out var n) ? n + 1 : 1;

    /// <summary>The newest version of a component type, when there is one beyond this.</summary>
    internal static Type? Newer(Type type)
    {
        var original = OriginalOf(type) ?? type;
        return Newest.TryGetValue(original, out var newest) && newest != type ? newest : null;
    }

    /// <summary>
    /// The class a component is of before it is given its type arguments (<c>Cell</c> of <c>Cell&lt;int&gt;</c>): a component with
    /// type parameters is patched in place as the one class it is, and it is that class the update names.
    /// </summary>
    private static Type Definition(Type type) => type.IsGenericType ? type.GetGenericTypeDefinition() : type;

    /// <summary>What a component type is a version of: itself, or the type it was made a new version of.</summary>
    internal static Type Key(Type type) => OriginalOf(type) ?? type;

    private static Type? OriginalOf(Type type)
    {
        lock (Gate)
        {
            if (Originals.TryGetValue(type, out var known)) return known;
            foreach (var attribute in type.GetCustomAttributes(typeof(MetadataUpdateOriginalTypeAttribute), false))
            {
                return Originals[type] = ((MetadataUpdateOriginalTypeAttribute)attribute).OriginalType;
            }
            return Originals[type] = null;
        }
    }

    /// <summary>
    /// Puts an instance of the newer version where the old one is. The new one takes over what the old one keeps
    /// (<see cref="Adopt"/>); the old one goes once the new one's view is built.
    /// </summary>
    [RequiresUnreferencedCode("Hot reload: makes the new version of a component by reflection. Only reached under dotnet watch.")]
    private static void Replace(ArazorComponent old, Type newer)
    {
        // Asked first: what is taken over is taken out of the old view, which is to stay whole if the new one has nowhere to go.
        if (HowToReplace(old) == null) return;
        if (Activator.CreateInstance(newer) is not ArazorComponent fresh) return;
        Adopt(old, fresh);
        // The new view is built when the new instance is attached, which is next.
        if (!Swap(old, fresh))
        {
            // Nowhere to put it after all: the old one stays, whole, and what was taken out of its view goes.
            var pool = fresh.Pool;
            fresh.Pool = null;
            Release(pool);
            fresh.Dispose();
            return;
        }
        fresh.Seed = old;
        fresh.ReleaseSeed();
        Replaced++;
    }

    /// <summary>
    /// The new instance takes over what the old one keeps. Its state: signals and fields, by name, that are of the same
    /// type in both. A derived value is not taken: it is computed anew, by the code that is current. Nor is a slot of a
    /// component made by markup: the markup writes it again, and what it wrote before is gone with the view it was
    /// written for. Made by hand, everything is taken: no code writes anything again. And the components of its view,
    /// for the new one's view to be built from (<see cref="ReusePool"/>) — unless the new version has no room for any
    /// of it, then all of it waits (<see cref="WaitingFor"/>).
    /// </summary>
    [RequiresUnreferencedCode("Hot reload: reads the fields of a component by reflection. Only reached under dotnet watch.")]
    internal static void Adopt(ArazorComponent old, ArazorComponent fresh)
    {
        WaitingFor.TryGetValue(old, out var waiting);
        WaitingFor.Remove(old);
        // The last one before that could keep state: the one before, or — of a file that did not parse — the one it
        // was waiting for.
        var had = IsUnparsed(old.GetType()) ? waiting?.State : old;
        var sources = new List<ArazorComponent>(2) { old };
        if (had != null && !ReferenceEquals(had, old)) sources.Add(had);
        foreach (var field in Fields(fresh.GetType()))
        {
            if (field.Name.StartsWith("__d_", StringComparison.Ordinal)) continue;
            foreach (var source in sources)
            {
                if (source.BuiltBy != null && IsSlot(field.FieldType)) continue;
                var before = Field(source.GetType(), field.Name);
                if (before == null || before.FieldType != field.FieldType) continue;
                field.SetValue(fresh, before.GetValue(source));
                break;
            }
        }

        // Taken while the old view is still whole, with what was waiting before it.
        var pool = ReusePool.Of(old.Content as Control);
        if (pool != null && waiting?.Pool is { } earlier) pool.Follow(earlier);
        else pool ??= waiting?.Pool;
        if (IsUnparsed(fresh.GetType()))
        {
            if (had != null || pool != null) WaitingFor.Add(fresh, new Waiting(had, pool));
            return;
        }
        fresh.Pool = pool;
    }

    /// <summary>
    /// A version made of a file that does not parse: the generator says so of the class (Emitter), for nothing else
    /// tells it from a component that keeps nothing.
    /// </summary>
    [RequiresUnreferencedCode("Hot reload: reads the fields of a component by reflection. Only reached under dotnet watch.")]
    private static bool IsUnparsed(Type type)
        => type.GetField("__arzUnparsed", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic) != null;

    /// <summary>
    /// What an instance of a version that could keep nothing waits with, until a version that can comes: the last
    /// instance that kept state, and the components of its view.
    /// </summary>
    private sealed class Waiting
    {
        public Waiting(ArazorComponent? state, ReusePool? pool)
        {
            State = state;
            Pool = pool;
        }

        public ArazorComponent? State { get; }

        public ReusePool? Pool { get; }
    }

    private static readonly ConditionalWeakTable<ArazorComponent, Waiting> WaitingFor = new();

    /// <summary>The instance fields a component declares that are its own to keep: not the cache of a derived value.</summary>
    [RequiresUnreferencedCode("Hot reload: reads the fields of a component by reflection. Only reached under dotnet watch.")]
    private static IEnumerable<FieldInfo> Fields(Type? type)
    {
        for (var declared = type; declared != null && declared != typeof(ArazorComponent); declared = declared.BaseType)
        {
            foreach (var field in declared.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (!field.Name.StartsWith("__d_", StringComparison.Ordinal)) yield return field;
            }
        }
    }

    /// <summary>
    /// A slot as it is kept: the factory a component asks for its content, in a property or in the signal of a
    /// parameter. Known by its type alone — what a parameter is, the generator keeps to itself.
    /// </summary>
    private static bool IsSlot(Type type)
    {
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Signal<>)) type = type.GetGenericArguments()[0];
        return typeof(Func<Control>).IsAssignableFrom(type);
    }

    [RequiresUnreferencedCode("Hot reload: reads the fields of a component by reflection. Only reached under dotnet watch.")]
    private static FieldInfo? Field(Type? type, string name)
    {
        for (; type != null && type != typeof(ArazorComponent); type = type.BaseType)
        {
            var field = type.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            if (field != null) return field;
        }
        return null;
    }

    /// <summary>Puts a control where another one is, in whatever holds that one.</summary>
    internal static bool Swap(Control old, Control fresh)
    {
        var put = HowToReplace(old);
        if (put == null) return false;
        put(fresh);
        return true;
    }

    /// <summary>
    /// How a control is put where another one is: null when whatever holds that one is not one of the kinds content is
    /// placed in. Found before anything is taken out of the old view, so that the view is left whole if there is no way.
    /// </summary>
    private static Action<Control>? HowToReplace(Control old)
    {
        if (old.Parent is Control parent)
        {
            switch (parent)
            {
                case Panel panel:
                {
                    var index = panel.Children.IndexOf(old);
                    if (index >= 0) return fresh => panel.Children[index] = fresh;
                    break;
                }
                case Decorator decorator:
                    if (ReferenceEquals(decorator.Child, old)) return fresh => decorator.Child = fresh;
                    break;
                case ItemsControl items:
                {
                    var index = items.Items.IndexOf(old);
                    if (index >= 0) return fresh => items.Items[index] = fresh;
                    break;
                }
                case ContentControl content:
                    if (ReferenceEquals(content.Content, old)) return fresh => content.Content = fresh;
                    break;
            }
        }
        // No logical parent recorded: go by what shows it (the presenter inside a window's or a content control's template).
        for (var visual = old.GetVisualParent(); visual != null; visual = visual.GetVisualParent())
        {
            if (visual is ContentControl shown && ReferenceEquals(shown.Content, old)) return fresh => shown.Content = fresh;
        }
        return null;
    }

    /// <summary>What a pool did not hand out is let go once everything queued by the reload has run.</summary>
    internal static void Release(ReusePool? pool)
    {
        if (pool == null) return;
        Dispatcher.UIThread.Post(pool.Release, DispatcherPriority.Background);
    }
}
