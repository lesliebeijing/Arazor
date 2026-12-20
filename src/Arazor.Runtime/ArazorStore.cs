using System;

namespace Arazor.Runtime;

/// <summary>
/// Base class of a store: a <c>.arazor</c> file with a <c>@code</c> block and no markup. The generator makes of it a
/// class with state, computed values and effects, and no view; the logic that the view shows the state of lives there,
/// and a test can make one and use it with no window at all.
/// </summary>
/// <remarks>
/// The scope of a store is bound to no thread: an effect of the store runs where its state is written, before that
/// write returns. A view that reads the store's state is tracked by the view's own scope, and follows it on the UI
/// thread. Whoever makes a store disposes of it — a component hands the ones it made to its scope
/// (<c>Scope.Own(store)</c> in <c>OnInit</c>), an application-wide one is never disposed of. A store that holds other
/// stores lets go of them in <see cref="OnDispose"/>.
/// </remarks>
public abstract class ArazorStore : IDisposable
{
    private bool _disposed;

    /// <summary>Owns every effect and computed of this store: they stop observing what they read when it is disposed of.</summary>
    public ReactiveScope Scope { get; private set; } = new();

    protected ArazorStore()
    {
        OnInit();
        __effects();
    }

    /// <summary>Called at the end of the constructor (state signals are initialised), before the <c>[Effect]</c> methods start.</summary>
    protected virtual void OnInit()
    {
    }

    /// <summary>
    /// Starts the <c>[Effect]</c> methods of the file with the scope. The generator writes it; a store written by hand
    /// in C# overrides it the same way (<c>Scope.Effect(Observe);</c>).
    /// </summary>
    protected virtual void __effects()
    {
    }

    /// <summary>Called when the store is disposed of, before its scope is let go of.</summary>
    protected virtual void OnDispose()
    {
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            // What was handed the scope's token is told first: it must not go on using what OnDispose lets go of below.
            Scope.Cancel();
            OnDispose();
        }
        finally
        {
            Scope.Dispose();
        }
    }
}
