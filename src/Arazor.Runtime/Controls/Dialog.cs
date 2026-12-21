using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace Arazor.Controls;

/// <summary>
/// Modal dialogs: what covers the window until it is answered. A confirmation, a prompt or a message is one call that
/// awaits the answer (<see cref="Confirm"/>, <see cref="Prompt"/>, <see cref="Message"/>); a dialog of the
/// application's own — any component or control — is shown with <see cref="Show(Control, Control, bool)"/> and closes itself with
/// <c>CloseDialog</c>. The dialog lies in the adorner layer of the window, over everything in it: the mouse and the
/// keyboard reach it and nothing else until it closes.
/// </summary>
public static class Dialog
{
    /// <summary>The words on the buttons of the built-in dialogs: for an application to say in its own language.</summary>
    public static class Text
    {
        public static string Ok = "确定";
        public static string Cancel = "取消";
    }

    /// <summary>
    /// Asks a question and awaits the answer: true when confirmed, false when cancelled (the button, Escape, or the
    /// dimming area). <paramref name="danger"/> gives the confirming button the class <c>danger</c> and a red face:
    /// for what cannot be taken back. With <paramref name="closeOnBackdrop"/> false, the dimming area does not dismiss.
    /// </summary>
    public static async Task<bool> Confirm(Control owner, string title, string message = "", string confirmText = "", string cancelText = "", bool danger = false, bool closeOnBackdrop = true)
    {
        var (view, onEnter) = DialogViews.Confirm(title, message, confirmText.Length > 0 ? confirmText : Text.Ok, cancelText.Length > 0 ? cancelText : Text.Cancel, danger);
        return Equals(await Show(owner, view, onEnter, closeOnBackdrop).Result, true);
    }

    /// <summary>
    /// Asks for a line of text and awaits it; null when cancelled. What is typed is returned as it is, trimmed by nobody.
    /// <paramref name="validate"/> is asked of it when it is submitted: what it returns is written in the dialog, which
    /// stays open; when it returns null the dialog closes with the answer.
    /// </summary>
    public static async Task<string?> Prompt(Control owner, string title, string label = "", string initialText = "", string placeholder = "", string confirmText = "",
        Func<string, string?>? validate = null, bool closeOnBackdrop = true)
    {
        var (view, onEnter) = DialogViews.Prompt(title, label, initialText, placeholder, confirmText.Length > 0 ? confirmText : Text.Ok, validate);
        return await Show(owner, view, onEnter, closeOnBackdrop).Result as string;
    }

    /// <summary>Shows a message with one button, and awaits its closing.</summary>
    public static async Task Message(Control owner, string title, string message = "", string okText = "", bool closeOnBackdrop = true)
    {
        var (view, onEnter) = DialogViews.Message(title, message, okText.Length > 0 ? okText : Text.Ok);
        await Show(owner, view, onEnter, closeOnBackdrop).Result;
    }

    /// <summary>
    /// Shows <paramref name="content"/> over the window <paramref name="owner"/> is in, modally, until the session is
    /// closed. A pointer released on the dimming area around it dismisses it — the answer is then null — unless
    /// <paramref name="closeOnBackdrop"/> is false. The owner has to be shown in a window already.
    /// </summary>
    public static DialogSession Show(Control owner, Control content, bool closeOnBackdrop = true) => Show(owner, content, null, closeOnBackdrop);

    /// <summary>The same, with what Enter does: the built-in dialogs answer with it, a dialog of the application's does not.</summary>
    internal static DialogSession Show(Control owner, Control content, Action<DialogLayer>? onEnter, bool closeOnBackdrop = true)
        => new DialogLayer(content, closeOnBackdrop, onEnter).OpenOver(owner);

    /// <summary>How many dialogs lie over the window: the keys of a window with any are not its page's.</summary>
    internal static int OpenOver(TopLevel window) => window.GetValue(DialogLayer.OpenOn) is { } open ? open.Count : 0;

    /// <summary>True while a dialog lies over the window <paramref name="of"/> is in.</summary>
    public static bool IsOpen(Visual of) => TopLevel.GetTopLevel(of) is { } window && OpenOver(window) > 0;
}

/// <summary>A dialog that is shown: what it shows, what it answers, and how to end it.</summary>
public sealed class DialogSession
{
    private readonly DialogLayer _layer;

    internal DialogSession(DialogLayer layer) => _layer = layer;

    /// <summary>What was shown.</summary>
    public Control Content => _layer.Content;

    /// <summary>True until the dialog is closed.</summary>
    public bool IsOpen => !_layer.Answer.IsCompleted;

    /// <summary>
    /// Completes when the dialog closes: with what <see cref="Close"/> was given, or null where it was dismissed
    /// (Escape, the dimming area).
    /// </summary>
    public Task<object?> Result => _layer.Answer;

    public void Close(object? result = null) => _layer.Close(result);
}

/// <summary>
/// The face the runtime gives a dialog: a dark box on a dimmed page. Every part carries a class —
/// <c>dialog-backdrop</c>, <c>dialog-box</c>, <c>dialog-title</c>, <c>dialog-message</c>, <c>dialog-label</c>,
/// <c>dialog-input</c>, <c>dialog-error</c>, <c>dialog-confirm</c>, <c>dialog-cancel</c>, and <c>danger</c> on a
/// confirming button for what cannot be taken back — and the face is given below the styles (<see cref="Of"/>): a rule
/// of a style sheet on one of them says what the part looks like from then on.
/// </summary>
internal static class DialogFace
{
    internal static readonly IBrush Dim = new SolidColorBrush(Color.Parse("#99000000"));
    internal static readonly IBrush Box = new SolidColorBrush(Color.Parse("#1E293B"));
    internal static readonly IBrush Edge = new SolidColorBrush(Color.Parse("#334155"));
    internal static readonly IBrush Bright = new SolidColorBrush(Color.Parse("#F8FAFC"));
    internal static readonly IBrush Body = new SolidColorBrush(Color.Parse("#CBD5E1"));
    internal static readonly IBrush Hint = new SolidColorBrush(Color.Parse("#94A3B8"));
    internal static readonly IBrush Wrong = new SolidColorBrush(Color.Parse("#F87171"));
    internal static readonly IBrush Danger = new SolidColorBrush(Color.Parse("#DC2626"));

    /// <summary>
    /// Gives a part a face to start from, one a rule of a style sheet can change: a value set in the usual way lies
    /// above every rule, this one lies below them.
    /// </summary>
    internal static void Of<T>(Control part, StyledProperty<T> property, T value) => part.SetValue(property, value, BindingPriority.Template);
}

/// <summary>
/// One modal dialog as it lies over a window: the dimming area, the box in the middle of it with the content, and the
/// answer it is waiting to give. The topmost one takes Escape and Enter for the window, and gives the focus back to
/// what had it once the last one closes.
/// </summary>
internal sealed class DialogLayer : Panel
{
    internal static readonly AttachedProperty<List<DialogLayer>?> OpenOn = AvaloniaProperty.RegisterAttached<DialogLayer, TopLevel, List<DialogLayer>?>("ArazorOpenDialogs");

    private readonly TaskCompletionSource<object?> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Control _content;
    private readonly bool _closeOnBackdrop;
    private readonly Action<DialogLayer>? _onEnter;
    private Control? _focusBefore;
    private TopLevel? _window;

    public DialogLayer(Control content, bool closeOnBackdrop, Action<DialogLayer>? onEnter)
    {
        _content = content;
        _closeOnBackdrop = closeOnBackdrop;
        _onEnter = onEnter;
        // Tab goes round inside the dialog: what lies behind is not reached by the keyboard.
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);

        // The dimming area: it covers the window, and what is released on it — on it and not on the box — dismisses.
        var backdrop = new Border { Classes = { "dialog-backdrop" } };
        DialogFace.Of(backdrop, Border.BackgroundProperty, DialogFace.Dim);
        backdrop.PointerReleased += (_, e) =>
        {
            if (_closeOnBackdrop && ReferenceEquals(e.Source, backdrop)) Close(null);
        };

        // The box in the middle, with the content in it.
        var box = new Border { Classes = { "dialog-box" }, Child = content };
        DialogFace.Of(box, Border.BackgroundProperty, DialogFace.Box);
        DialogFace.Of(box, Border.BorderBrushProperty, DialogFace.Edge);
        DialogFace.Of(box, Border.BorderThicknessProperty, new Thickness(1));
        DialogFace.Of(box, Border.CornerRadiusProperty, new CornerRadius(12));
        DialogFace.Of(box, Decorator.PaddingProperty, new Thickness(20));
        DialogFace.Of(box, Layoutable.MinWidthProperty, 320.0);
        DialogFace.Of(box, Layoutable.MaxWidthProperty, 560.0);
        DialogFace.Of(box, Layoutable.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        DialogFace.Of(box, Layoutable.VerticalAlignmentProperty, VerticalAlignment.Center);

        Children.Add(backdrop);
        Children.Add(box);
    }

    public Control Content => _content;

    public Task<object?> Answer => _answer.Task;

    /// <summary>
    /// The layer it lies in is a canvas, which gives a child the size the child asks for and none of its own. The
    /// layer asks for all there is: the dimming area covers the window, whatever the size of the box in the middle and
    /// of the window.
    /// </summary>
    protected override Size MeasureOverride(Size availableSize)
    {
        var wanted = base.MeasureOverride(availableSize);
        return new Size(
            double.IsInfinity(availableSize.Width) ? wanted.Width : System.Math.Max(wanted.Width, availableSize.Width),
            double.IsInfinity(availableSize.Height) ? wanted.Height : System.Math.Max(wanted.Height, availableSize.Height));
    }

    /// <summary>Lies over the window the owner is in, above the dialogs that are there already.</summary>
    public DialogSession OpenOver(Control owner)
    {
        if (AdornerLayer.GetAdornerLayer(owner) is not { } adorners || TopLevel.GetTopLevel(owner) is not { } window)
            throw new InvalidOperationException("A dialog is shown over the window its owner is in: show the owner first.");
        _window = window;
        var open = window.GetValue(OpenOn);
        if (open == null) window.SetValue(OpenOn, open = new List<DialogLayer>());
        open.Add(this);
        _focusBefore = window.FocusManager?.GetFocusedElement() as Control;
        // Asked of the window first, before the page gets the key: only the dialog that lies on top answers.
        window.AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        // Not told what it adorns: an adorner of the window itself is drawn by nobody and reached by no pointer. The
        // layer covers the window by asking for all the room it is given (see MeasureOverride).
        adorners.Children.Add(this);
        // The focus goes into the dialog once it is shown: a control has no size until it is laid out, and only what
        // has a size can be focused.
        if (FirstFocusable(_content) is { } first) global::Arazor.Runtime.ArazorRuntime.FocusWhenShown(first);
        return new DialogSession(this);
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (_window == null || _window.GetValue(OpenOn) is not { } open || open[^1] != this || e.Handled) return;
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close(null);
        }
        else if (e.Key == Key.Enter && _onEnter is { } enter)
        {
            e.Handled = true;
            enter(this);
        }
    }

    public void Close(object? result)
    {
        if (_answer.Task.IsCompleted) return;
        if (_window is { } window)
        {
            window.RemoveHandler(KeyDownEvent, OnKey);
            var open = window.GetValue(OpenOn);
            open?.Remove(this);
            (Parent as Panel)?.Children?.Remove(this);
            // A dialog of the application's that is closed is out of the tree for good: its component is let go of, as
            // one taken out of a page is, so that what it started is stopped and it is not shown again.
            (_content as Arazor.Runtime.ArazorComponent)?.Dispose();
            // The focus goes back to what had it when the last dialog closes, not between two.
            if (open is { Count: 0 }) _focusBefore?.Focus();
        }
        _answer.TrySetResult(result);
    }

    /// <summary>The first control in the dialog that takes the focus: what is typed into, else what is clicked.</summary>
    private static Control? FirstFocusable(Control content)
    {
        foreach (var descendant in Descendants(content))
        {
            if (descendant is TextBox box) return box;
        }
        foreach (var descendant in Descendants(content))
        {
            if (descendant is Button button) return button;
        }
        return null;
    }

    private static IEnumerable<Control> Descendants(Control root)
    {
        if (root is not ILogical logical) yield break;
        foreach (var child in logical.LogicalChildren.OfType<Control>())
        {
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }
}
