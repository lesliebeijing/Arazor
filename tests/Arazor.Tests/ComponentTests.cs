using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Styling;
using Arazor.Runtime;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Arazor.Demo.Components;
using Arazor.Tests.Fixtures;
using Arazor.Demo.Models;
using Xunit;

namespace Arazor.Tests;

/// <summary>End-to-end: real compiled .arazor components, real Skia rendering, real input events.</summary>
public sealed class ComponentTests
{
    private static IEnumerable<ILogical> Descendants(ILogical root)
    {
        foreach (var child in root.LogicalChildren)
        {
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    private static T Find<T>(Control root, Func<T, bool>? predicate = null) where T : Control
        => Descendants(root).OfType<T>().First(control => predicate == null || predicate(control));

    private static T[] FindAll<T>(Control root) where T : Control => Descendants(root).OfType<T>().ToArray();

    private static T? Maybe<T>(Control root) where T : Control => Descendants(root).OfType<T>().FirstOrDefault();

    private static Control? Focused(Window window) => window.FocusManager?.GetFocusedElement() as Control;

    private static void Key(Window window, PhysicalKey key)
    {
        window.KeyPressQwerty(key, RawInputModifiers.None);
        window.KeyReleaseQwerty(key, RawInputModifiers.None);
        RunQueued(window);
    }

    /// <summary>Also runs what the dispatcher has queued, a job posted for later included.</summary>
    private static void RunQueued(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        Settle(window);
    }

    /// <summary>The todo list takes its store from what lies around it ([Context]): the page of the demo offers it, and so does this.</summary>
    private static Arazor.Tests.Fixtures.Context.TodoHost Hosting(TodoApp todo) => new() { ChildContent = () => todo };

    private static Window Show(Control content, double width = 560, double height = 560)
    {
        var window = new Window { Width = width, Height = height, Content = content };
        window.Show();
        Settle(window);
        return window;
    }

    private static void Settle(Window window) => AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);

    private static void Click(Window window, Control control)
    {
        Settle(window);
        var center = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window);
        Assert.True(center.HasValue, "the control must be laid out and visible before it can be clicked");
        window.MouseDown(center.Value, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(center.Value, MouseButton.Left, RawInputModifiers.None);
        Settle(window);
    }

    private static void Type(Window window, TextBox textBox, string text)
    {
        textBox.Focus();
        window.KeyTextInput(text);
        Settle(window);
    }

    // Screenshots stay off the disk unless ARAZOR_SCREENSHOTS is set (1 / true): every test run would otherwise rewrite the PNGs the README shows.
    private static readonly bool SaveScreenshots = Environment.GetEnvironmentVariable("ARAZOR_SCREENSHOTS") is { Length: > 0 } value
        && value != "0" && !value.Equals("false", StringComparison.OrdinalIgnoreCase);

    private static void SaveScreenshot(Window window, string name)
    {
        var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        if (!SaveScreenshots) return;

        var directory = AppContext.BaseDirectory;
        while (directory != null && !File.Exists(Path.Combine(directory, "Arazor.slnx")) && !File.Exists(Path.Combine(directory, "Arazor.sln")))
            directory = Path.GetDirectoryName(directory);
        var artifacts = Path.Combine(directory ?? AppContext.BaseDirectory, "artifacts");
        Directory.CreateDirectory(artifacts);
        frame.Save(Path.Combine(artifacts, name + ".png"), PngBitmapEncoderOptions.Default);
    }

    [AvaloniaFact]
    public void TodoApp_add_toggle_and_remove_keep_row_controls_alive()
    {
        var app = new TodoApp();
        var window = Show(Hosting(app));

        var textBox = Find<TextBox>(app);
        var addButton = Find<Button>(app, button => Equals(button.Content, "添加"));
        var summary = Find<TextBlock>(app, text => text.Text != null && text.Text.Contains("剩余"));

        Assert.Equal(3, app.Store.Items.Count);
        Assert.Equal("剩余 1 项 / 共 3 项", summary.Text);
        Assert.False(addButton.IsEnabled);

        Type(window, textBox, "买牛奶");
        Assert.Equal("买牛奶", app.Store.Draft);
        Assert.True(addButton.IsEnabled);

        var rowsBefore = FindAll<CheckBox>(app);
        Assert.Equal(3, rowsBefore.Length);

        // Enter inside the TextBox -> @onKeyDown -> Add()
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Settle(window);

        Assert.Equal(4, app.Store.Items.Count);
        Assert.Equal("买牛奶", app.Store.Items[3].Title);
        Assert.Equal(string.Empty, app.Store.Draft);
        Assert.Equal(string.Empty, textBox.Text);
        Assert.Equal("剩余 2 项 / 共 4 项", summary.Text);

        var rows = FindAll<CheckBox>(app);
        Assert.Equal(4, rows.Length);
        // keyed reconciliation: existing rows are the very same control instances
        for (var i = 0; i < 3; i++) Assert.Same(rowsBefore[i], rows[i]);

        // real mouse click on the new row's CheckBox -> @bind-IsChecked -> item.Done
        Click(window, rows[3]);
        Assert.True(app.Store.Items[3].Done);
        Assert.Equal("剩余 1 项 / 共 4 项", summary.Text);

        // a row follows property changes of its item object: same controls, updated in place
        var edited = app.Store.Items[3];
        edited.Title = "买牛奶（脱脂）";
        Settle(window);
        Assert.Same(rows[3], FindAll<CheckBox>(app)[3]);
        Assert.Equal("买牛奶（脱脂）", rows[3].Content);

        app.Store.Items.RemoveAt(0);
        Settle(window);
        var afterRemove = FindAll<CheckBox>(app);
        Assert.Equal(3, afterRemove.Length);
        Assert.Same(rows[1], afterRemove[0]);

        // moving an item in a single change re-orders rows in place: the same control instances at new positions
        app.Store.Items.Move(2, 0);
        Settle(window);
        var reordered = FindAll<CheckBox>(app);
        Assert.Equal(3, reordered.Length);
        Assert.Same(afterRemove[2], reordered[0]);
        Assert.Same(afterRemove[0], reordered[1]);
        Assert.Same(afterRemove[1], reordered[2]);

        window.Close();
    }

    [AvaloniaFact]
    public void Counter_state_derived_if_and_switch()
    {
        var counter = new Counter { Title = "测试计数器" };
        var window = Show(counter);

        var minus = Find<Button>(counter, button => Equals(button.Content, "-1"));
        var plus = Find<Button>(counter, button => Equals(button.Content, "+1"));
        var reset = Find<Button>(counter, button => Equals(button.Content, "重置"));
        var number = Find<TextBlock>(counter, text => text.FontSize == 36);
        var doubled = Find<TextBlock>(counter, text => text.Text != null && text.Text.StartsWith("×2"));

        Assert.Equal("测试计数器", Find<TextBlock>(counter, text => text.Text == "测试计数器").Text);
        Assert.Equal("0", number.Text);
        Assert.Equal("×2 = 0", doubled.Text);
        Assert.False(reset.IsEnabled);
        Assert.Contains(FindAll<TextBlock>(counter), text => text.Text == "初始归零状态");

        Click(window, plus);
        Assert.Equal(1, counter.Count);
        Assert.Equal("1", number.Text);
        Assert.Equal("×2 = 2", doubled.Text);
        Assert.True(reset.IsEnabled);

        for (var i = 0; i < 5; i++) Click(window, plus);
        Assert.Equal(6, counter.Count);
        Assert.Contains(FindAll<TextBlock>(counter), text => text.Text == "数值大于 5！");
        Assert.Contains(FindAll<TextBlock>(counter), text => text.Text == "Level: High (Count > 5)");

        for (var i = 0; i < 7; i++) Click(window, minus);
        Assert.Equal(-1, counter.Count);
        Assert.Contains(FindAll<TextBlock>(counter), text => text.Text == "当前为负数 (-1)");

        Click(window, reset);
        Assert.Equal(0, counter.Count);
        Assert.Equal("0", number.Text);

        window.Close();
    }

    [AvaloniaFact]
    public void VolumePanel_typed_literals_slider_binding_and_effect()
    {
        var panel = new VolumePanel();
        var window = Show(panel, 560, 240);

        var grid = Find<Grid>(panel);
        var text = Find<TextBlock>(panel, block => block.FontWeight == FontWeight.SemiBold);
        var slider = Find<Slider>(panel);
        var mute = Find<ToggleButton>(panel);

        // literals were converted at compile time against the real property types
        Assert.Equal(2, grid.ColumnDefinitions.Count);
        Assert.Equal(GridUnitType.Star, grid.ColumnDefinitions[0].Width.GridUnitType);
        Assert.Equal(GridLength.Auto, grid.ColumnDefinitions[1].Width);
        Assert.Equal(2, grid.RowDefinitions.Count);
        Assert.Same(Brushes.DodgerBlue, mute.Background);
        Assert.Equal(1, Grid.GetRow(slider));

        Assert.Equal(40, panel.Volume);
        Assert.Equal(40, slider.Value);
        Assert.Equal("音量 40%", text.Text);
        Assert.Equal(1, panel.EffectRuns); // the [Effect] method ran once on mount

        // control → state: through Slider.ValueChanged (a CLR event)
        slider.Value = 60;
        Settle(window);
        Assert.Equal(60, panel.Volume);
        Assert.Equal("音量 60%", text.Text);
        Assert.Equal(2, panel.EffectRuns);

        // state → control
        panel.Volume = 0;
        Settle(window);
        Assert.Equal(0, slider.Value);
        Assert.Equal("音量 0%", text.Text);

        Click(window, mute);
        Assert.True(panel.Muted);
        Assert.Equal("音量 0%（已静音）", text.Text);
        Assert.Equal(4, panel.EffectRuns); // re-ran for Volume = 0 and for Muted

        window.Close();
    }

    [AvaloniaFact]
    public void Echo_reports_back_to_the_parent_through_a_component_callback()
    {
        var view = new MainView();
        var window = Show(view, 620, 2700); // as tall as the whole page, for the screenshot

        var echo = Find<Echo>(view);
        var textBox = Find<TextBox>(echo);
        var send = Find<Button>(echo, button => Equals(button.Content, "发送"));
        Assert.False(send.IsEnabled);
        Assert.Empty(view.Messages);
        Assert.Contains(FindAll<TextBlock>(view), block => block.Text == "（还没有消息）");

        Type(window, textBox, "你好 Arazor");
        Assert.True(send.IsEnabled);

        // Enter inside the child's TextBox → child calls OnSend → parent's @onSend handler
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Settle(window);

        Assert.Equal(new[] { "你好 Arazor" }, view.Messages);
        Assert.Equal(string.Empty, textBox.Text);
        Assert.Contains(FindAll<TextBlock>(view), block => block.Text == "• 你好 Arazor");
        Assert.Contains(FindAll<TextBlock>(view), block => block.Text == "共 1 条");

        Type(window, textBox, "第二条");
        Click(window, send);
        Assert.Equal(new[] { "你好 Arazor", "第二条" }, view.Messages);
        Assert.False(send.IsEnabled);

        SaveScreenshot(window, "arazor-mainview");
        window.Close();
    }

    [AvaloniaFact]
    public void ListBox_accepts_literal_items_and_two_way_binds_its_selection()
    {
        var view = new MainView();
        var window = Show(view, 560, 1700);

        var listBox = Find<ListBox>(view);
        Assert.Equal(3, listBox.Items.Count); // literal children were added to Items
        Assert.Equal("深色", ((ListBoxItem)listBox.Items[2]!).Content);
        Assert.Equal(2, listBox.SelectedIndex); // state → control (initial value)

        listBox.SelectedIndex = 0; // control → state
        Settle(window);
        Assert.Equal(0, view.ThemeIndex);

        view.ThemeIndex = 1; // state → control
        Settle(window);
        Assert.Equal(1, listBox.SelectedIndex);

        window.Close();
    }

    [AvaloniaFact]
    public void A_bound_Text_state_is_in_step_with_its_TextBox_before_the_UI_thread_runs_again()
    {
        var app = new TodoApp();
        var window = Show(Hosting(app));
        var textBox = Find<TextBox>(app);

        // What a TextBox handles is the TextInput event. Avalonia posts its TextChanged for a later pass of the UI
        // thread, which has not run here: a state bound through it would still be empty.
        textBox.Focus();
        textBox.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = "买牛奶" });

        Assert.Equal("买牛奶", textBox.Text);
        Assert.Equal("买牛奶", app.Store.Draft);
        window.Close();
    }

    [AvaloniaFact]
    public void MainView_opens_at_the_top_of_the_page_whatever_its_lists_have_selected()
    {
        var view = new MainView();
        var window = Show(view, 600, 680); // the size of the demo window; the page is about three times as tall

        // A ListBox brings its selected item into view, and left alone that request scrolls the page to it.
        var scroll = Find<ScrollViewer>(view);
        var list = Find<ListBox>(view);
        Assert.True(scroll.Extent.Height > scroll.Viewport.Height);
        Assert.Equal(new Vector(0, 0), scroll.Offset);
        Assert.True(InsideWindow(window, Find<TextBlock>(view, text => text.Text == "Arazor Playground")));

        // The selection itself is untouched. That the list shows it once it is scrolled into view is what --check-window
        // looks at, in a window of the desktop.
        Assert.Equal(2, list.SelectedIndex);
        window.Close();
    }

    /// <summary>Laid out inside the window: what is seen without scrolling.</summary>
    private static bool InsideWindow(Window window, Control control)
    {
        var at = control.TranslatePoint(new Point(0, 0), window);
        return at is { } point && point.Y >= 0 && point.Y + control.Bounds.Height <= window.ClientSize.Height;
    }

    /// <summary>Also runs what the dispatcher has queued: a TabControl replaces the content it shows in a later pass.</summary>
    private static void SettlePages(Window window)
    {
        for (var i = 0; i < 2; i++) RunQueued(window);
    }

    /// <summary>In a window, visible all the way up, and laid out with a size: a page that is not shown fails this.</summary>
    private static bool OnScreen(Control control)
        => TopLevel.GetTopLevel(control) != null && control.IsEffectivelyVisible && control.Bounds.Width > 0 && control.Bounds.Height > 0;

    private static string[] Texts(Control root) => FindAll<TextBlock>(root).Select(text => text.Text ?? "").ToArray();

    /// <summary>The names written in Classes="…"; Avalonia keeps its pseudo-classes (:pointerover, :focus …) in the same list.</summary>
    private static string[] StyleClasses(Control control) => control.Classes.Where(name => !name.StartsWith(':')).ToArray();

    [AvaloniaFact]
    public void Tabs_a_strip_of_our_own_shows_the_selected_page_and_no_other()
    {
        var tabs = new Tabs();
        var window = Show(tabs, 560, 380);
        var strip = FindAll<Button>(tabs).Where(button => button.Classes.Contains("tab")).ToArray();

        Assert.Equal(new object[] { "概览", "明细" }, strip.Select(button => button.Content));
        Assert.Equal(new[] { "tab", "active" }, StyleClasses(strip[0]));
        Assert.Contains(Texts(tabs), text => text.StartsWith("概览："));
        Assert.DoesNotContain(Texts(tabs), text => text.StartsWith("明细：")); // only the selected page exists

        Click(window, strip[1]);
        Assert.Equal("明细", tabs.Tab);
        Assert.Equal(new[] { "tab" }, StyleClasses(strip[0]));
        Assert.Equal(new[] { "tab", "active" }, StyleClasses(strip[1]));
        Assert.Contains(Texts(tabs), text => text.StartsWith("明细：0 行"));
        Assert.DoesNotContain(Texts(tabs), text => text.StartsWith("概览："));

        Click(window, Find<Button>(tabs, button => Equals(button.Content, "加一行"))); // built by the switch a moment ago
        Assert.Equal(1, tabs.Lines);
        Assert.Contains(Texts(tabs), text => text.StartsWith("明细：1 行"));

        Click(window, strip[0]);
        Click(window, strip[1]);
        Assert.Contains(Texts(tabs), text => text.StartsWith("明细：1 行")); // the count belongs to Tabs, not to the page
        window.Close();
    }

    [AvaloniaFact]
    public void Tabs_the_built_in_TabControl_binds_its_selected_index_and_keeps_its_pages()
    {
        var tabs = new Tabs();
        var window = Show(tabs, 560, 380);
        SettlePages(window);
        var control = Find<TabControl>(tabs);
        var items = control.Items.OfType<TabItem>().ToArray();

        Assert.Equal(new object[] { "首页", "设置" }, items.Select(item => item.Header)); // written as children
        var home = Find<TextBlock>(tabs, text => text.Text?.StartsWith("首页：") == true);
        var settings = Find<TextBox>(tabs);
        Assert.Equal(0, tabs.NativeTab);
        Assert.True(OnScreen(home) && !OnScreen(settings));

        Click(window, items[1]);
        SettlePages(window);
        Assert.Equal(1, tabs.NativeTab); // control → state
        Assert.Equal(1, control.SelectedIndex);
        Assert.True(OnScreen(settings) && !OnScreen(home));
        Assert.Contains("TabControl 选中第 2 页", Texts(tabs));

        tabs.NativeTab = 0; // state → control
        SettlePages(window);
        Assert.Equal(0, control.SelectedIndex);
        Assert.True(OnScreen(home) && !OnScreen(settings));

        // a page that is not shown is not released: the same controls, with what was typed into them
        tabs.NativeTab = 1;
        SettlePages(window);
        Type(window, settings, "草稿");
        tabs.NativeTab = 0;
        SettlePages(window);
        Assert.False(OnScreen(settings));
        tabs.NativeTab = 1;
        SettlePages(window);
        Assert.Same(settings, Find<TextBox>(tabs));
        Assert.Equal("草稿", settings.Text);
        window.Close();
    }

    [AvaloniaFact]
    public void MainView_named_slot_is_reactive_and_renders_to_a_screenshot()
    {
        var view = new MainView();
        var window = Show(view, 620, 1100);

        bool HasHeader() => FindAll<TextBlock>(view).Any(text => text.Text != null && text.Text.StartsWith("3. 具名插槽"));
        Assert.True(HasHeader());

        // CheckBox derives from ToggleButton: pick the header switch, not a todo row.
        var toggle = Find<ToggleButton>(view, candidate => candidate is not CheckBox && Equals(candidate.Content, "显示 / 隐藏 Header 插槽"));
        Click(window, toggle);
        Assert.False(view.ShowHeader);
        Settle(window);
        Assert.False(HasHeader());

        Click(window, toggle);
        Assert.True(view.ShowHeader);
        Settle(window);
        Assert.True(HasHeader());

        SaveScreenshot(window, "arazor-named-slot");
        window.Close();
    }

    [AvaloniaFact]
    public void Visuals_resource_image_geometry_literal_and_a_style_class()
    {
        var visuals = new Visuals();
        var window = new Window { Width = 560, Height = 200, Content = visuals };
        // Styles written in C# go the same way as ever: the selector reaches a control built from markup through Classes="…".
        window.Styles.Add(new Style(border => border.OfType<Border>().Class("pill"))
        {
            Setters = { new Setter(Border.BorderThicknessProperty, new Thickness(3)), new Setter(Border.BorderBrushProperty, Brushes.Orange) },
        });
        window.Styles.Add(new Style(border => border.OfType<Border>().Class("dim"))
        {
            Setters = { new Setter(Border.OpacityProperty, 0.5) },
        });
        window.Show();
        Settle(window);

        Assert.Equal(new[] { "pill", "bright" }, Find<Border>(visuals, border => border.Classes.Contains("pill")).Classes);

        // Source="/Assets/logo.png": an Avalonia resource of the component's assembly
        var logo = Find<Image>(visuals);
        Assert.Same(logo, visuals.Logo); // @ref
        Assert.Equal(new PixelSize(96, 96), Assert.IsType<Bitmap>(logo.Source).PixelSize);
        Assert.Equal("logo.png → 96×96", visuals.LogoStatus); // the [Effect] method saw the decoded image
        Assert.True(logo.Bounds.Width > 0 && logo.Bounds.Height > 0); // laid out and rendered
        Assert.Same(logo.Source, ArazorRuntime.LoadImage("/Assets/logo.png", typeof(Visuals).Assembly)); // decoded once, shared

        Assert.NotNull(Find<PathIcon>(visuals).Data);
        Assert.Equal(TransformOperations.Parse("rotate(-8deg)").Value, Assert.IsType<TransformOperations>(Find<Avalonia.Controls.Shapes.Ellipse>(visuals).RenderTransform).Value);

        // Classes="pill @(Bright ? "bright" : "dim")": the .pill style matched, and the names follow the state
        var pill = Find<Border>(visuals, border => border.Classes.Contains("pill"));
        Assert.Equal(new[] { "pill", "bright" }, pill.Classes);
        Assert.Equal(new Thickness(3), pill.BorderThickness);
        Assert.Same(Brushes.Orange, pill.BorderBrush);
        Click(window, Find<ToggleButton>(visuals));
        Assert.Equal(new[] { "pill", "dim" }, pill.Classes);
        Assert.Equal(0.5, pill.Opacity);
        Assert.Equal(new Thickness(3), pill.BorderThickness); // the static class is still there

        window.Close();
    }

    [AvaloniaFact]
    public void FocusWhenShown_focuses_a_control_once_it_is_in_a_window_and_has_a_size()
    {
        var panel = new StackPanel();
        var window = Show(panel);

        // not in a window yet: it gets the focus once it has joined it and been laid out
        var first = new TextBox();
        ArazorRuntime.FocusWhenShown(first);
        Assert.Null(Focused(window));
        panel.Children.Add(first);
        RunQueued(window);
        Assert.Same(first, Focused(window));

        // in a window already: in the next pass
        var second = new TextBox();
        panel.Children.Add(second);
        ArazorRuntime.FocusWhenShown(second);
        RunQueued(window);
        Assert.Same(second, Focused(window));

        // once: a control that is only taken out and put back does not take the focus again. A dialog shown by
        // @if needs no more: it is a new control every time it is shown.
        var other = new TextBox();
        panel.Children.Add(other);
        ArazorRuntime.FocusWhenShown(other);
        RunQueued(window);
        Assert.Same(other, Focused(window));
        panel.Children.Remove(second);
        panel.Children.Add(second);
        RunQueued(window);
        Assert.NotSame(second, Focused(window));

        // one that never gets a size is left alone: no exception, simply no focus
        var invisible = new TextBox { IsVisible = false };
        ArazorRuntime.FocusWhenShown(invisible);
        panel.Children.Add(invisible);
        RunQueued(window);
        Assert.NotSame(invisible, Focused(window));
        window.Close();
    }

    [AvaloniaFact]
    public void MainView_dialogs_lie_over_the_page_and_keep_the_keyboard_inside()
    {
        var view = new MainView();
        var window = Show(view, 620, 2200);
        var root = Find<Panel>(view);
        Button Ask(string content) => Find<Button>(view, button => Equals(button.Content, content));
        var askDelete = Ask("删除…");
        static bool Inside(Control? control, Control scope)
        {
            for (var current = control; current != null; current = current.Parent as Control)
                if (ReferenceEquals(current, scope)) return true;
            return false;
        }

        Click(window, askDelete);
        var dialog = Maybe<ConfirmDialog>(view);
        Assert.Equal("delete", view.Dialog);
        Assert.NotNull(dialog);
        var dimming = Find<Border>(dialog);
        var cancel = Find<Button>(dialog, button => Equals(button.Content, "取消"));
        var confirm = Find<Button>(dialog, button => Equals(button.Content, "删除"));

        // the last child of the root Panel and as large as the page: it lies over everything
        Assert.Same(dialog, root.Children[^1]);
        Assert.Equal(root.Bounds.Width, dimming.Bounds.Width);
        Assert.Equal(root.Bounds.Height, dimming.Bounds.Height);

        // @autofocus gives it the focus, and TabNavigation="Cycle" keeps Tab inside
        RunQueued(window);
        Assert.Same(cancel, Focused(window));
        for (var i = 0; i < 4; i++)
        {
            Key(window, PhysicalKey.Tab);
            Assert.True(Inside(Focused(window), dialog), $"Tab reached {Focused(window)?.GetType().Name} outside the dialog");
        }

        // the mouse: a click on the box itself does not close the dialog
        Click(window, Find<TextBlock>(view, text => text.Text == "删除这项？"));
        Assert.Equal("delete", view.Dialog);

        // …and one where a button of the page lies lands on the dimming area. That closes the dialog;
        // the button underneath does not get it (it would open the dialog again)
        Click(window, askDelete);
        Assert.Equal("", view.Dialog);
        Assert.Equal("已取消", view.DialogStatus);

        Click(window, askDelete); // the page takes input again
        Assert.Equal("delete", view.Dialog);
        Key(window, PhysicalKey.Escape);
        Assert.Equal("", view.Dialog);
        Assert.Equal("已取消", view.DialogStatus);

        Click(window, askDelete);
        Click(window, Find<Button>(view, button => Equals(button.Content, "删除"))); // a new dialog: new controls
        Assert.Equal("", view.Dialog);
        Assert.Equal("已删除", view.DialogStatus);

        // the same component with a body: what the page writes between its tags, bound to the state of the page
        Click(window, Ask("新建文件夹…"));
        var withBody = Maybe<ConfirmDialog>(view);
        Assert.Equal("create", view.Dialog);
        Assert.NotNull(withBody);
        var name = Maybe<TextBox>(withBody); // the page has other TextBoxes (Echo): the one in this dialog
        Assert.NotNull(name);
        Click(window, name);
        Type(window, name, "相册 2026");
        Assert.Equal("相册 2026", view.NewFolder);
        Click(window, Find<Button>(view, button => Equals(button.Content, "创建")));
        Assert.Equal("", view.Dialog);
        Assert.Equal("创建了：相册 2026", view.DialogStatus);

        // closed: the dialog is gone with its controls
        Assert.Null(Maybe<ConfirmDialog>(view));

        // the README shows this one: a window the size of the demo window, the dialog in the middle of it
        var small = new MainView();
        var shot = Show(small, 620, 700);
        small.Dialog = "delete";
        RunQueued(shot);
        Assert.Same(Find<Button>(small, button => Equals(button.Content, "取消")), Focused(shot));
        SaveScreenshot(shot, "arazor-dialog");
        shot.Close();
        window.Close();
    }

    [AvaloniaFact]
    public async Task State_and_collections_written_from_another_thread_update_the_view_on_the_UI_thread()
    {
        Exception? unhandled = null;
        void OnUnhandledException(object? sender, DispatcherUnhandledExceptionEventArgs e)
        {
            unhandled = e.Exception;
            e.Handled = true;
        }
        Dispatcher.UIThread.UnhandledException += OnUnhandledException;
        try
        {
            // a [State] of a component, written where no dispatcher is running
            var counter = new Counter { Title = "written from another thread" };
            var counterWindow = Show(counter);
            var countText = Find<TextBlock>(counter, text => text.FontSize == 36);
            await Task.Run(() => counter.Count = 7, TestContext.Current.CancellationToken);
            await WaitForAsync(() => countText.Text == "7");
            Assert.Equal("7", countText.Text);

            // a ReactiveList that a @foreach shows
            var todo = new TodoApp();
            var todoWindow = Show(Hosting(todo));
            await Task.Run(() => todo.Store.Items.Add(new TodoItem(4, "来自后台线程", false)), TestContext.Current.CancellationToken);
            await WaitForAsync(() => FindAll<CheckBox>(todo).Length == 4);
            var rows = FindAll<CheckBox>(todo);
            Assert.Equal(4, rows.Length);
            Assert.Equal("来自后台线程", rows[3].Content);
            Assert.Equal("剩余 2 项 / 共 4 项", Find<TextBlock>(todo, text => text.Text != null && text.Text.Contains("剩余")).Text);

            Assert.Null(unhandled);
            counterWindow.Close();
            todoWindow.Close();
        }
        finally
        {
            Dispatcher.UIThread.UnhandledException -= OnUnhandledException;
        }
    }

    /// <summary>Runs what other threads posted to the UI thread until the condition holds (or gives up).</summary>
    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void A_block_at_the_start_of_a_row_follows_its_item_and_belongs_to_the_row()
    {
        var view = new RowBlocks();
        var items = view.Items;
        items.Add(new TodoItem(1, "a", false));
        items.Add(new TodoItem(2, "b", false));
        items.Add(new TodoItem(3, "c", false));
        var window = Show(view);
        var panel = Find<StackPanel>(view);
        string Texts() => string.Join(" ", panel.Children.Select(control => control is CheckBox box ? "[" + box.Content + "]" : ((TextBlock)control).Text));
        Assert.Equal("head [a] [b] [c] tail", Texts());

        Click(window, FindAll<CheckBox>(view)[1]); // b is done: its row now starts with a text
        Assert.Equal("head [a] done: b [b] [c] tail", Texts());

        items.RemoveAt(0); // the row before it is gone: the text at the start of b's row stays
        Assert.Equal("head done: b [b] [c] tail", Texts());

        items.Move(1, 0); // c to the front, past the row that starts with a text
        Assert.Equal("head [c] done: b [b] tail", Texts());

        items.Add(new TodoItem(4, "d", true)); // a row that starts with a text, placed before the "tail"
        Assert.Equal("head [c] done: b [b] done: d [d] tail", Texts());

        items[1].Done = false; // b's row loses the text at its start
        Assert.Equal("head [c] [b] done: d [d] tail", Texts());

        items.Clear();
        Assert.Equal("head tail", Texts());
        window.Close();
    }

    [AvaloniaFact]
    public void An_object_that_reports_changes_is_followed_from_a_state_and_from_a_derived_value()
    {
        // "dirty" is derived from what another derived value hands out, and that is the same object before and after
        // the change: the bindings have to see inside it, or the page keeps saying it is clean.
        var view = new FollowedObject();
        var window = Show(view);
        string[] Texts() => FindAll<TextBlock>(view).Select(text => text.Text ?? string.Empty).ToArray();

        Assert.Equal(["item: 0", "score 0", "dirty: False"], Texts());

        view.SetScore(3); // the same object, changed inside
        Assert.Equal(["item: 3", "score 3", "dirty: True"], Texts());

        view.SetScore(0);
        Assert.Equal(["item: 0", "score 0", "dirty: False"], Texts());
        window.Close();
    }

    [AvaloniaFact]
    public async Task An_async_effect_awaits_until_it_has_to_run_again_and_everything_ends_when_the_component_is_let_go_of()
    {
        var view = new AsyncEffects();
        var window = Show(view);
        try
        {
            Assert.Equal(["keep 0", "load 0"], view.Log);
            Assert.True(view.TokenFromMount.CanBeCanceled);

            view.Version = 1; // both effects read it: what their first runs left going ends first, then they run again
            Assert.True(view.Log.IndexOf("let go 0") < view.Log.IndexOf("keep 1"));
            Assert.Contains("load 1", view.Log);
            await WaitForAsync(() => view.Status == "loaded 1");
            await WaitForAsync(() => view.Log.Contains("cancelled 0")); // the run before was told to stop

            view.Dispose();
            Assert.True(view.TokenFromMount.IsCancellationRequested);
            await WaitForAsync(() => view.Log.Contains("let go 1") && view.Log.Contains("cancelled 1"));
            var log = view.Log.ToArray();
            await Task.Delay(50, TestContext.Current.CancellationToken);
            Assert.Equal(log, view.Log.ToArray()); // and nothing goes on after it
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Closing_a_window_lets_go_of_the_components_in_it()
    {
        // Nothing takes them out: a window that closed is not a tree any more. They would go on, with their effects
        // and what those started, for as long as the process does.
        var view = new Lifecycle();
        var window = Show(view);
        var leaf = Find<LifecycleLeaf>(view);
        Assert.False(view.TokenFromMount.IsCancellationRequested);

        window.Close();

        Assert.Equal(["leaf", "parent"], view.Log); // the one deepest in the window first
        Assert.Equal((1, 1), (view.Unmounts, leaf.Unmounts));
        Assert.True(view.TokenFromMount.IsCancellationRequested);
    }

    [AvaloniaFact]
    public void Components_in_a_window_are_let_go_of_whatever_holds_them()
    {
        var log = new List<string>();
        var window = Show(new Grid { Children = { new LifecycleLeaf { Log = log } } });
        var leaf = Find<LifecycleLeaf>(window);

        window.Close();

        Assert.Equal(1, leaf.Unmounts);
        Assert.Equal(["leaf"], log);
    }

    [AvaloniaFact]
    public void A_window_that_is_kept_open_keeps_its_components()
    {
        var view = new Lifecycle();
        var window = Show(view);
        var keep = true;
        window.Closing += (_, args) => args.Cancel = keep; // what a confirmation before closing does

        window.Close();
        Assert.Empty(view.Log);
        Assert.False(view.TokenFromMount.IsCancellationRequested);

        keep = false;
        window.Close();
        Assert.Equal(["leaf", "parent"], view.Log);
    }

    [AvaloniaFact]
    public void What_was_taken_out_of_a_window_before_it_closed_is_not_let_go_of_twice()
    {
        var view = new Lifecycle();
        var window = Show(view);
        var leaf = Find<LifecycleLeaf>(view);

        view.Child = false; // taken out by @if
        Assert.Equal(["leaf"], view.Log);
        window.Close();

        Assert.Equal(["leaf", "parent"], view.Log);
        Assert.Equal(1, leaf.Unmounts);
    }
}
