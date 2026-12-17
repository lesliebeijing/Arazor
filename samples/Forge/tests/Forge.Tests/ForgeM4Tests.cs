using Avalonia.Headless.XUnit;
using Avalonia.Input;
using AvaloniaEdit;
using Forge.Debugging;
using System.Diagnostics;
using Xunit;

namespace Forge.Tests;

public sealed class ForgeM4Tests
{
    [AvaloniaFact]
    public async Task Debugger_hits_arazor_breakpoint_and_shows_locals_stack_and_evaluation()
    {
        if (NetcoredbgLocator.Find() == null)
            Assert.Skip("Set FORGE_NETCOREDBG to run the Forge debugger UI tests.");
        using var ui = await ForgeLspUi.OpenAsync(
            Path.Combine(LspProbeClient.RepoRoot(), "samples", "Forge", "Probes", "Fixtures", "Forge.DebugFixture"),
            enableLanguageServer: false);
        var view = ui.View;
        var source = Path.Combine(ui.WorkspacePath, "ProbeComponent.arazor");
        await view.OpenFileAsync(source);
        TestUi.Settle(ui.Window);
        var editor = TestUi.Find<TextEditor>(ui.Window);
        editor.CaretOffset = editor.Document.GetLineByNumber(6).Offset;
        TestUi.Settle(ui.Window);

        TestUi.Key(ui.Window, PhysicalKey.F9);
        TestUi.WaitUntil(() => view.Breakpoints.Any(breakpoint => breakpoint.FilePath == source && breakpoint.Line == 6), 3000);
        Assert.True(await view.BuildCurrentProjectAsync(), view.StatusMessage);
        Assert.NotNull(view.BuildTargetPath);

        await view.DebugContinueOrStartAsync();
        TestUi.WaitUntil(() => view.DebugStopped && view.DebugStackFrames.Count > 0, 30000);
        try
        {
            TestUi.WaitUntil(() => view.DebugVariables.Count > 0, 5000);
        }
        catch (Exception)
        {
            throw new Xunit.Sdk.XunitException(
                $"vars={view.DebugVariables.Count} status={view.StatusMessage} debug={view.DebugStatus} " +
                $"threads={view.DebugThreads.Count} frames={view.DebugStackFrames.Count}");
        }
        Assert.True(view.DebugSessionActive);
        Assert.Equal("debug", view.BottomMode);
        Assert.True(view.ProblemsVisible);
        var top = view.DebugStackFrames[0];
        Assert.Equal(source, top.FilePath);
        Assert.Equal(6, top.Line);
        Assert.Contains("ProbeComponent.Compute", top.Name, StringComparison.Ordinal);
        Assert.Contains(view.DebugVariables, variable => variable.Name == "a" && variable.Value == "2");
        Assert.Contains(view.DebugVariables, variable => variable.Name == "b" && variable.Value == "3");
        Assert.Contains(view.Breakpoints, breakpoint => breakpoint.FilePath == source && breakpoint.Line == 6 && breakpoint.Verified);

        TestUi.WaitUntil(() => view.DebugConsoleLines.Any(line => line.Contains("forge-debug-fixture: begin", StringComparison.Ordinal)), 5000);
        var evaluation = await view.EvaluateDebugExpressionAsync("a + b");
        Assert.NotNull(evaluation);
        Assert.Equal("5", evaluation!.Result);
        var session = view.ActiveDebugSession;
        Assert.NotNull(session);
        var processId = session!.ProcessId;

        await view.DebugStepOverAsync();
        TestUi.WaitUntil(() => view.DebugStopped && view.DebugStackFrames.Count > 0 && view.DebugStackFrames[0].Line == 7, 15000);
        TestUi.WaitUntil(() => view.DebugVariables.Any(variable => variable.Name == "sum" && variable.Value == "5"), 10000);

        await view.DebugContinueOrStartAsync();
        TestUi.WaitUntil(() => !view.DebugSessionActive, 15000);
        Assert.False(view.DebugStopped);
        Assert.False(ProcessExists(processId));
        Assert.Contains(view.DebugConsoleLines, line => line.Contains("result=10", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task Stop_debugging_terminates_the_debuggee_and_clears_the_session()
    {
        if (NetcoredbgLocator.Find() == null)
            Assert.Skip("Set FORGE_NETCOREDBG to run the Forge debugger UI tests.");
        using var ui = await ForgeLspUi.OpenAsync(
            Path.Combine(LspProbeClient.RepoRoot(), "samples", "Forge", "Probes", "Fixtures", "Forge.DebugFixture"),
            enableLanguageServer: false);
        var view = ui.View;
        var source = Path.Combine(ui.WorkspacePath, "ProbeComponent.arazor");
        await view.OpenFileAsync(source);
        TestUi.Settle(ui.Window);
        await view.ToggleBreakpointAsync(source, 6);
        await view.DebugContinueOrStartAsync();
        TestUi.WaitUntil(() => view.DebugStopped, 30000);
        var session = view.ActiveDebugSession;
        Assert.NotNull(session);
        var processId = session!.ProcessId;
        await view.StopDebuggingAsync();
        TestUi.Settle(ui.Window);
        Assert.False(view.DebugSessionActive);
        Assert.False(view.DebugStopped);
        Assert.Null(view.ActiveDebugSession);
        Assert.False(ProcessExists(processId));
    }

    [AvaloniaFact]
    public async Task Breakpoints_are_saved_to_the_state_file()
    {
        using var ui = ForgeUi.Open();
        await ui.View.OpenWorkspaceAsync(ui.WorkspacePath);
        var path = Path.Combine(ui.WorkspacePath, "sub", "Component.arazor");
        await ui.View.ToggleBreakpointAsync(path, 1);
        var saved = ui.View.Store.Load();
        Assert.Contains(saved.Breakpoints, breakpoint => breakpoint.FilePath == path && breakpoint.Line == 1);
        await ui.View.ToggleBreakpointAsync(path, 1);
        Assert.Empty(ui.View.Breakpoints);
        Assert.DoesNotContain(ui.View.Store.Load().Breakpoints, breakpoint => breakpoint.FilePath == path && breakpoint.Line == 1);
    }

    private static bool ProcessExists(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
