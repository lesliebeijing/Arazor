using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;

namespace Arazor.Runtime.Diagnostics;

/// <summary>
/// A small development window over <see cref="EffectTrace"/>: every recent effect run as one line with how long it
/// took, newest first, with a filter over the text, a pause of the list, a count and a button that empties the list.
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

        var filter = new TextBox { Width = 260, PlaceholderText = "按效果名或原因过滤" };
        var pause = new CheckBox { Content = "暂停" };
        var count = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        var clear = new Button { Content = "清空" };
        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        toolbar.Children.Add(filter);
        toolbar.Children.Add(pause);
        toolbar.Children.Add(count);
        toolbar.Children.Add(clear);
        var list = new ListBox { Height = 420, Width = 760 };
        var dock = new DockPanel();
        DockPanel.SetDock(toolbar, Dock.Top);
        dock.Children.Add(toolbar);
        dock.Children.Add(list);

        var window = new Window { Title = "Arazor DevTools — effect runs", Width = 800, Height = 520, Content = dock };

        void Rebuild()
        {
            list.Items.Clear();
            var all = EffectTrace.Snapshot();
            var text = filter.Text ?? string.Empty;
            var shown = 0;
            for (var i = all.Length - 1; i >= 0; i--)
            {
                var entry = all[i];
                if (text.Length > 0 && entry.Explanation.IndexOf(text, StringComparison.OrdinalIgnoreCase) < 0) continue;
                list.Items.Add(Line(entry));
                shown++;
            }
            count.Text = shown + " / " + all.Length + " 次（最近 " + EffectTrace.Capacity + " 次）";
        }

        Rebuild();
        Action<EffectTraceEntry> onRun = _ => Dispatcher.UIThread.Post(() =>
        {
            if (pause.IsChecked != true) Rebuild();
        });
        EffectTrace.Recorded += onRun;
        filter.TextChanged += (_, _) => Rebuild();
        pause.IsCheckedChanged += (_, _) => { if (pause.IsChecked != true) Rebuild(); };
        clear.Click += (_, _) =>
        {
            EffectTrace.Clear();
            Rebuild();
        };
        window.Closed += (_, _) =>
        {
            EffectTrace.Recorded -= onRun;
            if (started) EffectTrace.Stop();
        };
        window.Show(owner);
        return window;
    }

    private static string Line(EffectTraceEntry entry)
        => entry.Explanation + "  [" + entry.Run.ElapsedMilliseconds.ToString("0.0", CultureInfo.InvariantCulture) + " ms]";
}
