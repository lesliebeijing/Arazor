using System.Diagnostics;
using System.Text.Json.Nodes;
using Xunit;

namespace Forge.Tests;

public sealed class DapProbeTests
{
    private readonly ITestOutputHelper _output;

    public DapProbeTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public async Task Dotnet_build_of_the_debug_fixture_returns_a_runnable_target_path()
    {
        var target = await DebugFixture.BuildDebugAsync(_output);
        var start = new ProcessStartInfo(LspProbeClient.DotnetPath())
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = DebugFixture.Root,
        };
        start.ArgumentList.Add(target);
        using var process = Process.Start(start)!;
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        var stdout = await stdoutTask;
        var stderr = await stderrTask;
        Assert.Equal(0, process.ExitCode);
        Assert.Contains("forge-debug-fixture: result=10 after=11", stdout);
        _output.WriteLine($"built={target}; run output={stdout.Trim()}; stderr={stderr.Trim()}");
    }

    [Fact]
    public async Task Dap_hits_an_arazor_breakpoint_reports_locals_steps_and_then_breaks_in_csharp()
    {
        var netcoredbg = DebugFixture.GetNetcoredbg();
        var target = await DebugFixture.BuildDebugAsync(_output);
        var arazor = DebugFixture.ArazorSource;
        var program = DebugFixture.ProgramSource;

        await using var dap = await DapProbeClient.StartAsync(netcoredbg);
        var capabilities = await dap.InitializeAsync();
        Assert.True(capabilities["supportsConfigurationDoneRequest"]?.GetValue<bool>());
        Assert.True(capabilities["supportsConditionalBreakpoints"]?.GetValue<bool>());
        _output.WriteLine("adapter capabilities: " + string.Join(", ", capabilities.Select(pair => pair.Key)));

        await dap.RequestAsync("launch", new
        {
            program = target,
            cwd = DebugFixture.Root,
            args = Array.Empty<string>(),
            justMyCode = false,
        });
        await dap.WaitForEventAsync("initialized");

        var arazorBreakpoints = await dap.RequestAsync("setBreakpoints", new
        {
            source = new { path = arazor },
            breakpoints = new[] { new { line = 6 } },
        });
        Assert.NotNull(arazorBreakpoints?["breakpoints"]?.AsArray());
        var csharpBreakpoints = await dap.RequestAsync("setBreakpoints", new
        {
            source = new { path = program },
            breakpoints = new[] { new { line = 5 } },
        });
        Assert.NotNull(csharpBreakpoints?["breakpoints"]?.AsArray());
        await dap.RequestAsync("configurationDone", new { });

        var stopped = await dap.WaitForEventAsync("stopped",
            message => message["body"]?["reason"]?.GetValue<string>() == "breakpoint", 30000);
        var stoppedBody = stopped["body"]!.AsObject();
        var threadId = stoppedBody["threadId"]!.GetValue<int>();
        Assert.Equal("breakpoint", stoppedBody["reason"]!.GetValue<string>());
        var frames = await StackAsync(dap, threadId);
        var top = frames[0]!.AsObject();
        Assert.Equal(6, top["line"]!.GetValue<int>());
        Assert.Equal(Path.GetFullPath(arazor), Path.GetFullPath(top["source"]!["path"]!.GetValue<string>()));
        Assert.Contains("ProbeComponent", top["name"]!.GetValue<string>());
        Assert.Contains(dap.Events, message =>
            message["event"]?.GetValue<string>() == "breakpoint" &&
            message["body"]?["breakpoint"]?["verified"]?.GetValue<bool>() == true &&
            message["body"]?["breakpoint"]?["source"]?["path"]?.GetValue<string>() == arazor);

        var scopes = await dap.RequestAsync("scopes", new { frameId = top["id"]!.GetValue<int>() });
        var locals = scopes!["scopes"]!.AsArray().First(scope =>
            scope?["name"]?.GetValue<string>() == "Locals");
        var vars = await dap.RequestAsync("variables", new
        {
            variablesReference = locals!["variablesReference"]!.GetValue<int>(),
        });
        AssertVariable(vars, "a", "2");
        AssertVariable(vars, "b", "3");
        AssertVariable(vars, "sum", "0");

        var evaluated = await dap.RequestAsync("evaluate", new
        {
            expression = "a + b",
            frameId = top["id"]!.GetValue<int>(),
            context = "watch",
        });
        Assert.Equal("5", evaluated!["result"]!.GetValue<string>());

        await dap.RequestAsync("next", new { threadId });
        var stepStopped = await dap.WaitForEventAsync("stopped",
            message => message["body"]?["reason"]?.GetValue<string>() == "step", 30000);
        var steppedFrames = await StackAsync(dap, stepStopped["body"]!["threadId"]!.GetValue<int>());
        Assert.Equal(7, steppedFrames[0]!["line"]!.GetValue<int>());
        var stepScopes = await dap.RequestAsync("scopes", new { frameId = steppedFrames[0]!["id"]!.GetValue<int>() });
        var stepLocals = stepScopes!["scopes"]!.AsArray().First(scope =>
            scope?["name"]?.GetValue<string>() == "Locals");
        var stepVars = await dap.RequestAsync("variables", new
        {
            variablesReference = stepLocals!["variablesReference"]!.GetValue<int>(),
        });
        AssertVariable(stepVars, "sum", "5");

        await dap.RequestAsync("continue", new { threadId });
        var csharpStopped = await dap.WaitForEventAsync("stopped",
            message => message["body"]?["reason"]?.GetValue<string>() == "breakpoint", 30000);
        var csharpFrames = await StackAsync(dap, csharpStopped["body"]!["threadId"]!.GetValue<int>());
        var csharpTop = csharpFrames[0]!.AsObject();
        Assert.Equal(5, csharpTop["line"]!.GetValue<int>());
        Assert.Equal(Path.GetFullPath(program), Path.GetFullPath(csharpTop["source"]!["path"]!.GetValue<string>()));

        await dap.RequestAsync("continue", new { threadId });
        var finalOutput = await dap.WaitForEventAsync("output",
            message => message["body"]?["output"]?.GetValue<string>().Contains("result=10", StringComparison.Ordinal) == true, 30000);
        Assert.NotNull(finalOutput["body"]?["output"]);
        var exited = await dap.WaitForEventAsync("exited", null, 30000);
        Assert.Equal(0, exited["body"]?["exitCode"]?.GetValue<int>());
        _output.WriteLine($"arazor bp line=6 -> top={top["name"]}; locals a=2,b=3,sum=0; evaluate a+b=5; " +
                          $"step -> line={steppedFrames[0]!["line"]}; sum=5; next stop C# line=5; " +
                          $"exit={exited["body"]?["exitCode"]}");
    }

    [Fact]
    public async Task Avalonia_app_hits_arazor_onmount_breakpoint_and_disconnect_terminates_the_debuggee()
    {
        var netcoredbg = DebugFixture.GetNetcoredbg();
        var appDirectory = Path.Combine(LspProbeClient.RepoRoot(), "samples", "Forge", "Probes");
        var target = Path.Combine(appDirectory, "bin", "Debug", "net10.0", "Forge.Probes.dll");
        Assert.True(File.Exists(target), "Build Forge.Probes before running the Avalonia debugger probe: " + target);
        var source = Path.Combine(appDirectory, "ProbeView.arazor");

        await using var dap = await DapProbeClient.StartAsync(netcoredbg);
        await dap.InitializeAsync();
        await dap.RequestAsync("launch", new
        {
            program = target,
            cwd = appDirectory,
            args = Array.Empty<string>(),
            justMyCode = false,
        });
        await dap.WaitForEventAsync("initialized");
        await dap.RequestAsync("setBreakpoints", new
        {
            source = new { path = source },
            breakpoints = new[] { new { line = 27 } },
        });
        await dap.RequestAsync("configurationDone", new { });
        var stopped = await dap.WaitForEventAsync("stopped",
            message => message["body"]?["reason"]?.GetValue<string>() == "breakpoint", 60000);
        var threadId = stopped["body"]!["threadId"]!.GetValue<int>();
        var frames = await StackAsync(dap, threadId);
        var top = frames[0]!.AsObject();
        Assert.Equal(27, top["line"]!.GetValue<int>());
        Assert.Equal(Path.GetFullPath(source), Path.GetFullPath(top["source"]!["path"]!.GetValue<string>()));
        Assert.Contains("ProbeView.OnMount", top["name"]!.GetValue<string>());

        var processPid = dap.Events
            .Where(message => message["event"]?.GetValue<string>() == "process")
            .Select(message => message["body"]?["systemProcessId"]?.GetValue<int>())
            .Where(pid => pid is not null)
            .Select(pid => pid!.Value)
            .FirstOrDefault();
        Assert.NotEqual(0, processPid);
        Assert.True(ProcessExists(processPid));

        await dap.RequestAsync("disconnect", new { restart = false, terminateDebuggee = true }, 15000);
        var deadline = Environment.TickCount64 + 10000;
        while (ProcessExists(processPid) && Environment.TickCount64 < deadline) await Task.Delay(50);
        Assert.False(ProcessExists(processPid), "netcoredbg disconnect should terminate the Avalonia debuggee.");
        _output.WriteLine($"Avalonia breakpoint at ProbeView.OnMount line 27; pid={processPid}; disconnect terminated it.");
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

    private static async Task<JsonArray> StackAsync(DapProbeClient dap, int threadId)
    {
        var trace = await dap.RequestAsync("stackTrace", new { threadId, levels = 20 });
        return trace!["stackFrames"]!.AsArray();
    }

    private static void AssertVariable(JsonObject? variables, string name, string expected)
    {
        var variable = variables?["variables"]!.AsArray()
            .FirstOrDefault(item => item?["name"]?.GetValue<string>() == name);
        Assert.NotNull(variable);
        Assert.Equal(expected, variable!["value"]!.GetValue<string>());
    }
}
