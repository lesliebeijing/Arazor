#if ARAZOR_HEADLESS_CHECK
using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Skia;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Arazor.Demo.Bench;
using Arazor.Demo.Models;
using Arazor.Runtime;

namespace Arazor.Demo;

/// <summary>
/// What a list costs, written with <c>@foreach</c> and with <c>@template</c>: the time to the first frame, the
/// controls it brings, and what stays in memory. "Arazor.Demo --bench-lists", in a build published with
/// -p:ArazorHeadlessCheck=true.
///
/// Both writings show the same row, a CheckBox bound to its item: Bench/ForeachRows.arazor and
/// Bench/TemplateRows.arazor. For scale, the same CheckBoxes are put on a page without Arazor.
/// The items are made before the clock starts: what is measured is the page, not the data.
/// </summary>
internal static class ListBench
{
    private const int Runs = 15;
    private const int WarmUps = 2;

    // The window of the demo is 600 by 680.
    private const int PageWidth = 600;
    private const int PageHeight = 680;

    private enum Kind { CheckBox, Foreach, Template }

    // The window of the run before. A window that was closed is let go in a later pass of the dispatcher: it has to
    // be gone before the next run is measured, or it would pass for memory the next run does not need.
    private static WeakReference<Window>? _previous;

    public static int Run()
    {
        Console.WriteLine("Arazor list bench (headless, real Skia)");
        AppBuilder.Configure<App>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .UseSkia()
            .SetupWithoutStarting();
        Console.WriteLine($"  runtime:       {RuntimeInformation.FrameworkDescription}; dynamic code: {RuntimeFeature.IsDynamicCodeSupported}");
        Console.WriteLine($"  to first frame: build + layout + first render of the list in a {PageWidth} by {PageHeight} window; the median of {Runs} runs after {WarmUps} warm-ups");
        Console.WriteLine("  controls:      in the visual tree of the page, the parts of the templates of the controls included");
        Console.WriteLine("  retained:      what the list keeps once it is shown, after a collection, less the same page with no rows");
        Console.WriteLine("  per row:       retained, by the rows that have controls");
        Console.WriteLine();
        Console.WriteLine($"  {"writing",-10} {"items",9} {"to first frame",16} {"controls",10} {"retained",13} {"per row",10} {"rows w/ controls",17}");

        foreach (var count in new[] { 1_000, 10_000, 100_000 })
        {
            // 100,000 CheckBoxes on a page are about a gigabyte: at what 10,000 take, their first frame is half a
            // minute. Not made 17 times over for a number that is said all the same.
            if (count <= 10_000) Line("CheckBox", count, Kind.CheckBox);
            if (count <= 10_000) Line("@foreach", count, Kind.Foreach);
            Line("@template", count, Kind.Template);
        }
        return 0;
    }

    private static void Line(string writing, int count, Kind kind)
    {
        var full = Measure(kind, count);
        var empty = Measure(kind, 0);
        // By the rows that have controls: with @template a row costs about what it costs in the other writings, only
        // there are few of them.
        var perRow = (Median(full.Retained) - Median(empty.Retained)) / (double)Math.Max(full.Rows[0], 1);
        Console.WriteLine($"  {writing,-10} {count,9:N0} {Median(full.ToFrame),11:F1} ms {full.Controls[0],10:N0} " +
                          $"{Median(full.Retained) / 1024d / 1024d,9:F2} MB {perRow,10:N0} {full.Rows[0],17:N0}");
    }

    private sealed record Samples(double[] ToFrame, int[] Controls, long[] Retained, int[] Rows);

    private static Samples Measure(Kind kind, int count)
    {
        for (var i = 0; i < WarmUps; i++) Once(kind, count);
        var runs = Enumerable.Range(0, Runs).Select(_ => Once(kind, count)).ToArray();
        return new Samples(runs.Select(run => run.ToFrame).ToArray(), runs.Select(run => run.Controls).ToArray(),
            runs.Select(run => run.Retained).ToArray(), runs.Select(run => run.Rows).ToArray());
    }

    private readonly record struct Sample(double ToFrame, int Controls, long Retained, int Rows);

    /// <summary>
    /// One page of <paramref name="count"/> rows, shown once. Not inlined: nothing of it is to stay reachable from
    /// the frame of the caller while the memory of another run is measured.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Sample Once(Kind kind, int count)
    {
        Gone();
        var items = Items(count);
        var before = Kept(); // taken after the items: they are the same for every writing, and are not what is measured
        var watch = Stopwatch.StartNew();
        Control page = kind switch
        {
            Kind.CheckBox => CheckBoxes(items),
            Kind.Foreach => new ForeachRows { Items = items },
            _ => new TemplateRows { Items = items },
        };
        var window = new Window { Width = PageWidth, Height = PageHeight, Content = page };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
        var toFrame = watch.Elapsed.TotalMilliseconds;

        var controls = 1 + page.GetVisualDescendants().Count(); // the page and everything under it
        var retained = Kept() - before;
        var rows = kind == Kind.Template ? ((TemplateRows)page).LiveRows : count;
        window.Close();
        (page as ArazorComponent)?.Dispose();
        _previous = new(window);
        return new Sample(toFrame, controls, retained, rows);
    }

    /// <summary>The same CheckBoxes with nothing of Arazor in them: what a control of Avalonia keeps, for scale.</summary>
    private static StackPanel CheckBoxes(ReactiveList<TodoItem> items)
    {
        var panel = new StackPanel();
        for (var i = 0; i < items.Count; i++) panel.Children.Add(new CheckBox { Content = items[i].Title });
        return panel;
    }

    /// <summary>
    /// Gives the dispatcher a pass for the page of the run before, until that is collected. Not inlined, and the
    /// page never gets further than the frame of <see cref="IsCollected"/>: a frame with the page on its stack would
    /// be what keeps it.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool PageBeforeIsGone()
    {
        for (var passes = 0; _previous is not null && passes < 20; passes++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
            Kept();
            if (IsCollected(_previous)) return true;
        }
        return _previous is null;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool IsCollected(WeakReference<Window> previous) => !previous.TryGetTarget(out _);

    private static void Gone()
    {
        if (!PageBeforeIsGone())
            Console.WriteLine("  (the page of the run before is still alive after 20 passes: what follows is measured with it)");
    }

    private static ReactiveList<TodoItem> Items(int count)
        => new(Enumerable.Range(1, count).Select(i => new TodoItem(i, $"第 {i:N0} 行", i % 10 == 0)));

    /// <summary>
    /// What the managed heap holds: everything unreachable has gone, the heap is compacted, and the space that is
    /// merely left over inside it is not counted. Counted as it is, that space would grow with every run.
    /// </summary>
    private static long Kept()
    {
        Collect();
        GC.WaitForPendingFinalizers();
        Collect();
        var memory = GC.GetGCMemoryInfo();
        return memory.HeapSizeBytes - memory.FragmentedBytes;
    }

    private static void Collect() => GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);

    private static double Median(double[] values)
    {
        Array.Sort(values);
        return values[values.Length / 2];
    }

    private static long Median(long[] values)
    {
        Array.Sort(values);
        return values[values.Length / 2];
    }
}
#endif
