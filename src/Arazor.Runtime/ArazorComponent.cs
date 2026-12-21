using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Arazor.Controls;

namespace Arazor.Runtime;

/// <summary>
/// Base class of every Arazor component (generated from a <c>.arazor</c> file).
/// The control tree is built once, lazily, when the component joins a styled visual tree.
/// Under hot reload (<see cref="HotReload"/>) it is built again, or the instance gives way to one of the new version
/// of its class; what that needs is here after the lifecycle.
/// </summary>
public abstract class ArazorComponent : ContentControl, IDisposable
{
    private bool _built;
    private bool _disposed;
    private ArazorComponent? _seed;
    // What each slot of this component shows since which reload: where the content that comes next goes, and what it
    // takes its components from (Fill).
    private Dictionary<string, (Control Root, long Pass)>? _slots;

    /// <summary>Owns every effect, computed and slot created by this component.</summary>
    public ReactiveScope Scope { get; private set; } = new();

    /// <summary>True once the component has been attached to a visual tree.</summary>
    public bool IsMounted { get; private set; }

    internal bool IsDisposed => _disposed;

    /// <summary>True once the view was built, whichever code built it.</summary>
    internal bool IsBuilt => _built;

    /// <summary>Where a view being built again takes the components it contains from; set for the time of that build.</summary>
    internal ReusePool? Pool { get; set; }

    /// <summary>
    /// The instance this one replaces, of an earlier version of the class. Its view is what this one's view is built
    /// from; it is disposed of once that is done, and before that if this one never gets attached.
    /// </summary>
    internal ArazorComponent? Seed
    {
        set
        {
            _seed = value;
            ReleaseSeed();
        }
    }

    protected ArazorComponent()
    {
        // The effects of the component change its controls: whatever thread writes its state, they run here, on
        // Avalonia's UI thread. This binding is the reactive core's one way to the UI framework.
        Scope.BindTo(UiDispatcher.Instance);
        // Kept only where hot reload can ask for it: one look at a flag for every component of an app that is not under it.
        if (HotReload.Tracking) HotReload.Track(this);
        OnInit();
    }

    /// <summary>Builds the control tree. Implemented by the Arazor source generator.</summary>
    protected abstract Control Build();

    /// <summary>
    /// What this component offers to everything inside it (<c>[Provide]</c>): for the type asked for, its current value,
    /// or false. The generator writes the override of a component whose file offers anything; this one offers nothing.
    /// Asked of a component by the runtime through <see cref="__offers"/>.
    /// </summary>
    protected virtual bool __provides(Type type, out object? value)
    {
        value = null;
        return false;
    }

    /// <summary>What <see cref="__provides"/> of this component says: the one way the runtime asks, whoever wrote the component.</summary>
    internal bool __offers(Type type, out object? value) => __provides(type, out value);

    /// <summary>
    /// Closes the dialog this component is shown in (<see cref="Dialog.Show(Control, Control, bool)"/>) with
    /// <paramref name="result"/>, which is what the one that showed it awaits. Nothing happens where this component
    /// is in no dialog.
    /// </summary>
    protected void CloseDialog(object? result = null)
    {
        for (var at = (Visual?)this; at != null; at = at.GetVisualParent())
        {
            if (at is DialogLayer layer)
            {
                layer.Close(result);
                return;
            }
        }
    }

    // --- shortcuts: what [Shortcut] of the file says, for as long as the component is shown in a window ---

    /// <summary>What <c>[Shortcut]</c> of the file says, as <see cref="Build"/> wrote it: a gesture and what runs when it is pressed.</summary>
    private List<(KeyGesture Gesture, Action Run)>? _shortcuts;

    /// <summary>The window whose keys this component's shortcuts are asked about; null while it is shown in none.</summary>
    private TopLevel? _shortcutWindow;

    /// <summary>
    /// Runs <paramref name="run"/> when <paramref name="gesture"/> is pressed anywhere in the window this component is
    /// shown in, for as long as it is shown there. The generator calls it from <see cref="Build"/>, once for each
    /// <c>[Shortcut]</c> method of the file.
    /// </summary>
    protected void __shortcut(KeyGesture gesture, Action run) => (_shortcuts ??= new()).Add((gesture, run));

    /// <summary>The same for a method that awaits: what it throws is given to <see cref="Rx.OnError"/>, as with an event handler.</summary>
    protected void __shortcut(KeyGesture gesture, Func<Task> run) => __shortcut(gesture, () => ArazorHandlers.Observe(run()));

    /// <summary>
    /// The components of one window that have shortcuts, the nearest one first — it is attached after the ones that
    /// hold it — so that, of two that want the same keys, the one the focus lies in runs.
    /// </summary>
    private sealed class ShortcutWindow(TopLevel window)
    {
        public readonly List<ArazorComponent> Components = new();

        public void OnKey(object? sender, KeyEventArgs e)
        {
            // A dialog lies over the window: the keys are its own until it closes.
            if (e.Handled || Dialog.OpenOver(window) > 0) return;
            // Where the key goes: the control that has the focus, or the window itself when no control has it.
            var source = e.Source as Visual;
            // A key that goes to a text box may be one the user types with, or one the text box edits its text with.
            var typing = source is Visual focused && focused.FindAncestorOfType<TextBox>(includeSelf: true) != null;
            foreach (var component in Components)
            {
                if (component.IsDisposed || component._shortcuts is not { } shortcuts) continue;
                // A shortcut belongs to the component the focused control lies in; with the focus on no control of the
                // window, to every one of them.
                if (source != null && !ReferenceEquals(source, sender) && !ReferenceEquals(source, component) && !component.IsVisualAncestorOf(source)) continue;
                foreach (var (gesture, run) in shortcuts)
                {
                    if (!gesture.Matches(e)) continue;
                    // A key with no modifier is a character the user may be typing. What a text box undoes, redoes, cuts,
                    // copies, pastes, selects and moves in its text with is the text box's: the key is left to it, not taken.
                    if (typing && (gesture.KeyModifiers == KeyModifiers.None || EditsText(gesture))) continue;
                    e.Handled = true;
                    run();
                    return;
                }
            }
        }

        /// <summary>
        /// Whether the gesture is one the platform binds to what is done with the text of a text box: undoing, redoing,
        /// cutting, copying, pasting, selecting, moving to the start or the end of a line or of the text (the command key
        /// with Z, Y, X, C, V, A, Home or End: Cmd on macOS, Ctrl elsewhere). Where the platform names none, no key is.
        /// </summary>
        private static bool EditsText(KeyGesture gesture)
        {
            var hotkeys = Application.Current?.PlatformSettings?.HotkeyConfiguration;
            if (hotkeys == null) return false;
            return Edits(hotkeys.Undo) || Edits(hotkeys.Redo) || Edits(hotkeys.Cut) || Edits(hotkeys.Copy) || Edits(hotkeys.Paste) || Edits(hotkeys.SelectAll) ||
                   Edits(hotkeys.MoveCursorToTheStartOfLine) || Edits(hotkeys.MoveCursorToTheEndOfLine) ||
                   Edits(hotkeys.MoveCursorToTheStartOfDocument) || Edits(hotkeys.MoveCursorToTheEndOfDocument);

            bool Edits(System.Collections.Generic.IList<KeyGesture> keys)
            {
                foreach (var key in keys)
                {
                    if (key.Key == gesture.Key && key.KeyModifiers == gesture.KeyModifiers) return true;
                }
                return false;
            }
        }
    }

    private static readonly AttachedProperty<ShortcutWindow?> ShortcutsIn = AvaloniaProperty.RegisterAttached<ArazorComponent, TopLevel, ShortcutWindow?>("ArazorShortcuts");

    private void HookShortcuts()
    {
        if (_shortcuts == null || TopLevel.GetTopLevel(this) is not { } window) return;
        if (window.GetValue(ShortcutsIn) is not { } known)
        {
            known = new ShortcutWindow(window);
            window.SetValue(ShortcutsIn, known);
            window.AddHandler(KeyDownEvent, known.OnKey);
        }
        known.Components.Remove(this);
        known.Components.Insert(0, this);
        _shortcutWindow = window;
    }

    private void UnhookShortcuts()
    {
        if (_shortcutWindow is not { } window) return;
        _shortcutWindow = null;
        if (window.GetValue(ShortcutsIn) is { } known) known.Components.Remove(this);
    }

    /// <summary>Called at the end of the constructor (state signals are initialised).</summary>
    protected virtual void OnInit()
    {
    }

    /// <summary>Called the first time the component is attached to a visual tree.</summary>
    protected virtual void OnMount()
    {
    }

    /// <summary>Called when the component is disposed (removed for good).</summary>
    protected virtual void OnUnmount()
    {
    }

    /// <summary>
    /// The component a tag of this markup stands for. Made anew, unless this view is being built again during a hot
    /// reload and the one that was at this place before can be taken over (<see cref="ReusePool"/>).
    /// </summary>
    protected T __reuse<T>(Func<T> create) where T : ArazorComponent
    {
        var pool = Pool;
        if (pool == null)
        {
            var made = create();
            if (HotReload.Tracking) made.BuiltBy = this;
            return made;
        }
        var taken = pool.Take(create);
        if (HotReload.Tracking) taken.BuiltBy = this;
        return taken;
    }

    /// <summary>
    /// The component whose code made this one: the one to build again for this one to be made anew, which is not
    /// always the one whose view shows it (the content of a slot is made by the component that wrote it).
    /// Kept only where hot reload is on.
    /// </summary>
    internal ArazorComponent? BuiltBy { get; set; }

    /// <summary>
    /// What a slot of a child component is filled with, by the name of the property it goes into. The child asks for
    /// it when its view is built. A child taken over by a view built again is built already, and shows what the slot
    /// had: the new content is made now and put where that is — unless the property makes the child ask again once it
    /// is set (a parameter, a state), and then that is enough.
    /// Where hot reload cannot come from, this is the factory itself, and nothing of the slot is kept.
    /// </summary>
    protected Func<Control> __slot(ArazorComponent child, string name, bool asksAgain, Func<Control> factory)
    {
        if (!HotReload.Tracking) return factory;
        Control Fill() => child.Fill(this, name, factory, HotReload.Pass);
        if (child.IsBuilt && !asksAgain) Fill();
        return Fill;
    }

    private Control Fill(ArazorComponent owner, string name, Func<Control> factory, long pass)
    {
        // What the slot showed before this pass, if anything: the new content takes its place there, and its components.
        Control? before = null;
        if (_slots != null && _slots.TryGetValue(name, out var shown) && shown.Pass < pass)
        {
            before = shown.Root;
            _slots.Remove(name);
        }
        // A component the slot showed is in the pool of this view too when that is being built again: it is the
        // slot's to hand out, not the view's.
        if (before is ArazorComponent wasShown) Pool?.Without(wasShown);

        // What the new content takes its components from: what was in the slot before; else what this component
        // brought from the view of the one it takes the place of (a new version of a component that has slots), or
        // what its own view built again took out of the one before; else what is left in the view of the component
        // writing the slot.
        var pool = (before != null ? ReusePool.Of(before) : null) ?? Pool ?? owner.Pool;
        var outer = owner.Pool;
        owner.Pool = pool;
        try
        {
            var content = factory();
            (_slots ??= new())[name] = (content, pass);
            // Shown in the view of this component as it is: what comes now takes its place. (In a view that was, it
            // goes with that one, and who asked for the content puts it where it belongs.)
            if (before is { } was && !ReferenceEquals(was, content) && Shows(was)) HotReload.Swap(was, content);
            return content;
        }
        finally
        {
            owner.Pool = outer;
            HotReload.Release(pool);
        }
    }

    /// <summary>The rules of the file's <c>@style</c> block as this component showed them last.</summary>
    private Style[]? __styleRules;

    /// <summary>
    /// The rules of the file's <c>@style</c> block, shown on this component: they reach its view, and nothing outside
    /// of it. The generator calls it from inside an effect of the scope, so it is called again when a rule was made
    /// from state that changed: what was shown before gives way to the rules made anew. A view built again during a
    /// hot reload shows what its code says then.
    /// </summary>
    protected void __styles(params Style[] rules) => ArazorStyles.Show(Styles, ref __styleRules, rules);

    /// <summary>Whether a control is in the view of this component as it is now — not in a view that was.</summary>
    private bool Shows(Control control)
    {
        for (var above = (Visual?)control; above != null; above = above.GetVisualParent())
        {
            if (ReferenceEquals(above, this)) return true;
        }
        return false;
    }

    /// <summary>
    /// Builds the view again, with the code that is current. The state stays where it is, on this instance; the
    /// components that were in the view are taken over by the new one where it has them again (<see cref="ReusePool"/>).
    /// </summary>
    internal bool Reload()
    {
        if (_disposed || !_built) return false;
        HotReload.Pass++;
        var old = Content as Control;
        var oldScope = Scope;
        // Taken while the old view is still whole.
        var pool = ReusePool.Of(old);
        Content = null;
        Scope = new ReactiveScope();
        Scope.BindTo(UiDispatcher.Instance);
        Pool = pool;
        try
        {
            // What the view built before asked for is not asked for now: the new view says what is.
            _shortcuts?.Clear();
            var content = Build();
            Content = content;
            Scope.RunPending();
        }
        catch (Exception ex)
        {
            Content = new TextBlock
            {
                Text = "[Arazor] " + GetType().Name + " could not be rebuilt: " + ex.Message,
                TextWrapping = TextWrapping.Wrap,
            };
            if (Rx.OnError is { } handler) handler(ex);
        }
        finally
        {
            Pool = null;
            HotReload.Release(pool);
            oldScope.Dispose();
            if (old != null) ArazorDisposal.DisposeTree(old);
        }
        return true;
    }

    /// <summary>
    /// Lets go of the instance this one replaces, once this one's view is built: what it was kept for is done.
    /// </summary>
    internal void ReleaseSeed()
    {
        var seed = _seed;
        if (!_built || seed == null) return;
        _seed = null;
        if (seed.Content is Control view) ArazorDisposal.DisposeTree(view);
        seed.Dispose();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        // Parameters have been assigned by now; build the tree once, on first attach.
        if (!_built && !_disposed)
        {
            try
            {
                _shortcuts?.Clear();
                var content = Build();
                _built = true;
                Content = content;
                Scope.RunPending();
            }
            catch (Exception ex)
            {
                // A half-built tree must not survive: its effects would stay subscribed to the state.
                _built = true;
                _shortcuts = null;
                Scope.Dispose();
                Content = new TextBlock
                {
                    Text = "[Arazor] " + GetType().Name + " could not be built: " + ex.Message,
                    TextWrapping = TextWrapping.Wrap,
                };
                if (Rx.OnError is { } handler) handler(ex);
                else throw;
            }
            finally
            {
                // Built or not, what the pool still holds is not wanted, and the instance this one replaces has served.
                var pool = Pool;
                Pool = null;
                HotReload.Release(pool);
                ReleaseSeed();
            }
        }

        base.OnAttachedToVisualTree(e);
        if (IsMounted) return;
        IsMounted = true;
        // A window that closes takes nothing out of any tree: nothing else would let go of what is in it.
        WindowRelease.WhenClosed(this);
        OnMount();
        HookShortcuts();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        UnhookShortcuts();
        base.OnDetachedFromVisualTree(e);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        GC.SuppressFinalize(this);
        UnhookShortcuts();
        try
        {
            // What was handed the scope's token is told first: it must not go on using what OnUnmount lets go of below.
            Scope.Cancel();
            if (IsMounted) OnUnmount();
        }
        finally
        {
            Scope.Dispose();
        }
    }
}

/// <summary>
/// Lets go of the components of a window when it closes, and of its style sheets. A component is let go of when it is
/// taken out of its tree (<c>@if</c>, a row leaving its list). A window that closes takes nothing out: its components,
/// their effects and what those started would go on for as long as the process does, which is long when it is one
/// window of many; the effects a sheet's rules are made in would go on observing what the rules read.
/// A closing that is cancelled (<c>Closing</c>) is not a closing: nothing happens then.
/// </summary>
internal static class WindowRelease
{
    private static readonly AttachedProperty<bool> Asked = AvaloniaProperty.RegisterAttached<ArazorComponent, Window, bool>("AskedForReleaseWhenClosed");

    public static void WhenClosed(ArazorComponent component)
    {
        if (TopLevel.GetTopLevel(component) is not Window window || window.GetValue(Asked)) return;
        window.SetValue(Asked, true);
        window.Closed += Closed;
    }

    private static void Closed(object? sender, EventArgs e)
    {
        var window = (Window)sender!;
        // The deepest ones first, as a tree that is taken out is let go of. Letting one go twice is nothing.
        var components = window.GetVisualDescendants().OfType<ArazorComponent>().ToArray();
        for (var i = components.Length - 1; i >= 0; i--) components[i].Dispose();
        // A sheet of the window goes with it: the effects its rules are made in stop observing what the rules read.
        foreach (var sheet in window.Styles.OfType<StyleSheet>()) sheet.Release();
    }
}
