using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.LogicalTree;

namespace Arazor.Demo;

/// <summary>What the two UI checks share: finding controls in a tree and reporting expectations.</summary>
internal static class Check
{
    public static IEnumerable<ILogical> Descendants(ILogical root)
    {
        foreach (var child in root.LogicalChildren)
        {
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    public static T Find<T>(Control root, Func<T, bool>? predicate = null) where T : Control
        => Descendants(root).OfType<T>().First(control => predicate == null || predicate(control));

    /// <summary>In a window, visible all the way up, and laid out with a size: a page that is not shown fails this.</summary>
    public static bool OnScreen(Control control)
        => TopLevel.GetTopLevel(control) != null && control.IsEffectivelyVisible && control.Bounds.Width > 0 && control.Bounds.Height > 0;
}

/// <summary>The outcome of a check: one line per expectation, failed as soon as one of them is not met.</summary>
internal sealed class Report
{
    private int _failures;

    public bool Failed => _failures != 0;

    public void Expect(string name, bool ok, string detail = "")
    {
        if (!ok) _failures++;
        Console.WriteLine($"  [{(ok ? "PASS" : "FAIL")}] {name}{(ok ? "" : " — " + detail)}");
    }

    /// <summary>Something this run could not look at, said out loud so that it is not taken for a pass.</summary>
    public void Skip(string name, string why) => Console.WriteLine($"  [SKIP] {name}: {why}");
}
