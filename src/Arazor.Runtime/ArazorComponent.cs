using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Arazor.Runtime;

/// <summary>
/// Base class of every Arazor component (generated from a <c>.arazor</c> file).
/// The control tree is built once, lazily, when the component joins a styled visual tree.
/// </summary>
public abstract class ArazorComponent : ContentControl, IDisposable
{
    private bool _built;
    private bool _disposed;

    /// <summary>Owns every effect, computed and slot created by this component.</summary>
    public ReactiveScope Scope { get; } = new();

    /// <summary>True once the component has been attached to a visual tree.</summary>
    public bool IsMounted { get; private set; }

    protected ArazorComponent()
    {
        // The effects of the component change its controls: whatever thread writes its state, they run here.
        Scope.UseUiThread();
        OnInit();
    }

    /// <summary>Builds the control tree. Implemented by the Arazor source generator.</summary>
    protected abstract Control Build();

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

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        // Parameters have been assigned by now; build the tree once, on first attach.
        if (!_built && !_disposed)
        {
            try
            {
                var content = Build();
                _built = true;
                Content = content;
                Scope.RunPending();
            }
            catch (Exception ex)
            {
                // A half-built tree must not survive: its effects would stay subscribed to the state.
                _built = true;
                Scope.Dispose();
                Content = new TextBlock
                {
                    Text = "[Arazor] " + GetType().Name + " could not be built: " + ex.Message,
                    TextWrapping = TextWrapping.Wrap,
                };
                if (Rx.OnError is { } handler) handler(ex);
                else throw;
            }
        }

        base.OnAttachedToVisualTree(e);
        if (IsMounted) return;
        IsMounted = true;
        OnMount();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        GC.SuppressFinalize(this);
        try
        {
            if (IsMounted) OnUnmount();
        }
        finally
        {
            Scope.Dispose();
        }
    }
}
