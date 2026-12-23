using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;

namespace Arazor.Runtime.Diagnostics;

/// <summary>
/// A small development window over <see cref="EffectTrace"/>: every recent effect run as one line (what
/// <see cref="Rx.Explain(EffectRun)"/> says about it), newest first, with a count and a button that empties the list.
/// It starts the trace if it was not started and stops it again when the window closes; a running application can
/// of course use <see cref="EffectTrace"/> without this window.
/// </summary>
public static class DevTools
{
    /// <summary>Opens the window owned by <paramref name="owner"/> (which has to be shown).</summary>
    public static Window Show(Window owner)
    {
        if (owner == null) throw new ArgumentNullException(nameof(owner));
        var started = !EffectTrace.IsStarted;
        if (started) EffectTrace.Start(500);

        var list = new ListBox { Height = 420, Width = 720 };
        var count = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        var clear = new Button { Content = "清空" };
        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        toolbar.Children.Add(count);
        toolbar.Children.Add(clear);
        var dock = new DockPanel();
        DockPanel.SetDock(toolbar, Dock.Top);
        dock.Children.Add(toolbar);
        dock.Children.Add(list);

        var window = new Window { Title = "Arazor DevTools — effect runs", Width = 760, Height = 520, Content = dock };

        void ShowCount() => count.Text = list.ItemCount + " 次运行（最近 " + EffectTrace.Capacity + " 次）";
        var initial = EffectTrace.Snapshot();
        for (var i = initial.Length - 1; i >= 0; i--) list.Items.Add(initial[i].Explanation);
        ShowCount();

        Action<EffectTraceEntry> onRun = entry => Dispatcher.UIThread.Post(() =>
        {
            list.Items.Insert(0, entry.Explanation);
            while (list.ItemCount > EffectTrace.Capacity) list.Items.RemoveAt(list.ItemCount - 1);
            ShowCount();
        });
        EffectTrace.Recorded += onRun;
        clear.Click += (_, _) =>
        {
            EffectTrace.Clear();
            list.Items.Clear();
            ShowCount();
        };
        window.Closed += (_, _) =>
        {
            EffectTrace.Recorded -= onRun;
            if (started) EffectTrace.Stop();
        };
        window.Show(owner);
        return window;
    }
}
