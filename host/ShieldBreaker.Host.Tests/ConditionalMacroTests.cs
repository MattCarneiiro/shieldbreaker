using System.Collections.Concurrent;
using System.Text.Json;

namespace ShieldBreaker.Host.Tests;

public sealed class ConditionalMacroTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "sb-conditions-" + Guid.NewGuid().ToString("N"));
    private readonly BlockingCollection<string> logs = new();
    private readonly HashSet<string> processes = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> paths = new(StringComparer.OrdinalIgnoreCase);
    private TimeOnly now = new(12, 0);

    public ConditionalMacroTests() => Directory.CreateDirectory(root);

    public void Dispose()
    {
        logs.Dispose();
        Directory.Delete(root, recursive: true);
    }

    private MacroEnvironment Environment => new(processes.Contains, paths.Contains, () => now);

    private static object Act(string id) => new { action = id };

    private string Write(params object[] macros)
    {
        string file = Path.Combine(root, MacroLaunch.FileName);
        File.WriteAllText(file, JsonSerializer.Serialize(new { version = 1, macros }));
        return file;
    }

    private List<string> RunToEnd(ActionRegistry registry, string id)
    {
        Assert.True(registry.TryRun(id)!.Succeeded);
        var lines = new List<string>();
        while (logs.TryTake(out var line, TimeSpan.FromSeconds(5)))
        {
            lines.Add(line);
            if (line.Contains("finished", StringComparison.Ordinal) || line.Contains("stopped", StringComparison.Ordinal))
                return lines;
        }
        throw new TimeoutException("The macro did not end.");
    }

    [Fact]
    public void LoadsOneLevelOfConditionsWithReadOnlyChecks()
    {
        string folder = Path.Combine(root, "Reports");
        string config = Write(
            new { slot = 1, steps = new object[] { new { @if = new { running = "notepad" }, then = new[] { Act("app.calculator") }, @else = new[] { Act("app.notepad") } } } },
            new { slot = 2, steps = new object[] { Act("counter.reset"), new { @if = new { exists = folder }, then = new object[] { new { delayMs = 100 }, Act("counter.increment") } } } },
            new { slot = 3, steps = new object[] { new { @if = new { between = new[] { "22:00", "06:30" } }, then = new[] { Act("counter.reset") }, @else = Array.Empty<object>() } } },
            new { slot = 4, steps = new object[] { new { @if = new { running = "notepad" }, then = new object[] { new { @if = new { running = "calc" }, then = new[] { Act("counter.reset") } } } } } },
            new { slot = 4, steps = new object[] { new { @if = new { running = "notepad.exe" }, then = new[] { Act("counter.reset") } } } },
            new { slot = 4, steps = new object[] { new { @if = new { running = @"C:\Windows\notepad" }, then = new[] { Act("counter.reset") } } } },
            new { slot = 4, steps = new object[] { new { @if = new { exists = @"\\server\share" }, then = new[] { Act("counter.reset") } } } },
            new { slot = 4, steps = new object[] { new { @if = new { between = new[] { "08:00", "08:00" } }, then = new[] { Act("counter.reset") } } } },
            new { slot = 4, steps = new object[] { new { @if = new { between = new[] { "8:00", "18:00" } }, then = new[] { Act("counter.reset") } } } },
            new { slot = 4, steps = new object[] { new { @if = new { running = "a", exists = folder }, then = new[] { Act("counter.reset") } } } },
            new { slot = 4, steps = new object[] { new { @if = new { running = "notepad" }, then = Array.Empty<object>(), @else = new[] { Act("counter.reset") } } } },
            new { slot = 4, steps = new object[] { new { @if = new { running = "notepad" }, then = new[] { new { delayMs = 100 } } } } },
            new { slot = 4, steps = new object[] { new { @if = new { running = "notepad" }, then = new[] { Act("counter.reset") }, otherwise = new[] { Act("counter.reset") } } } },
            new { slot = 4, steps = new object[] { new { @if = new { running = "notepad" }, then = Enumerable.Repeat(Act("counter.increment"), 8).ToArray(), @else = Enumerable.Repeat(Act("counter.reset"), 8).ToArray() } } },
            new { slot = 4, steps = new object[] { new { @if = new { running = "notepad" }, then = new object[] { new { delayMs = 10_000 }, new { delayMs = 10_000 } }, @else = new object[] { new { delayMs = 10_000 }, new { delayMs = 1000 }, Act("counter.reset") } } } });
        var loaded = MacroLaunch.Load(config);
        Assert.Equal(new[] { 1, 2, 3 }, loaded.Macros.Select(macro => macro.Slot));
        Assert.Equal(12, loaded.Warnings.Count);
        Assert.Equal("Run macro: if notepad is running then [app.calculator] else [app.notepad]",
            MacroLaunch.Describe(loaded.Macros[0]));
        Assert.Equal($"Run macro: counter.reset, if {folder} exists then [wait 100 ms, counter.increment]",
            MacroLaunch.Describe(loaded.Macros[1]));
        Assert.Equal("Run macro: if time is from 22:00 to 06:30 then [counter.reset]", MacroLaunch.Describe(loaded.Macros[2]));
        Assert.Equal(new[] { "app.calculator", "app.notepad" }, loaded.Macros[0].Actions);
    }

    [Fact]
    public void TextNumbersSkipOnlyTheirEntryInEveryLoader()
    {
        File.WriteAllText(Path.Combine(root, "notes.txt"), "x");
        string macros = Path.Combine(root, MacroLaunch.FileName);
        File.WriteAllText(macros, $$$"""{"version":1,"macros":[{"slot":"1","steps":[{"action":"counter.reset"}]},{"slot":2,"steps":[{"delayMs":"100"},{"action":"counter.reset"}]},{"slot":3,"steps":[{"action":"counter.reset"}]}]}""");
        var loadedMacros = MacroLaunch.Load(macros);
        Assert.Equal(new[] { 3 }, loadedMacros.Macros.Select(macro => macro.Slot));
        Assert.Equal(2, loadedMacros.Warnings.Count);

        string targets = Path.Combine(root, TargetLaunch.FileName);
        string notes = JsonSerializer.Serialize(Path.Combine(root, "notes.txt"));
        File.WriteAllText(targets, $$$"""{"version":1,"targets":[{"slot":"1","path":{{{notes}}}},{"slot":2,"path":{{{notes}}}}]}""");
        Assert.Equal(new[] { 2 }, TargetLaunch.Load(targets, TargetLaunch.Probe).Targets.Select(target => target.Slot));

        string scripts = Path.Combine(root, ScriptLaunch.FileName);
        File.WriteAllText(scripts, """{"version":1,"scripts":[{"slot":"1","path":"C:\\x.ps1","sha256":"00"}]}""");
        var loadedScripts = ScriptLaunch.Load(scripts);
        Assert.Empty(loadedScripts.Scripts);
        Assert.StartsWith("Skipped a script", Assert.Single(loadedScripts.Warnings), StringComparison.Ordinal);
    }

    [Fact]
    public void TheConditionIsReadWhenTheStepIsReachedAndPicksOneBranch()
    {
        var launches = new List<DesktopApplication>();
        var pause = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new MacroRunner(_ => pause.Task, logs.Add, Environment);
        var macro = new Macro(1,
        [
            new MacroStep(null, 2000),
            new MacroStep(null, If: new ProcessRunning("notepad"), Then: [new MacroStep("app.calculator")],
                Else: [new MacroStep("app.notepad")])
        ]);
        var registry = ActionRegistry.CreateDemo(startApplication: application =>
        {
            launches.Add(application);
            return true;
        }, macros: [macro], macroRunner: runner);
        foreach (string id in new[] { "macro.slot1", "app.calculator", "app.notepad" }) registry.SetAllowed(id, true);

        Assert.True(registry.TryRun("macro.slot1")!.Succeeded);
        processes.Add("notepad");
        pause.SetResult();
        var lines = new List<string>();
        while (logs.TryTake(out var line, TimeSpan.FromSeconds(5)))
        {
            lines.Add(line);
            if (line.EndsWith("finished.", StringComparison.Ordinal)) break;
        }
        Assert.Equal(new[]
        {
            "Macro slot 1 step 2: notepad is running is true, running the then branch.",
            "Macro slot 1 step 2.1 (app.calculator): Launch requested: Calculator.",
            "Macro slot 1 finished."
        }, lines);
        Assert.Equal(new[] { DesktopApplication.Calculator }, launches);

        processes.Clear();
        SpinWait.SpinUntil(() => runner.Running is null, TimeSpan.FromSeconds(5));
        var second = RunToEnd(registry, "macro.slot1");
        Assert.Equal("Macro slot 1 step 2: notepad is running is false, running the else branch.", second[0]);
        Assert.Equal(new[] { DesktopApplication.Calculator, DesktopApplication.Notepad }, launches);
    }

    [Fact]
    public void EveryBranchNeedsItsGrantsBeforeTheMacroStarts()
    {
        var registry = ActionRegistry.CreateDemo(startApplication: _ => throw new InvalidOperationException("Unexpected"),
            macros: [new Macro(1, [new MacroStep(null, If: new ProcessRunning("notepad"),
                Then: [new MacroStep("app.calculator")], Else: [new MacroStep("app.notepad")])])],
            macroRunner: new MacroRunner(_ => Task.CompletedTask, logs.Add, Environment));
        registry.SetAllowed("macro.slot1", true);
        registry.SetAllowed("app.calculator", true);
        var blocked = registry.TryRun("macro.slot1")!;
        Assert.False(blocked.Succeeded);
        Assert.Equal("Macro slot 1 needs grants: app.notepad.", blocked.Message);
        Assert.Empty(logs);
    }

    [Fact]
    public void PathAndTimeConditionsAndEmptyBranches()
    {
        string folder = Path.Combine(root, "Reports");
        var runner = new MacroRunner(_ => Task.CompletedTask, logs.Add, Environment);
        var registry = ActionRegistry.CreateDemo(macros:
        [
            new Macro(1, [new MacroStep(null, If: new PathExists(folder), Then: [new MacroStep("counter.increment")])]),
            new Macro(2, [new MacroStep(null, If: new TimeBetween(new TimeOnly(22, 0), new TimeOnly(6, 30)),
                Then: [new MacroStep("counter.reset")], Else: [new MacroStep("counter.increment")])])
        ], macroRunner: runner);
        foreach (string id in new[] { "macro.slot1", "macro.slot2", "counter.increment", "counter.reset" })
            registry.SetAllowed(id, true);

        Assert.Equal($"Macro slot 1 step 1: {folder} exists is false, nothing to run.", RunToEnd(registry, "macro.slot1")[0]);
        paths.Add(folder);
        SpinWait.SpinUntil(() => runner.Running is null, TimeSpan.FromSeconds(5));
        Assert.Equal("Macro slot 1 step 1.1 (counter.increment): Counter: 1", RunToEnd(registry, "macro.slot1")[1]);

        foreach (var (time, expected) in new[]
        {
            (new TimeOnly(12, 0), "else"), (new TimeOnly(22, 0), "then"), (new TimeOnly(23, 59), "then"),
            (new TimeOnly(0, 0), "then"), (new TimeOnly(6, 29), "then"), (new TimeOnly(6, 30), "else")
        })
        {
            now = time;
            SpinWait.SpinUntil(() => runner.Running is null, TimeSpan.FromSeconds(5));
            Assert.EndsWith($"running the {expected} branch.", RunToEnd(registry, "macro.slot2")[0]);
        }
        var day = new TimeBetween(new TimeOnly(9, 0), new TimeOnly(17, 0));
        now = new TimeOnly(8, 59);
        Assert.False(day.Evaluate(Environment));
        now = new TimeOnly(9, 0);
        Assert.True(day.Evaluate(Environment));
        now = new TimeOnly(17, 0);
        Assert.False(day.Evaluate(Environment));
    }

    [Fact]
    public void ABlockedBranchStepStopsTheWholeMacro()
    {
        // The pause inside the branch holds the macro until the grant is revoked, so the order is fixed.
        var pause = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new MacroRunner(_ => pause.Task, logs.Add, Environment);
        var registry = ActionRegistry.CreateDemo(macros:
        [
            new Macro(1,
            [
                new MacroStep(null, If: new ProcessRunning("notepad"), Then: [new MacroStep("counter.reset")],
                    Else: [new MacroStep("counter.increment"), new MacroStep(null, 100), new MacroStep("counter.reset")]),
                new MacroStep("counter.increment")
            ])
        ], macroRunner: runner);
        foreach (string id in new[] { "macro.slot1", "counter.increment", "counter.reset" }) registry.SetAllowed(id, true);
        Assert.True(registry.TryRun("macro.slot1")!.Succeeded);
        registry.SetAllowed("counter.reset", false);
        pause.SetResult();
        var lines = new List<string>();
        while (logs.TryTake(out var line, TimeSpan.FromSeconds(5)))
        {
            lines.Add(line);
            if (line.Contains("stopped", StringComparison.Ordinal) || line.Contains("finished", StringComparison.Ordinal)) break;
        }
        Assert.Equal(new[]
        {
            "Macro slot 1 step 1: notepad is running is false, running the else branch.",
            "Macro slot 1 step 1.1 (counter.increment): Counter: 1",
            "Macro slot 1 stopped at step 1.3 (counter.reset): blocked."
        }, lines);
        SpinWait.SpinUntil(() => runner.Running is null, TimeSpan.FromSeconds(5));
        Assert.Equal(2, registry.TryRun("counter.increment")!.CounterValue);
    }

    [Fact]
    public void SystemChecksAreLocalAndReadOnly()
    {
        var system = MacroEnvironment.System;
        string current = System.Diagnostics.Process.GetCurrentProcess().ProcessName;
        Assert.True(system.IsRunning(current));
        Assert.False(system.IsRunning("sb-no-such-process-" + Guid.NewGuid().ToString("N")[..8]));
        Assert.True(system.Exists(root));
        Assert.False(system.Exists(Path.Combine(root, "missing")));
        Assert.False(system.Exists(@"\\server\share"));
        Assert.False(system.Exists("relative"));
    }
}
