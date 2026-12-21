using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Arazor.Controls;
using Arazor.Tests.Fixtures.Context;
using Arazor.Tests.Fixtures.Dialogs;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// The dialog service: a confirmation, a prompt or a message is one call that awaits the answer, and a dialog of the
/// application's own (<c>Fixtures/Dialogs/NamePrompt.arazor</c>) is shown and closes itself. What lies over the window
/// takes the mouse and the keyboard: the page behind gets neither, nor its shortcuts, until the dialog closes.
/// </summary>
public sealed class DialogTests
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

    private static T? Maybe<T>(Control root) where T : Control => Descendants(root).OfType<T>().FirstOrDefault();

    /// <summary>The dialogs over a window lie in its adorner layer: visual children of it, not logical ones.</summary>
    private static DialogLayer[] Layers(Window window) => window.GetVisualDescendants().OfType<DialogLayer>().ToArray();

    private static DialogLayer Layer(Window window)
    {
        var layers = Layers(window);
        Assert.True(layers.Length > 0, "no dialog lies over the window");
        return layers[layers.Length - 1]; // the one on top
    }

    /// <summary>What the dialog says: its title and its message, not the words on its buttons.</summary>
    private static string Words(DialogLayer layer) => string.Join("\n", Descendants(layer).OfType<TextBlock>()
        .Where(text => text.Classes.Contains("dialog-title") || text.Classes.Contains("dialog-message") || text.Classes.Contains("dialog-error"))
        .Select(text => text.Text));

    private static Control? Focused(Window window) => window.FocusManager?.GetFocusedElement() as Control;

    /// <summary>Runs what the dispatcher has queued, a job posted for later included, and renders.</summary>
    private static async Task Settled()
    {
        for (var i = 0; i < 4; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
            await Task.Yield();
        }
    }

    /// <summary>
    /// Waits for what a dialog answers: what the test does is what answers it, and when nothing does, the test fails
    /// here instead of waiting for good.
    /// </summary>
    private static async Task<T> Answered<T>(Task<T> answer) => await answer.WaitAsync(TimeSpan.FromSeconds(10));

    private static async Task Answered(Task answer) => await answer.WaitAsync(TimeSpan.FromSeconds(10));

    private static Window Show(Control content)
    {
        var window = new Window { Width = 500, Height = 500, Content = content };
        window.Show();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
        return window;
    }

    private static void Release(Window window, Point at)
    {
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
        window.MouseDown(at, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(at, MouseButton.Left, RawInputModifiers.None);
    }

    private static void Click(Window window, Control control)
    {
        var center = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window);
        Assert.True(center.HasValue, "the control must be laid out and visible before it can be clicked");
        Release(window, center.Value);
    }

    private static void Press(Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        window.KeyReleaseQwerty(key, modifiers);
    }

    /// <summary>A page: a button to ask from, and a component with shortcuts that must wait while a dialog is up.</summary>
    private static (StackPanel Panel, Button Ask, Saved Saved) Page()
    {
        var ask = new Button { Content = "ask", HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top };
        var saved = new Saved();
        var panel = new StackPanel();
        panel.Children.Add(ask);
        panel.Children.Add(saved);
        return (panel, ask, saved);
    }

    [AvaloniaFact]
    public async Task A_confirmation_is_answered_by_its_buttons_by_Escape_and_by_the_dimming_area()
    {
        var (panel, ask, _) = Page();
        var window = Show(panel);

        var byButton = Dialog.Confirm(ask, "删除这项？", "删除后无法恢复。", confirmText: "删除", danger: true);
        await Settled();
        Assert.True(Dialog.IsOpen(ask));
        var layer = Layer(window);
        Assert.Equal(window.ClientSize, layer.Bounds.Size); // it covers the whole window
        var backdrop = Find<Border>(layer, part => part.Classes.Contains("dialog-backdrop"));
        Assert.Equal(window.ClientSize, backdrop.Bounds.Size); // and so does its dimming area
        Assert.Equal("删除这项？\n删除后无法恢复。", Words(layer));
        var danger = Find<Button>(layer, candidate => candidate.Classes.Contains("dialog-confirm"));
        Assert.Equal("删除", danger.Content);
        Assert.Contains("danger", danger.Classes);

        Click(window, danger);
        await Settled();
        Assert.True(await Answered(byButton));
        Assert.False(Dialog.IsOpen(ask));
        Assert.Empty(Layers(window));

        var byEscape = Dialog.Confirm(ask, "再来一次？");
        await Settled();
        Press(window, PhysicalKey.Escape);
        await Settled();
        Assert.False(await Answered(byEscape));

        var byBackdrop = Dialog.Confirm(ask, "再来一次？");
        await Settled();
        Release(window, new Point(4, 4)); // the dimming area, far from the box
        await Settled();
        Assert.False(await Answered(byBackdrop));

        // With the dimming area told not to dismiss, a release there does nothing: the button still does.
        var kept = Dialog.Confirm(ask, "再来一次？", closeOnBackdrop: false);
        await Settled();
        Release(window, new Point(4, 4));
        await Settled();
        Assert.False(kept.IsCompleted);
        Click(window, Find<Button>(Layer(window), candidate => Equals(candidate.Content, Dialog.Text.Cancel)));
        Assert.False(await Answered(kept));
    }

    [AvaloniaFact]
    public async Task A_rule_of_a_style_sheet_changes_the_face_of_a_dialog_by_the_class_of_a_part()
    {
        // The face the runtime gives is below the styles: what the sheet says of a part by its class is what shows.
        var (panel, ask, _) = Page();
        var window = new Window { Width = 500, Height = 500, Content = panel };
        window.Styles.Add(new DialogSheet()); // as an application adds its sheet, before anything is shown
        window.Show();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);

        var answer = Dialog.Confirm(ask, "问题");
        await Settled();

        var box = Find<Border>(Layer(window), part => part.Classes.Contains("dialog-box"));
        Assert.Equal(Color.FromArgb(0xFF, 0x0E, 0x74, 0x90), Assert.IsType<SolidColorBrush>(box.Background).Color);
        Assert.Equal(FontWeight.Light, Find<TextBlock>(Layer(window), text => text.Classes.Contains("dialog-title")).FontWeight);

        Press(window, PhysicalKey.Escape);
        await Answered(answer);
    }

    [AvaloniaFact]
    public async Task A_dialog_takes_the_focus_and_gives_it_back_to_what_had_it()
    {
        var (panel, ask, _) = Page();
        var window = Show(panel);
        ask.Focus();
        Assert.Equal(ask, Focused(window));

        var answer = Dialog.Confirm(ask, "问题");
        await Settled();
        var focus = Focused(window);
        Assert.NotNull(focus);
        Assert.True(ReferenceEquals(focus, Find<Button>(Layer(window), candidate => Equals(candidate.Content, Dialog.Text.Cancel))), "the first button of the dialog has the focus");

        Press(window, PhysicalKey.Escape);
        await Settled();
        Assert.Equal(ask, Focused(window));
        await Answered(answer);
    }

    [AvaloniaFact]
    public async Task A_prompt_returns_what_was_typed_and_says_what_is_wrong_with_it_before_it_closes()
    {
        var (panel, ask, _) = Page();
        var window = Show(panel);

        var answer = Dialog.Prompt(ask, "新建文件夹", "名字：", "", "文件夹名字", validate: name => name.Trim().Length == 0 ? "名字不能为空" : null);
        await Settled();
        var layer = Layer(window);
        var box = Find<TextBox>(layer);
        Assert.Equal(box, Focused(window)); // the focus goes into what is typed into

        Press(window, PhysicalKey.Enter);
        await Settled();
        Assert.False(answer.IsCompleted); // nothing typed: said so, and still open
        Assert.Contains("名字不能为空", Words(layer));

        box.Focus();
        window.KeyTextInput("notes");
        Press(window, PhysicalKey.Enter);
        await Settled();
        Assert.Equal("notes", await Answered(answer));

        var byEscape = Dialog.Prompt(ask, "再来一次？", initialText: "already");
        await Settled();
        Assert.Equal("already", Find<TextBox>(Layer(window)).Text);
        Press(window, PhysicalKey.Escape);
        Assert.Null(await Answered(byEscape));
    }

    [AvaloniaFact]
    public async Task A_message_is_shown_with_its_button_which_closes_it()
    {
        var (panel, ask, _) = Page();
        var window = Show(panel);

        var shown = Dialog.Message(ask, "提示", "好了。", "好");
        await Settled();
        var layer = Layer(window);
        Assert.Equal("提示\n好了。", Words(layer));
        Assert.Single(Descendants(layer).OfType<Button>());

        Click(window, Find<Button>(layer));
        await Answered(shown);
        Assert.Empty(Layers(window));
    }

    [AvaloniaFact]
    public async Task A_dialog_of_the_application_closes_itself_with_what_it_is_asked_for()
    {
        var (panel, ask, _) = Page();
        var window = Show(panel);

        var prompt = new NamePrompt();
        var session = Dialog.Show(ask, prompt);
        Assert.Same(prompt, session.Content);
        Assert.True(session.IsOpen);
        Press(window, PhysicalKey.Enter);
        await Settled();
        Assert.True(session.IsOpen); // Enter is not an answer here: the application's dialog says what closes it

        Click(window, Find<Button>(prompt, button => button.Name == "Never"));
        await Settled();
        Assert.Null(await Answered(session.Result));
        Assert.False(session.IsOpen);

        var second = Dialog.Show(ask, new NamePrompt());
        await Settled();
        var typed = Find<TextBox>(second.Content);
        typed.Focus();
        window.KeyTextInput("a name");
        Click(window, Find<Button>(second.Content, button => button.Name == "Ok"));
        Assert.Equal("a name", await Answered(second.Result));
    }

    [AvaloniaFact]
    public async Task While_a_dialog_is_up_the_shortcuts_of_the_page_wait()
    {
        var (panel, ask, saved) = Page();
        var window = Show(panel);

        var answer = Dialog.Confirm(ask, "先回答这个");
        await Settled();
        Press(window, PhysicalKey.S, RawInputModifiers.Control);
        await Settled();
        Assert.Equal(0, saved.Saves);

        Press(window, PhysicalKey.Escape);
        await Answered(answer);
        Press(window, PhysicalKey.S, RawInputModifiers.Control);
        Assert.Equal(1, saved.Saves);
    }

    [AvaloniaFact]
    public async Task Dialogs_stack_and_the_one_on_top_is_answered_first()
    {
        var (panel, ask, _) = Page();
        var window = Show(panel);

        var first = Dialog.Confirm(ask, "第一个");
        await Settled();
        var second = Dialog.Confirm(ask, "第二个");
        await Settled();
        Assert.Equal(2, Layers(window).Length);

        Press(window, PhysicalKey.Escape);
        await Settled();
        Assert.False(await Answered(second));
        Assert.False(first.IsCompleted);
        Assert.Single(Layers(window));

        Press(window, PhysicalKey.Escape);
        Assert.False(await Answered(first));
        Assert.False(Dialog.IsOpen(ask));
    }

    /// <summary>
    /// A dialog of the application's that closes is out of the tree for good: its component is let go of, as one taken
    /// out of a page is, whichever way the dialog was closed.
    /// </summary>
    [AvaloniaFact]
    public async Task A_dialog_of_the_application_is_let_go_of_when_its_dialog_closes()
    {
        var (panel, ask, _) = Page();
        var window = Show(panel);

        // By its own button.
        var prompt = new NamePrompt();
        var answer = Dialog.Show(ask, prompt).Result;
        Assert.False(prompt.IsDisposed);
        await Settled();
        Click(window, Find<Button>(prompt, button => button.Name == "Ok"));
        await Answered(answer);
        Assert.True(prompt.IsDisposed);

        // Dismissed with Escape.
        prompt = new NamePrompt();
        answer = Dialog.Show(ask, prompt).Result;
        Press(window, PhysicalKey.Escape);
        await Answered(answer);
        Assert.True(prompt.IsDisposed);

        // Dismissed by the dimming area.
        prompt = new NamePrompt();
        answer = Dialog.Show(ask, prompt).Result;
        await Settled();
        Release(window, new Point(4, 4));
        await Answered(answer);
        Assert.True(prompt.IsDisposed);

        // Closed by the one that showed it.
        prompt = new NamePrompt();
        Dialog.Show(ask, prompt).Close(null);
        Assert.True(prompt.IsDisposed);
        Assert.Empty(Layers(window));
    }

    [AvaloniaFact]
    public void An_owner_that_is_in_no_window_cannot_have_a_dialog_and_says_so()
    {
        var orphan = new Button();

        var said = Assert.Throws<InvalidOperationException>(() => Dialog.Show(orphan, new TextBlock { Text = "x" }));

        Assert.Contains("show the owner first", said.Message, StringComparison.OrdinalIgnoreCase);
    }
}
