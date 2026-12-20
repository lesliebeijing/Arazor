using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Arazor.Controls;
using Arazor.Demo.Components;
using static Arazor.Demo.Check;

namespace Arazor.Demo;

/// <summary>
/// Opens the real main window on the real desktop, that is through the platform backend, the compositor and the
/// fonts of the machine it runs on, drives the page, and closes the window again: "Arazor.Demo --check-window".
/// The headless check cannot stand in for it, as nothing there proves that a window appears on screen at all, so
/// this is what to run after downloading a package. It is in every build: nothing in it is needed beyond the app.
///
/// Mouse and keyboard events are delivered to the controls directly, because the public API of Avalonia offers no
/// way to feed input into a real window. Where the OS routes real mouse and keyboard input, and how an input
/// method behaves, are therefore not covered and stay a manual test.
/// </summary>
internal static class RealWindowCheck
{
    public static int Run()
    {
        Console.WriteLine("Arazor window check (a real window, on the real desktop)");
        Program.BuildAvaloniaApp().SetupWithoutStarting();

        var window = new MainWindow();
        var report = new Report();
        var frames = 0;
        var firstFrame = -1L;
        var exit = 1;
        using var stop = new CancellationTokenSource();

        // One frame is one callback: asking for the next one every time counts what the compositor draws.
        void Count(TimeSpan _)
        {
            if (++frames == 1) firstFrame = Program.SinceProcessEntry.ElapsedMilliseconds;
            window.RequestAnimationFrame(Count);
        }

        window.Opened += async (_, _) =>
        {
            try
            {
                await Steps(window, report, () => frames, () => firstFrame);
                exit = report.Failed ? 1 : 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"  EXCEPTION: {ex.Message}");
                exit = 1;
            }
            finally
            {
                if (window.IsVisible) window.Close();
                stop.Cancel();
            }
        };

        // Whatever goes wrong, the check ends by itself, having failed.
        DispatcherTimer.RunOnce(() =>
        {
            Console.WriteLine("  TIMEOUT after 30 s");
            if (window.IsVisible) window.Close();
            stop.Cancel();
        }, TimeSpan.FromSeconds(30));

        window.Show();
        window.RequestAnimationFrame(Count);
        Dispatcher.UIThread.MainLoop(stop.Token);
        Console.WriteLine($"  result: {(exit == 0 ? "OK" : "FAILED")}");
        return exit;
    }

    private static async Task Steps(Window window, Report report, Func<int> frames, Func<long> firstFrame)
    {
        var view = (MainView)window.Content!;
        var mouse = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true);

        // A layout pass comes with a later frame: give it time after anything that changes the page.
        Task Settle() => Task.Delay(150);

        // The OS made a window. Its handle is what the OS knows it by: an NSWindow on macOS, an HWND on Windows.
        var handle = window.TryGetPlatformHandle();
        Console.WriteLine($"  platform:      {window.PlatformImpl?.GetType().FullName}; {handle?.HandleDescriptor} 0x{handle?.Handle:X}; " +
                          $"scaling {window.RenderScaling}; client {window.ClientSize}, frame {window.FrameSize}");
        report.Expect("the OS made a window: a handle, at least its minimum size, at the scaling of the desktop",
            handle != null && handle.Handle != 0 && window.ClientSize.Width >= window.MinWidth &&
            window.ClientSize.Height >= window.MinHeight && window.RenderScaling >= 1,
            $"client = {window.ClientSize}, minimum {window.MinWidth}x{window.MinHeight}, scaling = {window.RenderScaling}");

        // The compositor draws, and keeps drawing while the window is up. What is asked is that the frames after the
        // first come, not how soon: a machine that is busy (a runner that has just started this process) may take a
        // moment for them — up to five seconds here, and what it took is written.
        var opened = Program.SinceProcessEntry.ElapsedMilliseconds;
        for (var i = 0; i < 100 && frames() < 3; i++) await Task.Delay(50);
        var waited = Program.SinceProcessEntry.ElapsedMilliseconds - opened;
        Console.WriteLine($"  first frame:   {firstFrame()} ms after the process started; {frames()} frames, three of them {waited} ms after the window opened");
        report.Expect("the compositor keeps drawing frames", firstFrame() >= 0 && frames() >= 3, $"{frames()} frames in {waited} ms");

        // A window that is shown takes the keyboard only once it is the active one; give the desktop a moment to activate it.
        for (var i = 0; i < 20 && !window.IsActive; i++)
        {
            if (i == 10) window.Activate();
            await Task.Delay(50);
        }

        // The page as the drawing backend of the platform paints it, with the fonts of this machine.
        var page = new Shot(window);
        var folder = AppContext.BaseDirectory;
        page.Save(Path.Combine(folder, "arazor-window.png"));
        var subtitle = Find<TextBlock>(view, text => text.Text?.StartsWith("Razor 语法") == true);
        var ink = page.Ink(page.Area(window, subtitle));
        report.Expect("the page is drawn at the scaling of the desktop, CJK text included",
            page.Colours() >= 12 && ink >= 0.02,
            $"{page.Colours()} colours, {ink:P1} of the subtitle's area is ink");

        // …and it opens at its top: a list that brings its selected item into view must not scroll the page to it.
        var scroll = Find<ScrollViewer>(view);
        report.Expect("the page opens at its top", scroll.Offset == default, $"offset = {scroll.Offset}");

        // 1. Counter: six clicks on "+1" bring the @if branch up, and the page is painted differently afterwards.
        var counter = Find<Counter>(view);
        var plus = Find<Button>(counter, button => Equals(button.Content, "+1"));
        for (var i = 0; i < 6; i++) Click(mouse, window, plus);
        await Settle();
        var changed = new Shot(window).Changed(page);
        report.Expect("six clicks on \"+1\" → Count == 6, the @if branch is shown, the page is repainted",
            counter.Count == 6 && OnScreen(Find<TextBlock>(counter, text => text.Text == "数值大于 5！")) && changed > 0.002,
            $"Count = {counter.Count}, {changed:P2} of the pixels changed");

        // 2. Echo: what is typed into the component goes into its state, Enter hands it to the page through the callback.
        var echoBox = Find<TextBox>(Find<Echo>(view));
        echoBox.Focus();
        // Enter right behind the input, before the UI thread runs what is queued: the state has to be in step by then.
        echoBox.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = "来自真实窗口" });
        echoBox.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Return });
        await Settle();
        report.Expect("typing into Echo and pressing Enter → the message is on the page",
            echoBox.Text == "" && view.Messages.SequenceEqual(new[] { "来自真实窗口" }) &&
            OnScreen(Find<TextBlock>(view, text => text.Text == "• 来自真实窗口")),
            $"box = '{echoBox.Text}', messages = {string.Join("|", view.Messages)}");

        // On the way down, the list that caused the scroll: it keeps its selection and shows it once it is in view, as it is as tall as its items.
        // (Their being created goes by what is on screen, and the headless check shows the whole page at once.)
        var list = Find<ListBox>(view);
        var listTop = list.TranslatePoint(new Point(0, 0), (Control)scroll.Content!)!.Value.Y;
        scroll.Offset = new Vector(0, listTop - 200);
        await Settle();
        var selected = list.SelectedIndex == 2 ? list.ContainerFromIndex(2) : null;
        var selectedTop = selected?.TranslatePoint(new Point(0, 0), list);
        report.Expect("the list keeps its selected item, and shows it without scrolling the page for it",
            selected != null && selectedTop is { } at && at.Y >= 0 && at.Y + selected.Bounds.Height <= list.Bounds.Height + 0.5,
            $"selected item = {(selected as ListBoxItem)?.Content?.ToString() ?? "<not created>"}, at {selectedTop} in a list {list.Bounds.Height} high");

        // 3. Scroll the dialog card into the window before its button can be clicked.
        var askDelete = Find<Button>(view, button => Equals(button.Content, "删除…"));
        scroll.Offset = new Vector(0, askDelete.TranslatePoint(new Point(0, 0), (Control)scroll.Content!)!.Value.Y - 200);
        await Settle();
        report.Expect("scrolling brings the dialog card into the window", Inside(window, askDelete), $"button at {askDelete.TranslatePoint(new Point(0, 0), window)}");

        Click(mouse, window, askDelete);
        await Settle();
        var dialog = Find<ConfirmDialog>(view);
        var cancel = Find<Button>(dialog, button => Equals(button.Content, "取消"));
        var covers = dialog.Bounds.Width >= window.ClientSize.Width && dialog.Bounds.Height >= window.ClientSize.Height;
        new Shot(window).Save(Path.Combine(folder, "arazor-window-dialog.png"));

        // The dialog takes the keyboard through @autofocus, which can only be seen in an active window.
        if (window.IsActive)
        {
            var focused = window.FocusManager?.GetFocusedElement();
            report.Expect("the dialog covers the window and, through @autofocus, holds the keyboard focus",
                OnScreen(dialog) && covers && ReferenceEquals(focused, cancel),
                $"covers = {covers}, focused = {(focused as Control)?.GetType().Name ?? "<none>"}");
        }
        else
        {
            report.Expect("the dialog covers the window", OnScreen(dialog) && covers, $"covers = {covers}");
            report.Skip("the focus of the dialog (@autofocus)", "the window did not become the active one");
        }

        cancel.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
        report.Expect("Escape closes the dialog", view.Dialog == "" && view.DialogStatus == "已取消",
            $"Dialog = '{view.Dialog}', status = '{view.DialogStatus}'");

        // …and the dialog service: one call, and a dialog lies over the window — drawn by the compositor of the platform,
        // which nothing of the headless check speaks for.
        var kit = Find<KitDemo>(view);
        var askClear = Find<Button>(kit, button => Equals(button.Content, "清空…"));
        scroll.Offset = new Vector(0, askClear.TranslatePoint(new Point(0, 0), (Control)scroll.Content!)!.Value.Y - 400);
        await Settle();
        var beforeKit = new Shot(window);
        Click(mouse, window, askClear);
        await Settle();
        var dimmed = new Shot(window).Changed(beforeKit);
        var confirmClear = window.GetVisualDescendants().OfType<Button>().FirstOrDefault(button => Equals(button.Content, "清空"));
        report.Expect("Dialog.Confirm: the dialog lies over the window, and the compositor draws it",
            Dialog.IsOpen(askClear) && confirmClear is { } toConfirm && Inside(window, toConfirm) && dimmed > 0.3,
            $"open = {Dialog.IsOpen(askClear)}, {dimmed:P1} of the pixels changed");
        Click(mouse, window, confirmClear!);
        await Settle();
        report.Expect("…and answering it runs what awaited it", kit.Files.Count == 0 && kit.Status == "清空了 6 个文件",
            $"{kit.Files.Count} files, status = '{kit.Status}'");

        // 4. The same component in a window of its own: ShowDialog gives it a second window of the OS and answers with a result.
        var dialogWindow = new Window
        {
            Title = "Arazor window check",
            SizeToContent = SizeToContent.WidthAndHeight,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = window.Background,
        };
        var confirm = new ConfirmDialog
        {
            Title = "第二个窗口",
            Message = "同一个组件，放进 ShowDialog 打开的窗口。",
            ConfirmText = "确定并关闭",
            OnConfirm = () => dialogWindow.Close("confirm"),
        };
        dialogWindow.Content = confirm;
        var answer = dialogWindow.ShowDialog<string>(window);
        await Task.Delay(300);
        var own = dialogWindow.TryGetPlatformHandle();
        report.Expect("ShowDialog opens a second window, with a handle of its own",
            dialogWindow.IsVisible && own is { Handle: not 0 }, $"visible = {dialogWindow.IsVisible}, handle = {own?.HandleDescriptor}");
        Click(mouse, dialogWindow, Find<Button>(confirm, button => Equals(button.Content, "确定并关闭")));
        var result = await answer;
        report.Expect("…and answers with what the dialog was closed with", result == "confirm" && !dialogWindow.IsVisible, $"result = {result}");

        // 5. A Flyout is a popup: a window of the platform without decorations, which the headless check never creates.
        var flyout = new Flyout { Content = new TextBlock { Text = "Flyout：由平台的弹出层承载", Margin = new Thickness(12) } };
        flyout.ShowAt(askDelete);
        TopLevel? host = null;
        for (var i = 0; i < 40 && host == null; i++)
        {
            host = flyout.Content is Control content ? TopLevel.GetTopLevel(content) : null;
            if (host == null) await Task.Delay(25);
        }
        var hostHandle = host?.TryGetPlatformHandle();
        report.Expect("a Flyout opens in a popup of the platform", flyout.IsOpen && host is PopupRoot && hostHandle is { Handle: not 0 },
            $"open = {flyout.IsOpen}, host = {host?.GetType().Name ?? "<none>"}");
        flyout.Hide();
        await Settle();

        // 6. The list of 100,000 rows, a card of this page like the others: a row has controls while it is in view, and
        //    only then, here too where the list lies in a page that scrolls itself.
        var big = Find<VirtualList>(view);
        var bigList = big.List!;
        scroll.Offset = new Vector(0, bigList.TranslatePoint(new Point(0, 0), (Control)scroll.Content!)!.Value.Y - 160);
        await Settle();
        var live = big.LiveRows;
        report.Expect("100,000 rows in a ListBox with @template: one card of the page, and controls for what is in view only",
            bigList.ItemCount == 100_000 && bigList.Bounds.Height <= 320 && live is >= 1 and <= 40 && Inside(window, bigList),
            $"{bigList.ItemCount} items in a list {bigList.Bounds.Height} high, {live} rows with controls, at {bigList.TranslatePoint(new Point(0, 0), window)}");

        var before = new Shot(window);
        Click(mouse, window, Find<Button>(big, button => Equals(button.Content, "跳到最后一行")));
        await Settle();
        var last = bigList.ContainerFromIndex(99_999);
        var lastBox = last is null ? null : Descendants(last).OfType<CheckBox>().FirstOrDefault();
        var repainted = new Shot(window).Changed(before, before.Area(window, bigList));
        report.Expect("jumping to the last row scrolls the list, and that row is drawn where the first ones were",
            lastBox is { } box && Equals(box.Content, big.Rows[^1].Title) && Inside(window, box) && big.LiveRows <= 40 && repainted > 0.005,
            $"last row = '{lastBox?.Content ?? "<not created>"}', {big.LiveRows} rows with controls, {repainted:P2} of the list's pixels changed");

        // 7. Closing the window ends the application, as it does for the user.
        var closed = false;
        window.Closed += (_, _) => closed = true;
        window.Close();
        report.Expect("the window closes", closed && !window.IsVisible);
        Console.WriteLine($"  screenshots:   {Path.Combine(folder, "arazor-window.png")}, {Path.Combine(folder, "arazor-window-dialog.png")} ({page.Width}x{page.Height} px)");
    }

    /// <summary>
    /// A click as the control itself sees it: pressed and released are delivered straight to it. What this leaves
    /// out is the OS and the hit-testing of the window.
    /// </summary>
    private static void Click(Pointer mouse, Window window, Control control)
    {
        var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)
                    ?? throw new InvalidOperationException($"a {control.GetType().Name} is not laid out");
        control.RaiseEvent(new PointerPressedEventArgs(control, mouse, window, point, 0,
            new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None));
        control.RaiseEvent(new PointerReleasedEventArgs(control, mouse, window, point, 0,
            new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left));
    }

    /// <summary>Laid out inside the window's client area, that is on screen in a real window.</summary>
    private static bool Inside(Window window, Control control)
    {
        var at = control.TranslatePoint(new Point(0, 0), window);
        return at is { } point && point.X >= 0 && point.Y >= 0 &&
               point.X + control.Bounds.Width <= window.ClientSize.Width && point.Y + control.Bounds.Height <= window.ClientSize.Height;
    }

    /// <summary>
    /// A picture of the window as the drawing backend of the platform paints it, in device pixels. It is not read
    /// back from the screen: it is the same tree, laid out by the real window and drawn at the scaling of the desktop.
    /// </summary>
    private sealed class Shot
    {
        private readonly RenderTargetBitmap _bitmap;
        private readonly int _width;

        public Shot(Window window)
        {
            var scale = window.RenderScaling;
            var width = (int)Math.Ceiling(window.ClientSize.Width * scale);
            var height = (int)Math.Ceiling(window.ClientSize.Height * scale);
            _bitmap = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96 * scale, 96 * scale));
            _bitmap.Render(window);
            _width = width;
            Width = width;
            Height = height;
            Pixels = Read(_bitmap, width, height);
        }

        public int Width { get; }
        public int Height { get; }

        /// <summary>One packed pixel each, in rows from the top.</summary>
        private uint[] Pixels { get; }

        /// <summary>The pixels of a control, that is of the rectangle it occupies in the window.</summary>
        public PixelRect Area(Window window, Control control)
        {
            var scale = window.RenderScaling;
            var at = control.TranslatePoint(new Point(0, 0), window) ?? default;
            return new PixelRect((int)(at.X * scale), (int)(at.Y * scale), (int)(control.Bounds.Width * scale), (int)(control.Bounds.Height * scale));
        }

        /// <summary>The number of distinct colours, sampled: a page that was not drawn has one, or none.</summary>
        public int Colours()
        {
            var seen = new HashSet<uint>();
            for (var i = 0; i < Pixels.Length; i += 13) seen.Add(Pixels[i]);
            return seen.Count;
        }

        /// <summary>
        /// The share of pixels of an area that differ from its most frequent colour: text leaves ink there, an empty area does not.
        /// </summary>
        public double Ink(PixelRect area)
        {
            var counts = new Dictionary<uint, int>();
            var total = 0;
            var most = 0;
            var top = Math.Max(0, area.Y);
            var bottom = Math.Min(Pixels.Length / _width, area.Y + area.Height);
            for (var y = top; y < bottom; y++)
            {
                var left = Math.Max(0, area.X);
                var right = Math.Min(_width, area.X + area.Width);
                for (var x = left; x < right; x++)
                {
                    var count = counts.TryGetValue(Pixels[y * _width + x], out var sofar) ? sofar + 1 : 1;
                    counts[Pixels[y * _width + x]] = count;
                    most = Math.Max(most, count);
                    total++;
                }
            }
            return total == 0 ? 0 : (double)(total - most) / total;
        }

        /// <summary>The share of pixels that differ from those of another shot of the same window.</summary>
        public double Changed(Shot other)
        {
            var differing = 0;
            for (var i = 0; i < Pixels.Length; i += 5)
            {
                if (Pixels[i] != other.Pixels[i]) differing++;
            }
            return (double)differing / (Pixels.Length / 5);
        }

        /// <summary>The share of pixels of an area that differ from those of another shot of the same window.</summary>
        public double Changed(Shot other, PixelRect area)
        {
            var differing = 0;
            var total = 0;
            var top = Math.Max(0, area.Y);
            var bottom = Math.Min(Pixels.Length / _width, area.Y + area.Height);
            for (var y = top; y < bottom; y++)
            {
                var left = Math.Max(0, area.X);
                var right = Math.Min(_width, area.X + area.Width);
                for (var x = left; x < right; x++)
                {
                    if (Pixels[y * _width + x] != other.Pixels[y * _width + x]) differing++;
                    total++;
                }
            }
            return total == 0 ? 0 : (double)differing / total;
        }

        public void Save(string path) => _bitmap.Save(path, PngBitmapEncoderOptions.Default);

        private static uint[] Read(RenderTargetBitmap bitmap, int width, int height)
        {
            var bytes = new byte[checked(width * height * 4)];
            var buffer = Marshal.AllocHGlobal(bytes.Length);
            try
            {
                bitmap.CopyPixels(new PixelRect(bitmap.PixelSize), buffer, bytes.Length, width * 4);
                Marshal.Copy(buffer, bytes, 0, bytes.Length);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
            var pixels = new uint[width * height];
            Buffer.BlockCopy(bytes, 0, pixels, 0, bytes.Length);
            return pixels;
        }
    }
}
