using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using AvaloniaEdit;
using Xunit;

namespace Forge.Tests;

public sealed class ForgeCSharpLspTests
{
    [AvaloniaFact]
    public async Task C_sharp_documents_hover_and_jump_to_local_variables()
    {
        using var ui = await ForgeLspUi.OpenAsync(Path.Combine(
            LspProbeClient.RepoRoot(), "samples", "Forge", "Probes", "Fixtures", "Forge.DebugFixture"));
        var view = ui.View;
        Assert.StartsWith("LSP: 就绪", view.LspStatus);
        var program = Path.Combine(ui.WorkspacePath, "Program.cs");
        var text = await File.ReadAllTextAsync(program);
        await view.OpenFileAsync(program);
        TestUi.Settle(ui.Window);
        var editor = TestUi.Find<TextEditor>(ui.Window);
        var declaration = text.IndexOf("var result", StringComparison.Ordinal) + "var ".Length;
        editor.CaretOffset = declaration;
        TestUi.Settle(ui.Window);

        for (var attempt = 0; attempt < 20 && !view.HoverVisible; attempt++)
        {
            await view.RequestHoverAtCaretAsync();
            TestUi.Settle(ui.Window);
            if (view.HoverVisible) break;
            await Task.Delay(250);
            TestUi.Settle(ui.Window);
        }
        Assert.True(view.HoverVisible, view.StatusMessage);
        Assert.Contains("result", view.HoverText, StringComparison.Ordinal);
        Assert.Contains("int", view.HoverText, StringComparison.Ordinal);
        TestUi.Settle(ui.Window);
        Assert.NotNull(view.HoverPanel);
        Assert.True(view.HoverPanel!.Bounds.Width > 0);
        Assert.Equal(view.HoverLeft, Avalonia.Controls.Canvas.GetLeft(view.HoverPanel), 1);
        Assert.True(view.HoverLeft < editor.Bounds.Width / 2, $"hover is still on the right: {view.HoverLeft}");
        Assert.True(view.HoverTop < editor.Bounds.Height / 2, $"hover is far from the source line: {view.HoverTop}");

        var usage = text.IndexOf("result + 1", StringComparison.Ordinal);
        editor.CaretOffset = usage;
        TestUi.Settle(ui.Window);
        await view.GoToDefinitionAsync();
        TestUi.Settle(ui.Window);
        Assert.Equal(program, view.ActiveTab!.FilePath);
        Assert.Equal(declaration, editor.SelectionStart);
        Assert.Equal("result".Length, editor.SelectionLength);

        editor.CaretOffset = usage;
        TestUi.Settle(ui.Window);
        var caret = editor.TextArea.Caret.CalculateCaretRectangle();
        var inWindow = editor.TextArea.TextView.TranslatePoint(new Point(caret.X + 2, caret.Y + caret.Height / 2), ui.Window);
        Assert.NotNull(inWindow);
        var modifier = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
        ui.Window.MouseMove(inWindow.Value, modifier);
        TestUi.Settle(ui.Window);
        TestUi.WaitUntil(() => view.HoverText.Contains("单击", StringComparison.Ordinal), 10000);
        ui.Window.MouseDown(inWindow.Value, MouseButton.Left, modifier);
        ui.Window.MouseUp(inWindow.Value, MouseButton.Left, modifier);
        TestUi.WaitUntil(() => editor.SelectionStart == declaration && editor.SelectionLength == "result".Length, 10000);

        var edited = text.Replace("var after = result + 1;",
            "var after = result + 1;\nvar delta = after * 2;\nConsole.WriteLine(delta);", StringComparison.Ordinal);
        editor.Document.Text = edited;
        TestUi.Settle(ui.Window);
        await Task.Delay(350);
        TestUi.Settle(ui.Window);
        var deltaUsage = edited.IndexOf("Console.WriteLine(delta)", StringComparison.Ordinal) + "Console.WriteLine(".Length;
        editor.CaretOffset = deltaUsage;
        TestUi.Settle(ui.Window);
        for (var attempt = 0; attempt < 20 && !view.HoverText.Contains("delta", StringComparison.Ordinal); attempt++)
        {
            await view.RequestHoverAtCaretAsync();
            TestUi.Settle(ui.Window);
            if (view.HoverText.Contains("delta", StringComparison.Ordinal)) break;
            await Task.Delay(250);
            TestUi.Settle(ui.Window);
        }
        Assert.Contains("delta", view.HoverText, StringComparison.Ordinal);
        await view.GoToDefinitionAsync();
        TestUi.Settle(ui.Window);
        Assert.Equal(edited.IndexOf("var delta", StringComparison.Ordinal) + "var ".Length, editor.SelectionStart);
    }
}
