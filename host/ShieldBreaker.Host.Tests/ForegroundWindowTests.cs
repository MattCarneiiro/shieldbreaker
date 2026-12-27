using System.Collections.Concurrent;
using System.Text.Json;
using ShieldBreaker.Host.Commands;

namespace ShieldBreaker.Host.Tests;

public sealed class ForegroundWindowTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "sb-foreground-" + Guid.NewGuid().ToString("N"));
    private readonly BlockingCollection<string> logs = new();
    private string? foreground;

    public ForegroundWindowTests() => Directory.CreateDirectory(root);

    public void Dispose()
    {
        logs.Dispose();
        Directory.Delete(root, recursive: true);
    }

    private MacroEnvironment Environment => new(_ => false, _ => false, () => new TimeOnly(12, 0), () => foreground);

    private MacroConfiguration Load(params object[] conditions)
    {
        string file = Path.Combine(root, MacroLaunch.FileName);
        File.WriteAllText(file, JsonSerializer.Serialize(new
        {
            version = 1,
            macros = conditions.Select((condition, index) => new
            {
                slot = index + 1,
                steps = new object[] { new { @if = condition, then = new[] { new { action = "counter.reset" } } } }
            })
        }));
        return MacroLaunch.Load(file);
    }

    private List<string> RunToEnd(MacroRunner runner, ActionRegistry registry)
    {
        SpinWait.SpinUntil(() => runner.Running is null, TimeSpan.FromSeconds(5));
        Assert.True(registry.TryRun("macro.slot1")!.Succeeded);
        var lines = new List<string>();
        while (logs.TryTake(out var line, TimeSpan.FromSeconds(5)))
        {
            lines.Add(line);
            if (line.EndsWith("finished.", StringComparison.Ordinal)) return lines;
        }
        throw new TimeoutException("The macro did not end.");
    }

    [Fact]
    public void LoadsAForegroundCheckByProcessName()
    {
        var loaded = Load(new { foreground = "notepad" }, new { foreground = "Some App-2.0_x" });
        Assert.Empty(loaded.Warnings);
        Assert.Equal("Run macro: if notepad is in the foreground then [counter.reset]",
            MacroLaunch.Describe(loaded.Macros[0]));
        Assert.Equal(new ProcessInForeground("Some App-2.0_x"), loaded.Macros[1].Steps[0].If);
    }

    [Fact]
    public void RejectsForegroundChecksThatAreNotOnePlainProcessName()
    {
        foreach (object condition in new object[]
        {
            new { foreground = "notepad.exe" }, new { foreground = "NOTEPAD.EXE" }, new { foreground = "" },
            new { foreground = @"C:\Windows\notepad" }, new { foreground = "note*" }, new { foreground = 1 },
            new { foreground = new[] { "notepad" } }, new { foreground = new string('a', 65) },
            new { foreground = "notepad", running = "notepad" }, new { foreground = "notepad", title = "Private" },
            new { title = "Private" }
        })
        {
            var loaded = Load(condition);
            Assert.Empty(loaded.Macros);
            Assert.StartsWith("Skipped macro slot 1", Assert.Single(loaded.Warnings), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void TheMacroFollowsTheWindowInFrontAndLogsOnlyTheConfiguredName()
    {
        var runner = new MacroRunner(_ => Task.CompletedTask, logs.Add, Environment);
        var registry = ActionRegistry.CreateDemo(macros:
        [
            new Macro(1, [new MacroStep(null, If: new ProcessInForeground("notepad"),
                Then: [new MacroStep("counter.increment")], Else: [new MacroStep("counter.reset")])])
        ], macroRunner: runner);
        foreach (string id in new[] { "macro.slot1", "counter.increment", "counter.reset" }) registry.SetAllowed(id, true);

        foreach (var (current, expected) in new (string?, string)[]
        {
            ("Notepad", "then"), ("PrivateApp", "else"), (null, "else"), ("notepad", "then"), ("notepad2", "else")
        })
        {
            foreground = current;
            var lines = RunToEnd(runner, registry);
            Assert.Equal($"Macro slot 1 step 1: notepad is in the foreground is {(expected == "then" ? "true" : "false")}, " +
                $"running the {expected} branch.", lines[0]);
            Assert.DoesNotContain(lines, line => line.Contains("PrivateApp", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void TheConditionIsReadWhenItsStepIsReached()
    {
        var pause = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new MacroRunner(_ => pause.Task, logs.Add, Environment);
        var registry = ActionRegistry.CreateDemo(macros:
        [
            new Macro(1, [new MacroStep(null, 1000), new MacroStep(null, If: new ProcessInForeground("notepad"),
                Then: [new MacroStep("counter.increment")])])
        ], macroRunner: runner);
        registry.SetAllowed("macro.slot1", true);
        registry.SetAllowed("counter.increment", true);

        foreground = "explorer";
        Assert.True(registry.TryRun("macro.slot1")!.Succeeded);
        foreground = "Notepad";
        pause.SetResult();
        Assert.True(logs.TryTake(out var line, TimeSpan.FromSeconds(5)));
        Assert.Equal("Macro slot 1 step 2: notepad is in the foreground is true, running the then branch.", line);
        SpinWait.SpinUntil(() => runner.Running is null, TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void AnEnvironmentWithoutAForegroundSourceNeverMatches()
    {
        var environment = new MacroEnvironment(_ => true, _ => true, () => new TimeOnly(12, 0));
        Assert.False(new ProcessInForeground("notepad").Evaluate(environment));
    }

    [Fact]
    public void TheConsoleCommandWaitsForTheOwnerToSwitchWindows()
    {
        var events = new List<string>();
        foreground = "WindowsTerminal";
        var dispatcher = new CommandDispatcher(new HostCommands(new HostRuntime(TimeProvider.System)),
            new WindowCommands(() => foreground, span =>
            {
                events.Add($"wait {span.TotalSeconds}");
                foreground = "Notepad";
            }, events.Add));

        Assert.Contains("host.window", dispatcher.Help, StringComparison.Ordinal);
        Assert.Equal("Foreground process: Notepad.", dispatcher.Dispatch(" HOST.Window ").Message);
        Assert.Equal(
            new[] { "Switch to the window to check. Reading the foreground process in 5 seconds.", "wait 5" }, events);
        Assert.StartsWith("Unknown command.", dispatcher.Dispatch("host.window title").Message, StringComparison.Ordinal);

        var empty = new CommandDispatcher(new WindowCommands(() => null, _ => { }, _ => { }));
        Assert.Equal("Foreground process: none.", empty.Dispatch("host.window").Message);
    }

    [Fact]
    public void TheSystemReadReturnsOnlyAProcessNameOrNothing()
    {
        // The window in front depends on the machine, so assert its shape without printing the value.
        string? name = ForegroundWindow.ProcessName();
        Assert.True(name is null || (name.Length > 0 && !name.Contains('\\') && !name.Contains('/')),
            "Expected a bare process name or nothing.");
        Assert.NotNull(MacroEnvironment.System.Foreground);
        Assert.False(new ProcessInForeground("sb-no-such-process").Evaluate(MacroEnvironment.System));
    }
}
