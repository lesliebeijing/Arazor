using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Arazor.Demo.Components;
using Arazor.Runtime;
using static Arazor.Demo.Check;
#if ARAZOR_HEADLESS_CHECK
using System.Collections.Generic;
using System.Threading.Tasks;
using Arazor.Demo.Models;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Skia;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Arazor.Controls;
#endif

namespace Arazor.Demo;

public static class Program
{
    // The static constructor makes this start when Main is entered. Without one the runtime may run the initializer
    // as late as the first read, and the times taken from it would leave out everything before that.
    static Program() => SinceProcessEntry = System.Diagnostics.Stopwatch.StartNew();

    internal static readonly System.Diagnostics.Stopwatch SinceProcessEntry;

    [STAThread]
    public static int Main(string[] args)
    {
        var check = Array.IndexOf(args, "--check") >= 0;
        var checkUi = Array.IndexOf(args, "--check-ui") >= 0;
        var checkWindow = Array.IndexOf(args, "--check-window") >= 0;
        var benchLists = Array.IndexOf(args, "--bench-lists") >= 0;
        // The checks print to the console they were started from. On Windows a windowed executable has none
        // of its own there, so the output would be lost without this.
        if (check || checkUi || checkWindow || benchLists) UseParentConsole();

        // `Arazor.Demo --check` exercises the reactive core without opening a window.
        // Used to smoke-test the NativeAOT binary from a terminal / CI.
        if (check) return SelfCheck();
        // Never fall through to a visible window for a check that this build cannot run.
        if (checkUi || benchLists)
        {
#if ARAZOR_HEADLESS_CHECK
            if (benchLists) return ListBench.Run();
            return HeadlessUiCheck.Run();
#else
            Console.Error.WriteLine("--check-ui and --bench-lists need a build published with -p:ArazorHeadlessCheck=true");
            return 2;
#endif
        }
        // `Arazor.Demo --check-window` opens a real window on the desktop, drives the page and closes it again.
        // It needs nothing beyond the app itself, so it is there in every build and in every package.
        if (checkWindow) return RealWindowCheck.Run();

        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachConsole(uint processId);

    /// <summary>ATTACH_PARENT_PROCESS: the console of the process that started this one; none is created when there is none.</summary>
    private const uint AttachParentProcess = 0xFFFFFFFF;

    /// <summary>Borrows the console the process was started from (Windows) and makes it read UTF-8.</summary>
    private static void UseParentConsole()
    {
        try
        {
            if (OperatingSystem.IsWindows() && AttachConsole(AttachParentProcess))
            {
                // Two sides have to agree on UTF-8: the console's output code page and the writer.
                // Then bind the writers to the handles of the console that was just attached.
                Console.OutputEncoding = Encoding.UTF8;
                Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), Encoding.UTF8) { AutoFlush = true });
                Console.SetError(new StreamWriter(Console.OpenStandardError(), Encoding.UTF8) { AutoFlush = true });
            }
            else
            {
                // No parent console (double-click start): nothing is printed anywhere.
                Console.OutputEncoding = Encoding.UTF8;
            }
        }
        catch
        {
            // Nothing to print to; the exit code still carries the result.
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace();

    /// <summary>Exercises the reactive core without opening a window (smoke-test for the NativeAOT binary: "Arazor.Demo --check").</summary>
    private static int SelfCheck()
    {
        var count = new Signal<int>(0);
        var doubled = new Computed<int>(() => count.Value * 2);
        var observed = 0;
        using (var scope = new ReactiveScope())
        {
            scope.Effect(() => observed = doubled.Value); // runs once now
            count.Value = 21;                             // …and again when a signal it read changed
        }
        // The scope is disposed: the effect is gone, the computed still works on demand.
        count.Value = 50;
        var afterDispose = observed;

        var list = new ReactiveList<int> { 1, 2, 3 };
        var sum = new Computed<int>(() => list.Sum());
        list.Add(4);

        Console.WriteLine("Arazor self-check");
        Console.WriteLine($"  runtime:       {RuntimeInformation.FrameworkDescription}");
        Console.WriteLine($"  process arch:  {RuntimeInformation.ProcessArchitecture}");
        Console.WriteLine($"  dynamic code:  {RuntimeFeature.IsDynamicCodeSupported} (false = AOT)");
        Console.WriteLine($"  effect ran:    {observed}");
        Console.WriteLine($"  after dispose: {afterDispose} (unchanged = effect released)");
        Console.WriteLine($"  computed:      {doubled.Peek()}, list sum: {sum.Peek()}");
        var ok = observed == 42 && afterDispose == 42 && doubled.Peek() == 100 && sum.Peek() == 10;

        // The run-time readers of the literal forms (a string expression given to a brush, a thickness, a column's width).
        // A color by its name goes through the framework's own names: they must all be there in this binary too.
        var named = Arazor.Runtime.Literals.Brush("AliceBlue") is Avalonia.Media.ISolidColorBrush alice && alice.Color == Avalonia.Media.Color.FromArgb(0xFF, 0xF0, 0xF8, 0xFF);
        var literals = named
                       && Arazor.Runtime.Literals.Brush("#80FF0000") is Avalonia.Media.ISolidColorBrush half && half.Color.A == 0x80
                       && ReferenceEquals(Arazor.Runtime.Literals.Brush("#F00"), Arazor.Runtime.Literals.Brush("#FF0000"))
                       && Arazor.Runtime.Literals.Thickness("8,4") == new Avalonia.Thickness(8, 4)
                       && Arazor.Runtime.Literals.GridLength("2*") == new GridLength(2, GridUnitType.Star)
                       && Arazor.Runtime.Literals.Point("4, 8") == new Avalonia.Point(4, 8);
        Console.WriteLine($"  literals:      {(literals ? "read" : "WRONG")} (brush by name and by digits, shared; thickness; grid length; point)");
        ok = ok && literals;

        // The design variables of a theme (@theme in AppStyles.arazor, read with var(…)): said once, read by name as the literal of the property.
        // No application here, so the theme shown is the light one.
        Arazor.Runtime.ThemeVariables.Define(("Check", "#2563EB", "#38BDF8"), ("Corner", "8", null));
        var theme = Arazor.Runtime.ThemeVariables.Text("Check") == "#2563EB"
                    && Arazor.Runtime.ThemeVariables.Text("Corner") == "8"
                    && Arazor.Runtime.ThemeVariables.Text("Nowhere") == null
                    && Arazor.Runtime.ThemeVariables.Value("Check", Arazor.Runtime.Literals.Brush) is Avalonia.Media.ISolidColorBrush accent && accent.Color == Avalonia.Media.Color.FromArgb(0xFF, 0x25, 0x63, 0xEB)
                    && Arazor.Runtime.ThemeVariables.Value("Corner", Arazor.Runtime.Literals.CornerRadius) == new CornerRadius(8);
        Console.WriteLine($"  theme:         {(theme ? "read" : "WRONG")} (a variable by name, as the literal of the property; nothing where no theme says it)");
        ok = ok && theme;

        Console.WriteLine(ok ? "  result:        OK" : "  result:        FAILED");
        return ok ? 0 : 1;
    }
}

#if ARAZOR_HEADLESS_CHECK
/// <summary>
/// Drives the compiled .arazor components through the real Avalonia layout / Skia pipeline without a visible window:
/// the proof that generated code, the runtime and the bindings work inside the NativeAOT binary. "Arazor.Demo --check-ui".
/// </summary>
internal static class HeadlessUiCheck
{
    private static readonly Report Report = new();

    private static void Expect(string name, bool ok, string detail) => Report.Expect(name, ok, detail);

    public static int Run()
    {
        Console.WriteLine("Arazor UI check (headless, real Skia)");
        AppBuilder.Configure<App>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .UseSkia()
            .SetupWithoutStarting();

        var sinceEntry = Program.SinceProcessEntry.ElapsedMilliseconds; // before the UI is built: runtime + Avalonia + theme
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var view = new MainView();
        var window = new Window { Width = 620, Height = 3100, Content = view }; // as tall as the whole page
        window.Show();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
        var toFirstFrame = watch.ElapsedMilliseconds;
        Console.WriteLine($"  controls in tree: {Descendants(view).Count()}");
        Console.WriteLine($"  build + layout + first frame: {toFirstFrame} ms (process entry to here: {Program.SinceProcessEntry.ElapsedMilliseconds} ms; Avalonia + theme init before build: {sinceEntry} ms)");

        static void Click(Window target, Control control)
        {
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
            var center = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), target)
                         ?? throw new InvalidOperationException("control is not laid out");
            target.MouseDown(center, MouseButton.Left, RawInputModifiers.None);
            target.MouseUp(center, MouseButton.Left, RawInputModifiers.None);
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }

        static void Type(Window target, TextBox box, string text)
        {
            box.Focus();
            target.KeyTextInput(text);
            target.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            target.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }

        // A TabControl replaces the content it shows in a later pass of the dispatcher: run what is queued, then render.
        static void Settle()
        {
            for (var i = 0; i < 2; i++)
            {
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
            }
        }

        // Laid out inside the rectangle of another control (a row of a list), not merely anywhere in the tree.
        static bool Within(Control outer, Control inner)
            => inner.TranslatePoint(new Point(0, 0), outer) is { } at && at.Y >= 0 && at.Y + inner.Bounds.Height <= outer.Bounds.Height + 0.5;

        // What lies over the window: a dialog is in its adorner layer, which only the visual tree goes through.
        static T Over<T>(Window target, Func<T, bool> predicate) where T : Control
            => target.GetVisualDescendants().OfType<T>().First(control => predicate(control));

        static void Press(Window target, PhysicalKey key)
        {
            target.KeyPressQwerty(key, RawInputModifiers.None);
            target.KeyReleaseQwerty(key, RawInputModifiers.None);
        }

        // 1. Counter: [State] / [Derived] / @if — six real clicks on "+1"
        var counter = Find<Counter>(view);
        var plus = Find<Button>(counter, button => Equals(button.Content, "+1"));
        for (var i = 0; i < 6; i++) Click(window, plus);
        Expect("counter clicks → Count == 6", counter.Count == 6, $"Count = {counter.Count}");
        Expect("@if branch switched", Descendants(counter).OfType<TextBlock>().Any(text => text.Text == "数值大于 5！"),
            "the Count > 5 branch is not rendered");

        // 2. TodoApp: typing + Enter + keyed rows
        var todo = Find<TodoApp>(view);
        Type(window, Find<TextBox>(todo), "在原生二进制里跑通");
        Expect("todo add via Enter → 4 items", todo.Store.Items.Count == 4, $"Items = {todo.Store.Items.Count}");
        Expect("todo summary updated", Descendants(todo).OfType<TextBlock>().Any(text => text.Text == "剩余 2 项 / 共 4 项"), "summary text not found");

        // 3. VolumePanel: typed literals, attached properties, Slider two-way binding, [Effect]
        var volume = Find<VolumePanel>(view);
        var slider = Find<Slider>(volume);
        var volumeText = Find<TextBlock>(volume, text => text.FontWeight == FontWeight.SemiBold);
        Expect("literal Grid.Row / ColumnDefinitions", Grid.GetRow(slider) == 1 && Find<Grid>(volume).ColumnDefinitions.Count == 2, "attached values wrong");
        Expect("Slider → state (ValueChanged)", slider.Value == 40 && (slider.Value = 60) == 60 && volume.Volume == 60, $"Volume = {volume.Volume}");
        Expect("state → TextBlock", volumeText.Text == "音量 60%", volumeText.Text ?? "<null>");
        Expect("[Effect] re-ran for every change", volume.EffectRuns == 2, $"EffectRuns = {volume.EffectRuns}");

        // 4. Echo → parent callback
        Type(window, Find<TextBox>(Find<Echo>(view)), "来自子组件");
        Expect("component callback @onSend", view.Messages.SequenceEqual(new[] { "来自子组件" }), string.Join("|", view.Messages));

        // A shortcut of the page runs when its key is pressed in the window — with the focus still in the Echo text box.
        window.KeyPressQwerty(PhysicalKey.L, RawInputModifiers.Control);
        window.KeyReleaseQwerty(PhysicalKey.L, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        Expect("[Shortcut(\"Ctrl+L\")] of the page clears the messages", view.Messages.Count == 0, $"{view.Messages.Count} left");

        // 5. Visuals: a resource image, a geometry literal and style classes — what XAML needs type converters for
        var visuals = Find<Visuals>(view);
        var logo = Find<Image>(visuals);
        var pill = Find<Border>(visuals, border => border.Classes.Contains("pill"));
        Expect("Image Source=\"/Assets/logo.png\" → embedded resource decoded", (logo.Source as Bitmap)?.PixelSize == new PixelSize(96, 96), $"Source = {logo.Source}");
        Expect("PathIcon Data=\"M …\" → geometry", Find<PathIcon>(visuals).Data != null, "Data is null");
        Expect("Classes=\"pill @expr\" + a rule of AppStyles.arazor", pill.Classes.Contains("bright") &&
            pill.CornerRadius == new CornerRadius(999) && pill.Background is ISolidColorBrush { Color: var color } && color == Color.Parse("#4338CA"),
            $"classes = {string.Join(" ", pill.Classes)}, background = {pill.Background}");
        Click(window, Find<Avalonia.Controls.Primitives.ToggleButton>(visuals));
        Expect("bound Classes follow the state", pill.Classes.Contains("dim") && pill.Opacity == 0.5 && !pill.Classes.Contains("bright"),
            $"classes = {string.Join(" ", pill.Classes)}, opacity = {pill.Opacity}");

        // 6. State and a collection written from another thread: the effects of a component wait for the UI thread
        var uiThread = Environment.CurrentManagedThreadId;
        var ranOn = -1;
        view.Scope.Effect(() =>
        {
            _ = counter.Count;
            ranOn = Environment.CurrentManagedThreadId;
        });
        ranOn = -1; // the run that subscribes is not the one in question
        Task.Run(() =>
        {
            counter.Count = 11;
            todo.Store.Items.Add(new TodoItem(5, "来自后台线程", false));
        }).GetAwaiter().GetResult(); // the writes are over; this thread did nothing in between
        Expect("effects of a component stay off the thread that wrote the state", ranOn == -1, $"an effect ran on thread {ranOn}");
        Dispatcher.UIThread.RunJobs();
        var rows = Descendants(todo).OfType<CheckBox>().ToList();
        var countText = Find<TextBlock>(counter, text => text.FontSize == 36).Text;
        Expect("…and run on the UI thread, where the view follows", ranOn == uiThread && countText == "11" && rows.Count == 5 &&
            Equals(rows[^1].Content, "来自后台线程") && Descendants(todo).OfType<TextBlock>().Any(text => text.Text == "剩余 3 项 / 共 5 项"),
            $"effect thread = {ranOn} (UI thread {uiThread}), count text = {countText}, rows = {rows.Count}");

        // 7. Tabs: our own strip switches pages with @switch; the built-in TabControl binds its SelectedIndex through a bare @bind
        var tabs = Find<Tabs>(view);
        var strip = Descendants(tabs).OfType<Button>().Where(button => button.Classes.Contains("tab")).ToArray();
        Click(window, strip[1]);
        Expect("a strip of our own: the click selects the page, @switch shows that page only, the active tab is marked",
            tabs.Tab == "明细" && strip[1].Classes.Contains("active") && !strip[0].Classes.Contains("active") &&
            Descendants(tabs).OfType<TextBlock>().Any(text => text.Text?.StartsWith("明细：0 行") == true) &&
            !Descendants(tabs).OfType<TextBlock>().Any(text => text.Text?.StartsWith("概览：") == true),
            $"Tab = {tabs.Tab}, classes = {string.Join(" | ", strip.Select(button => string.Join(",", button.Classes)))}");

        var tabControl = Find<TabControl>(tabs);
        var settingsBox = Find<TextBox>(tabs);
        var homeText = Find<TextBlock>(tabs, text => text.Text?.StartsWith("首页：") == true);
        Click(window, (TabItem)tabControl.Items[1]!);
        Settle();
        Expect("TabControl: a click on a header writes the state (a bare @bind is SelectedIndex)",
            tabs.NativeTab == 1 && tabControl.SelectedIndex == 1 && OnScreen(settingsBox) && !OnScreen(homeText),
            $"NativeTab = {tabs.NativeTab}, SelectedIndex = {tabControl.SelectedIndex}");
        tabs.NativeTab = 0;
        Settle();
        Expect("…and the state selects the page", tabControl.SelectedIndex == 0 && OnScreen(homeText) && !OnScreen(settingsBox),
            $"SelectedIndex = {tabControl.SelectedIndex}");

        // 8. Dialogs: shown with @if as the last child of the root Panel; @autofocus gives them the keyboard
        var askDelete = Find<Button>(view, button => Equals(button.Content, "删除…"));
        Click(window, askDelete);
        var dialog = Find<ConfirmDialog>(view);
        var cancel = Find<Button>(dialog, button => Equals(button.Content, "取消"));
        Settle();
        var focused = window.FocusManager?.GetFocusedElement();
        Expect("a dialog shown with @if lies over the page and, through @autofocus, has the focus",
            view.Dialog == "delete" && OnScreen(dialog) && ReferenceEquals(focused, cancel),
            $"Dialog = '{view.Dialog}', focused = {(focused as Control)?.GetType().Name ?? "<none>"}");

        Click(window, askDelete); // it lies under the dimming area: the click closes the dialog, the button does not get it
        Expect("the mouse does not reach the page either: a click where a page button lies only closes the dialog",
            view.Dialog == "" && view.DialogStatus == "已取消", $"Dialog = '{view.Dialog}', status = '{view.DialogStatus}'");

        Click(window, Find<Button>(view, button => Equals(button.Content, "新建文件夹…")));
        var withBody = Find<ConfirmDialog>(view);
        Type(window, Find<TextBox>(withBody), "相册");
        Click(window, Find<Button>(withBody, button => Equals(button.Content, "创建")));
        Expect("the body of a dialog is a slot: typing there writes the state of the page, and @onConfirm reads it",
            view.Dialog == "" && view.DialogStatus == "创建了：相册", $"Dialog = '{view.Dialog}', status = '{view.DialogStatus}'");

        // 9. A list of 100,000 rows with @template: a row has controls while it is in view, and only then.
        //    (Avalonia creates and clears the rows while it lays the list out: what is queued after that has to run.)
        var big = Find<VirtualList>(view);
        var bigList = big.List!;
        var liveText = Find<TextBlock>(big, text => text.Text?.StartsWith("此刻有控件的行") == true).Text;
        var boxes = Descendants(big).OfType<CheckBox>();
        Console.WriteLine($"  big list:      {bigList.ItemCount:N0} rows, {big.LiveRows} with controls; page {Find<ScrollViewer>(view).Extent.Height} px high");
        Expect("@template: 100,000 items, controls for what is in view only",
            bigList.ItemCount == 100_000 && big.LiveRows is >= 1 and <= 40 && boxes.Count() == big.LiveRows,
            $"{bigList.ItemCount} items, {big.LiveRows} live rows, {boxes.Count()} CheckBoxes in the tree");
        var made = big.LiveRows;
        Expect("…and the page says how many rows have controls", liveText == $"此刻有控件的行：{made} / 100,000（建过 {made} 次，收回 0 次）", liveText ?? "<null>");

        Click(window, Find<Button>(big, button => Equals(button.Content, "改最后一行")));
        Settle();
        Expect("an item out of view is changed: nothing is made for it", big.LiveRows == made && !boxes.Any(box => Equals(box.Content, "最后一行，改过了")),
            $"{big.LiveRows} live rows, were {made}");

        Click(window, Find<Button>(big, button => Equals(button.Content, "跳到最后一行")));
        Settle();
        var last = (ListBoxItem)bigList.ContainerFromIndex(99_999)!;
        var lastBox = Descendants(last).OfType<CheckBox>().Single();
        Expect("the last row, coming into view, is made from its item as it is now",
            OnScreen(lastBox) && Within(bigList, lastBox) && Equals(lastBox.Content, "最后一行，改过了") && big.LiveRows is >= 1 and <= 40,
            $"text = '{lastBox.Content}', {big.LiveRows} live rows, at {lastBox.TranslatePoint(new Point(0, 0), bigList)} in a list {bigList.Bounds.Height} high");

        bigList.ScrollIntoView(0);
        Settle();
        Click(window, Find<Button>(big, button => Equals(button.Content, "删掉第一行")));
        Settle();
        var first = (ListBoxItem)bigList.ContainerFromIndex(0)!;
        Expect("an item is removed: the list moves up in place, and the rows that left are let go",
            bigList.ItemCount == 99_999 && Equals(Descendants(first).OfType<CheckBox>().Single().Content, "第 2 行") &&
            big.LiveRows is >= 1 and <= 40 && big._released > 0,
            $"{bigList.ItemCount} items, first row = '{Descendants(first).OfType<CheckBox>().FirstOrDefault()?.Content}', {big.LiveRows} live rows");

        // 10. The kit: a RowList reports the row that was picked, a <ContextMenu> is written in its row, and a dialog is
        //     one call that awaits its answer
        var kit = Find<KitDemo>(view);
        var recent = Find<RowList>(kit);
        Click(window, (Control)recent.ContainerFromIndex(0)!);
        Settle();
        Expect("RowList: a click reports the row that was picked — what it shows and where it is — and leaves nothing selected",
            kit.Status == "打开了 规范.md（第 0 行）" && recent.SelectedItem == null && recent.SelectedIndex == -1,
            $"status = '{kit.Status}', selected = {recent.SelectedItem ?? "<none>"}");

        // The rows of a @template are made for what is in view: the second and the third are.
        var runtime = recent.GetVisualDescendants().OfType<TextBlock>().First(text => text.Text == "运行时.cs");
        ((ContextMenu)runtime.ContextMenu!).Items.OfType<MenuItem>().First().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Settle();
        var input = Over<TextBox>(window, part => part.Classes.Contains("dialog-input"));
        Expect("a <ContextMenu> written in a row is the menu of that row: its item asks for that row, its name in the box",
            Dialog.IsOpen(recent) && input.Text == "运行时.cs" && ReferenceEquals(window.FocusManager?.GetFocusedElement(), input),
            $"open = {Dialog.IsOpen(recent)}, box = '{input.Text}', focused = {(window.FocusManager?.GetFocusedElement() as Control)?.GetType().Name ?? "<none>"}");
        input.CaretIndex = input.Text?.Length ?? 0;
        window.KeyTextInput("（改）");
        Press(window, PhysicalKey.Enter);
        Settle();
        Expect("…and what was typed comes back to that row", kit.Files[2] == "运行时.cs（改）" && !Dialog.IsOpen(recent),
            $"row 2 = '{kit.Files[2]}', open = {Dialog.IsOpen(recent)}");

        var generated = recent.GetVisualDescendants().OfType<TextBlock>().First(text => text.Text == "生成器.cs");
        ((ContextMenu)generated.ContextMenu!).Items.OfType<MenuItem>().Last().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Settle();
        Expect("…and the last item of the menu, past the separator, removes the row", kit.Files.Count == 5 && !kit.Files.Contains("生成器.cs") && kit.Status == "删除了 生成器.cs",
            $"{kit.Files.Count} files, status = '{kit.Status}'");

        var askClear = Find<Button>(kit, button => Equals(button.Content, "清空…"));
        askClear.Focus();
        Click(window, askClear);
        Settle();
        var confirm = Over<Button>(window, button => Equals(button.Content, "清空"));
        var box = Over<Border>(window, border => border.Classes.Contains("dialog-box"));
        var held = window.FocusManager?.GetFocusedElement() as Control;
        Expect("Dialog.Confirm: the dialog lies over the window with the focus in it, its face the runtime's where the sheet says no other",
            Dialog.IsOpen(askClear) && OnScreen(confirm) && Equals((held as Button)?.Content, Dialog.Text.Cancel) &&
            box.Background is ISolidColorBrush { Color: var face } && face == Color.Parse("#1E293B") &&
            box.BorderBrush is ISolidColorBrush { Color: var edge } && edge == Color.Parse("#38BDF8"),
            $"open = {Dialog.IsOpen(askClear)}, focused = {(held as Button)?.Content ?? held?.GetType().Name ?? "<none>"}, box = {box.Background}, edge = {box.BorderBrush}");
        Click(window, confirm);
        Settle();
        Expect("…answering it runs what awaited it, and the focus goes back to what asked",
            kit.Files.Count == 0 && kit.Status == "清空了 5 个文件" && !Dialog.IsOpen(askClear) && ReferenceEquals(window.FocusManager?.GetFocusedElement(), askClear),
            $"{kit.Files.Count} files, status = '{kit.Status}', open = {Dialog.IsOpen(askClear)}, focused = {(window.FocusManager?.GetFocusedElement() as Control)?.GetType().Name ?? "<none>"}");

        Click(window, askClear);
        Settle();
        Press(window, PhysicalKey.Escape);
        Settle();
        Expect("Escape is to cancel: the answer is false", kit.Status == "没有清空" && !Dialog.IsOpen(askClear), $"status = '{kit.Status}', open = {Dialog.IsOpen(askClear)}");

        var askNew = Find<Button>(kit, button => Equals(button.Content, "新建文件夹…"));
        Click(window, askNew);
        Settle();
        input = Over<TextBox>(window, part => part.Classes.Contains("dialog-input"));
        Press(window, PhysicalKey.Enter);
        Settle();
        var wrong = Over<TextBlock>(window, text => text.Classes.Contains("dialog-error"));
        Expect("Dialog.Prompt: what is wrong with the answer is said in the dialog, which stays", Dialog.IsOpen(askNew) && wrong.IsVisible && wrong.Text == "名字不能为空",
            $"open = {Dialog.IsOpen(askNew)}, said = '{wrong.Text}', visible = {wrong.IsVisible}");
        input.Focus();
        window.KeyTextInput("相册");
        Press(window, PhysicalKey.Enter);
        Settle();
        Expect("…and an answer that passes is what the call returns", kit.Files.SequenceEqual(new[] { "相册" }) && kit.Status == "新建了文件夹：相册" && !Dialog.IsOpen(askNew),
            $"files = {string.Join("|", kit.Files)}, status = '{kit.Status}'");

        Click(window, Find<Button>(kit, button => Equals(button.Content, "提示")));
        Settle();
        Click(window, Over<Button>(window, button => Equals(button.Content, Dialog.Text.Ok)));
        Settle();
        Expect("Dialog.Message: one button, which closes it", kit.Status == "提示关掉了" && !Dialog.IsOpen(askNew), $"status = '{kit.Status}'");

        // 11. The theme: a rule that reads a design variable (var(Accent); the @theme block of AppStyles.arazor says what it
        //     is under each theme) is made again when the theme the application shows changes, on the same control
        var activeTab = strip.Single(button => button.Classes.Contains("active"));
        Color? Accent() => (activeTab.BorderBrush as ISolidColorBrush)?.Color;
        Expect("@theme, var(…): a rule reads the variable as the dark theme has it, which the application asks for",
            Accent() == Color.Parse("#38BDF8") && ThemeVariables.Current == ThemeVariant.Dark, $"{Accent()} / {ThemeVariables.Current}");
        Application.Current!.RequestedThemeVariant = ThemeVariant.Light;
        Settle();
        Expect("…as the light theme has it when the application asks for that one, the control the same",
            Accent() == Color.Parse("#2563EB") && ThemeVariables.Current == ThemeVariant.Light && ReferenceEquals(Find<Tabs>(view), tabs), $"{Accent()} / {ThemeVariables.Current}");
        Application.Current.RequestedThemeVariant = ThemeVariant.Dark;
        Settle();
        Expect("…and the dark one again", Accent() == Color.Parse("#38BDF8") && ThemeVariables.Current == ThemeVariant.Dark, $"{Accent()} / {ThemeVariables.Current}");

        var frame = window.CaptureRenderedFrame();
        var screenshot = Path.Combine(AppContext.BaseDirectory, "arazor-aot.png");
        frame?.Save(screenshot, PngBitmapEncoderOptions.Default);
        Console.WriteLine($"  screenshot: {screenshot} ({frame?.PixelSize.Width}x{frame?.PixelSize.Height})");
        window.Close();
        Console.WriteLine($"  result: {(Report.Failed ? "FAILED" : "OK")}");
        return Report.Failed ? 1 : 0;
    }
}
#endif

/// <summary>Code-only application setup: Fluent theme + dark variant, no XAML anywhere.</summary>
public sealed class App : Application
{
    public override void Initialize()
    {
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (Styles.Count == 0) Styles.Add(new FluentTheme());
        // The styles of the application are a style sheet file (AppStyles.arazor): its rules are markup. A control
        // joins a rule through Classes="…".
        Styles.Add(new AppStyles());
        RequestedThemeVariant = ThemeVariant.Dark;

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow();
        }

        base.OnFrameworkInitializationCompleted();
    }
}

public sealed class MainWindow : Window
{
    public MainWindow()
    {
        Title = "Arazor Playground";
        Width = 600;
        Height = 680;
        MinWidth = 440;
        MinHeight = 480;
        Background = new SolidColorBrush(Color.Parse("#0F172A"));
        Content = new MainView();
    }
}
