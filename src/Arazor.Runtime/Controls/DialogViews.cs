using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace Arazor.Controls;

/// <summary>
/// The built-in dialogs as they are laid out: a title, what is said, what is typed into, buttons. Their face is given
/// by <see cref="DialogFace"/>, below the styles, and every part has a class (see <see cref="DialogFace"/>), so that a
/// rule of a style sheet can restyle them.
/// </summary>
internal static class DialogViews
{
    public static (Control View, Action<DialogLayer> OnEnter) Confirm(string title, string message, string confirmText, string cancelText, bool danger)
    {
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(Title(title));
        if (message.Length > 0) panel.Children.Add(BodyOf(message));
        var confirm = new Button { Content = confirmText, Classes = { "dialog-confirm" } };
        DialogFace.Of(confirm, Layoutable.MinWidthProperty, 72.0);
        if (danger)
        {
            confirm.Classes.Add("danger");
            DialogFace.Of(confirm, Button.BackgroundProperty, DialogFace.Danger);
            DialogFace.Of(confirm, Button.ForegroundProperty, Brushes.White);
        }
        panel.Children.Add(Buttons(cancelText, confirm));
        confirm.Click += (_, _) => confirm.DialogLayer()?.Close(true);
        return (panel, layer => layer.Close(true));
    }

    public static (Control View, Action<DialogLayer> OnEnter) Prompt(string title, string label, string initialText, string placeholder, string confirmText, Func<string, string?>? validate)
    {
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(Title(title));
        if (label.Length > 0)
        {
            var said = new TextBlock { Text = label, Classes = { "dialog-label" } };
            DialogFace.Of(said, TextBlock.TextWrappingProperty, TextWrapping.Wrap);
            DialogFace.Of(said, TextBlock.ForegroundProperty, DialogFace.Hint);
            panel.Children.Add(said);
        }
        var box = new TextBox { Text = initialText, PlaceholderText = placeholder, Classes = { "dialog-input" } };
        DialogFace.Of(box, Layoutable.MinWidthProperty, 320.0);
        var wrong = new TextBlock { Classes = { "dialog-error" }, IsVisible = false };
        DialogFace.Of(wrong, TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        DialogFace.Of(wrong, TextBlock.ForegroundProperty, DialogFace.Wrong);
        panel.Children.Add(box);
        panel.Children.Add(wrong);
        var confirm = new Button { Content = confirmText, Classes = { "dialog-confirm" } };
        DialogFace.Of(confirm, Layoutable.MinWidthProperty, 72.0);
        panel.Children.Add(Buttons(Dialog.Text.Cancel, confirm));

        void Submit(DialogLayer layer)
        {
            if (validate == null || validate(box.Text) is not { } problem)
            {
                layer.Close(box.Text);
                return;
            }
            wrong.Text = problem;
            wrong.IsVisible = true;
        }
        confirm.Click += (_, _) =>
        {
            if (confirm.DialogLayer() is { } layer) Submit(layer);
        };
        return (panel, Submit);
    }

    public static (Control View, Action<DialogLayer> OnEnter) Message(string title, string message, string okText)
    {
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(Title(title));
        if (message.Length > 0) panel.Children.Add(BodyOf(message));
        var ok = new Button { Content = okText, Classes = { "dialog-confirm" } };
        DialogFace.Of(ok, Layoutable.MinWidthProperty, 72.0);
        panel.Children.Add(Buttons(null, ok));
        ok.Click += (_, _) => ok.DialogLayer()?.Close(true);
        return (panel, layer => layer.Close(true));
    }

    private static TextBlock Title(string text)
    {
        var title = new TextBlock { Text = text, Classes = { "dialog-title" } };
        DialogFace.Of(title, TextBlock.FontSizeProperty, 16.0);
        DialogFace.Of(title, TextBlock.FontWeightProperty, FontWeight.Bold);
        DialogFace.Of(title, TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        DialogFace.Of(title, TextBlock.ForegroundProperty, DialogFace.Bright);
        return title;
    }

    private static TextBlock BodyOf(string text)
    {
        var body = new TextBlock { Text = text, Classes = { "dialog-message" } };
        DialogFace.Of(body, TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        DialogFace.Of(body, TextBlock.ForegroundProperty, DialogFace.Body);
        return body;
    }

    /// <summary>The buttons of a dialog, the cancelling one on the left; nothing where there is none.</summary>
    private static StackPanel Buttons(string? cancelText, Button confirm)
    {
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        if (cancelText != null)
        {
            var cancel = new Button { Content = cancelText, Classes = { "dialog-cancel" } };
            DialogFace.Of(cancel, Layoutable.MinWidthProperty, 72.0);
            cancel.Click += (_, _) => cancel.DialogLayer()?.Close(null);
            buttons.Children.Add(cancel);
        }
        buttons.Children.Add(confirm);
        return buttons;
    }

    private static DialogLayer? DialogLayer(this Control control) => control.FindAncestorOfType<DialogLayer>();
}
