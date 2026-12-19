using System;
using Avalonia.Threading;

namespace Arazor.Runtime;

/// <summary>
/// Avalonia's UI thread as the reactive core sees it. The effects of a component change its controls, which only
/// that thread may touch: <see cref="ArazorComponent"/> binds its scope to this one, and the core (<see cref="Rx"/>)
/// asks the <see cref="IReactiveDispatcher"/> of it only. It knows no UI framework, and runs without one in a plain
/// console or a test.
/// </summary>
internal sealed class UiDispatcher : IReactiveDispatcher
{
    private UiDispatcher()
    {
    }

    /// <summary>There is one UI thread, so there is one of this.</summary>
    public static readonly UiDispatcher Instance = new();

    public bool CheckAccess() => Dispatcher.UIThread.CheckAccess();

    public void Post(Action action) => Dispatcher.UIThread.Post(action);
}
