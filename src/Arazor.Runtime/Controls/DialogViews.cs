using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace Arazor.Controls;

/// <summary>
/// The built-in dialogs as they are laid out: a title, a message, buttons. They take their face from the Fluent theme
/// of the application like any control, with a few properties of their own for the dark page of the demo; every part
/// has a class (<c>dialog-title</c>, <c>dialog-message</c>, <c>dialog-input</c>, <c>dialog-error</c>,
/// <c>dialog-confirm</c>, <c>dialog-cancel</c>), so that a style sheet can restyle them.
/// </summary>
internal static class DialogViews
{
    private static readonly IBrush Bright = new SolidColorBrush(Color.Parse("#F8FAFC"));
    private static readonly IBrush Body = new SolidColorBrush(Color.Parse("#CBD5E1"));
    private static readonly IBrush Hint = new SolidColorBrush(Color.Parse("#94A3B8"));
    private static readonly IBrush Wrong = new SolidColorBrush(Color.Parse("#F87171"));
    private static readonly IBrush Danger = new SolidColorBrush(Color.Parse("#DC2626"));

    public static (Control View, Action<DialogLayer> OnEnter) Confirm(string title, string message, string confirmText, string cancelText, bool danger)
    {
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(Title(title));
        if (message.Length > 0) panel.Children.Add(BodyOf(message));
        var confirm = new Button { Content = confirmText, MinWidth = 72 };
        confirm.Classes.Add("dialog-confirm");
        if (danger)
        {
            confirm.Classes.Add("danger");
            confirm.Background = Danger;
            confirm.Foreground = Brushes.White;
        }
        panel.Children.Add(Buttons(cancelText, confirm));
        confirm.Click += (_, _) => confirm.DialogLayer()?.Close(true);
        return (panel, layer => layer.Close(true));
    }

    public static (Control View, Action<DialogLayer> OnEnter) Prompt(string title, string label, string initialText, string placeholder, string confirmText, Func<string, string?>? validate)
    {
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(Title(title));
        if (label.Length > 0) panel.Children.Add(new TextBlock { Text = label, Classes = { "dialog-message" }, Foreground = Hint });
        var box = new TextBox { Text = initialText, PlaceholderText = placeholder, MinWidth = 320, Classes = { "dialog-input" } };
        var wrong = new TextBlock { Classes = { "dialog-error" }, Foreground = Wrong, TextWrapping = TextWrapping.Wrap, IsVisible = false };
        panel.Children.Add(box);
        panel.Children.Add(wrong);
        var confirm = new Button { Content = confirmText, MinWidth = 72, Classes = { "dialog-confirm" } };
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
        var ok = new Button { Content = okText, MinWidth = 72, Classes = { "dialog-confirm" } };
        panel.Children.Add(Buttons(null, ok));
        ok.Click += (_, _) => ok.DialogLayer()?.Close(true);
        return (panel, layer => layer.Close(true));
    }

    private static TextBlock Title(string text) => new()
    {
        Text = text,
        FontSize = 16,
        FontWeight = FontWeight.Bold,
        Foreground = Bright,
        TextWrapping = TextWrapping.Wrap,
        Classes = { "dialog-title" },
    };

    private static TextBlock BodyOf(string text) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        Foreground = Body,
        Classes = { "dialog-message" },
    };

    /// <summary>The buttons of a dialog, the cancelling one on the left; nothing where there is none.</summary>
    private static StackPanel Buttons(string? cancelText, Button confirm)
    {
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        if (cancelText != null)
        {
            var cancel = new Button { Content = cancelText, MinWidth = 72, Classes = { "dialog-cancel" } };
            cancel.Click += (_, _) => cancel.DialogLayer()?.Close(null);
            buttons.Children.Add(cancel);
        }
        buttons.Children.Add(confirm);
        return buttons;
    }

    private static DialogLayer? DialogLayer(this Control control) => control.FindAncestorOfType<DialogLayer>();
}
