using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Arazor.Controls;

/// <summary>What a toast says by its look: it is enough to tell the four kinds apart without colour too.</summary>
public enum ToastKind { Info, Success, Warning, Error }

/// <summary>A toast that is shown: what it shows, and how to close it before its time.</summary>
public sealed class ToastSession
{
    private readonly ToastLayer _layer;
    private readonly DispatcherTimer? _timer;

    internal ToastSession(ToastLayer layer, Control content, DispatcherTimer? timer)
    {
        _layer = layer;
        Content = content;
        _timer = timer;
        IsOpen = true;
    }

    /// <summary>The border the toast is: its classes are <c>toast</c> and <c>toast-{kind}</c>.</summary>
    public Control Content { get; }

    /// <summary>True until it is closed, by <see cref="Close"/> or its timer.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>Closes the toast now, and stops its timer.</summary>
    public void Close()
    {
        if (!IsOpen) return;
        IsOpen = false;
        _timer?.Stop();
        _layer.Close(this);
    }

    internal void Closed()
    {
        IsOpen = false;
        _timer?.Stop();
    }
}

/// <summary>
/// Short non-modal messages at the bottom of a window: <c>Toast.Show(this, "Saved", ToastKind.Success)</c>. It lies
/// in the adorner layer over the window, does not take the pointer, stacks with others, and closes after three
/// seconds unless another time (or <see cref="TimeSpan.Zero"/>, for one that waits for <see cref="ToastSession.Close"/>)
/// is given. Every part has a class — <c>toast</c>, <c>toast-info</c> / <c>toast-success</c> / <c>toast-warning</c> /
/// <c>toast-error</c>, <c>toast-message</c> — and its default face is below the styles, so a style sheet can change it.
/// A toast is a live region: polite, or assertive for an error, with the message as its accessible name.
/// </summary>
public static class Toast
{
    /// <summary>Shows a message over the window <paramref name="owner"/> is in; <paramref name="duration"/> null is three seconds.</summary>
    public static ToastSession Show(Control owner, string message, ToastKind kind = ToastKind.Info, TimeSpan? duration = null)
    {
        if (owner == null) throw new ArgumentNullException(nameof(owner));
        if (message == null) throw new ArgumentNullException(nameof(message));
        return ToastLayer.Over(owner).Add(message, kind, duration ?? TimeSpan.FromSeconds(3));
    }
}

internal sealed class ToastLayer : Panel
{
    private static readonly AttachedProperty<ToastLayer?> HostOn = AvaloniaProperty.RegisterAttached<ToastLayer, TopLevel, ToastLayer?>("ArazorToasts");

    private static readonly IBrush SuccessEdge = new SolidColorBrush(Color.Parse("#22C55E"));
    private static readonly IBrush WarningEdge = new SolidColorBrush(Color.Parse("#F59E0B"));

    private readonly TopLevel _window;
    private readonly StackPanel _stack = new() { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(16) };
    private readonly List<ToastSession> _sessions = new();
    private bool _detached;

    private ToastLayer(TopLevel window)
    {
        _window = window;
        IsHitTestVisible = false;
        Children.Add(_stack);
    }

    public static ToastLayer Over(Control owner)
    {
        if (AdornerLayer.GetAdornerLayer(owner) is not { } adorners || TopLevel.GetTopLevel(owner) is not { } window)
            throw new InvalidOperationException("A toast is shown over the window its owner is in: show the owner first.");
        if (window.GetValue(HostOn) is { } host) return host;
        var layer = new ToastLayer(window);
        window.SetValue(HostOn, layer);
        window.Closed += layer.WindowClosed;
        adorners.Children.Add(layer);
        return layer;
    }

    public ToastSession Add(string message, ToastKind kind, TimeSpan duration)
    {
        var toast = new Border { Classes = { "toast", "toast-" + kind.ToString().ToLowerInvariant() } };
        DialogFace.Of(toast, Border.BackgroundProperty, DialogFace.Box);
        DialogFace.Of(toast, Border.BorderBrushProperty, kind switch
        {
            ToastKind.Error => DialogFace.Danger,
            ToastKind.Warning => WarningEdge,
            ToastKind.Success => SuccessEdge,
            _ => DialogFace.Edge,
        });
        DialogFace.Of(toast, Border.BorderThicknessProperty, new Thickness(1));
        DialogFace.Of(toast, Border.CornerRadiusProperty, new CornerRadius(8));
        DialogFace.Of(toast, Decorator.PaddingProperty, new Thickness(14, 10));
        DialogFace.Of(toast, Layoutable.MaxWidthProperty, 480.0);

        var text = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Classes = { "toast-message" } };
        DialogFace.Of(text, TextBlock.ForegroundProperty, DialogFace.Bright);
        toast.Child = text;
        AutomationProperties.SetLiveSetting(toast, kind == ToastKind.Error ? AutomationLiveSetting.Assertive : AutomationLiveSetting.Polite);
        AutomationProperties.SetName(toast, message);

        DispatcherTimer? timer = null;
        ToastSession? session = null;
        if (duration > TimeSpan.Zero)
        {
            timer = new DispatcherTimer { Interval = duration };
            timer.Tick += (_, _) => session?.Close();
            timer.Start();
        }
        session = new ToastSession(this, toast, timer);
        _sessions.Add(session);
        _stack.Children.Add(toast);
        return session;
    }

    internal void Close(ToastSession session)
    {
        if (!_sessions.Remove(session)) return;
        _stack.Children.Remove(session.Content);
        session.Closed();
        if (_sessions.Count == 0) Detach();
    }

    private void WindowClosed(object? sender, EventArgs e)
    {
        foreach (var session in _sessions.ToArray()) session.Close();
    }

    private void Detach()
    {
        if (_detached) return;
        _detached = true;
        _window.Closed -= WindowClosed;
        _window.SetValue(HostOn, null);
        (Parent as Panel)?.Children.Remove(this);
    }

    /// <summary>The adorner layer's canvas gives a child the size it asks for; this one asks for the whole window.</summary>
    protected override Size MeasureOverride(Size availableSize)
    {
        var wanted = base.MeasureOverride(availableSize);
        return new Size(
            double.IsInfinity(availableSize.Width) ? wanted.Width : Math.Max(wanted.Width, availableSize.Width),
            double.IsInfinity(availableSize.Height) ? wanted.Height : Math.Max(wanted.Height, availableSize.Height));
    }
}
