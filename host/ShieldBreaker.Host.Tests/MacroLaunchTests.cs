using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ShieldBreaker.Host.Tests;

public sealed class MacroLaunchTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "sb-macros-" + Guid.NewGuid().ToString("N"));
    private readonly BlockingCollection<string> logs = new();
    private readonly List<TimeSpan> waits = new();

    public MacroLaunchTests() => Directory.CreateDirectory(root);

    public void Dispose()
    {
        logs.Dispose();
        Directory.Delete(root, recursive: true);
    }

    private static Macro Steps(int slot, params MacroStep[] steps) => new(slot, steps);
    private static MacroStep Do(string id) => new(id);
    private static MacroStep Wait(int ms) => new(null, ms);

    private MacroRunner Runner(Func<TimeSpan, Task>? delay = null) => new(delay ?? (span =>
    {
        lock (waits) waits.Add(span);
        return Task.CompletedTask;
    }), logs.Add);

    private string NextEnd()
    {
        while (logs.TryTake(out var line, TimeSpan.FromSeconds(5)))
            if (line.Contains("finished", StringComparison.Ordinal) || line.Contains("stopped", StringComparison.Ordinal))
                return line;
        throw new TimeoutException("The macro did not end.");
    }

    [Fact]
    public void LoadsOnlyBoundedMacrosOfPlainActionsAndPauses()
    {
        object Action(string id) => new { action = id };
        object Pause(int ms) => new { delayMs = ms };
        string config = Write(new
        {
            version = 1,
            macros = new object[]
            {
                new { slot = 1, steps = new[] { Action("app.calculator"), Pause(1000), Action("app.notepad") } },
                new { slot = 2, steps = new[] { Action("counter.increment") } },
                new { slot = 2, steps = new[] { Action("counter.reset") } },
                new { slot = 3, steps = new[] { Pause(500) } },
                new { slot = 3, steps = new[] { Action("macro.slot1") } },
                new { slot = 3, steps = new[] { Action("counter.increment"), Pause(10) } },
                new { slot = 3, steps = new[] { Action("counter.increment"), Pause(10_001) } },
                new { slot = 3, steps = new[] { Pause(10_000), Pause(10_000), Pause(10_000), Pause(50), Action("counter.reset") } },
                new { slot = 3, steps = Enumerable.Repeat(Action("counter.increment"), 17).ToArray() },
                new { slot = 3, steps = new[] { Action("Counter.Increment") } },
                new { slot = 3, steps = new object[] { new { action = "counter.reset", delayMs = 100 } } },
                new { slot = 3, steps = Array.Empty<object>() },
                new { slot = 5, steps = new[] { Action("counter.reset") } }
            }
        });
        var loaded = MacroLaunch.Load(config);
        Assert.Equal(new[]
        {
            Steps(1, Do("app.calculator"), Wait(1000), Do("app.notepad")),
            Steps(2, Do("counter.increment"))
        }, loaded.Macros);
        Assert.Equal(11, loaded.Warnings.Count);
        Assert.Equal("Run macro: app.calculator, wait 1000 ms, app.notepad", MacroLaunch.Describe(loaded.Macros[0]));
    }

    [Fact]
    public void MissingMalformedOrOversizedFilesLoadNothing()
    {
        Assert.Empty(MacroLaunch.Load(Path.Combine(root, "absent.json")).Warnings);
        foreach (string text in new[]
        {
            "not json", "[]", """{"version":2,"macros":[]}""", """{"macros":[]}""",
            """{"version":1,"macros":[],"scripts":[]}""",
            "{\"version\":1,\"macros\":[]," + new string(' ', MacroLaunch.MaxConfigurationBytes) + "}"
        })
        {
            string file = Path.Combine(root, MacroLaunch.FileName);
            File.WriteAllText(file, text);
            var loaded = MacroLaunch.Load(file);
            Assert.Empty(loaded.Macros);
            Assert.Single(loaded.Warnings);
        }
    }

    [Fact]
    public void MacrosMayOnlyChainActionsTheHostDefines()
    {
        var warnings = new List<string>();
        var registry = ActionRegistry.CreateDemo(macros:
        [
            Steps(1, Do("counter.increment"), Wait(100), Do("counter.increment")),
            Steps(2, Do("app.notepad")),
            Steps(3, Do("counter.reset"), Do("script.slot1"))
        ], macroRunner: Runner(), warnings: warnings);
        Assert.Contains(registry.List(), a => a.Id == "macro.slot1" &&
            a.Description == "Run macro: counter.increment, wait 100 ms, counter.increment" && !a.Allowed);
        Assert.DoesNotContain(registry.List(), a => a.Id is "macro.slot2" or "macro.slot3");
        Assert.Equal(new[]
        {
            "Skipped macro slot 2: unknown actions app.notepad.",
            "Skipped macro slot 3: unknown actions script.slot1."
        }, warnings);
    }

    [Fact]
    public void EveryStepNeedsItsOwnGrantAndRunsInOrder()
    {
        var runner = Runner();
        var registry = ActionRegistry.CreateDemo(macros:
            [Steps(1, Do("counter.increment"), Wait(250), Do("counter.increment"), Wait(100), Do("counter.increment"))],
            macroRunner: runner);
        Assert.Null(registry.TryRun("macro.slot1"));
        registry.SetAllowed("macro.slot1", true);
        var blocked = registry.TryRun("macro.slot1")!;
        Assert.False(blocked.Succeeded);
        Assert.Equal("Macro slot 1 needs grants: counter.increment.", blocked.Message);
        Assert.Null(runner.Running);

        registry.SetAllowed("counter.increment", true);
        var started = registry.TryRun("macro.slot1")!;
        Assert.True(started.Succeeded);
        Assert.Equal("Macro started: slot 1 (5 steps).", started.Message);
        Assert.Equal("Macro slot 1 finished.", NextEnd());
        Assert.Equal(new[] { TimeSpan.FromMilliseconds(250), TimeSpan.FromMilliseconds(100) }, waits);
        Assert.Equal(4, registry.TryRun("counter.increment")!.CounterValue);
        SpinWait.SpinUntil(() => runner.Running is null, TimeSpan.FromSeconds(5));
        Assert.Null(runner.Running);
    }

    [Fact]
    public void OneMacroRunsAtATimeAndARevokedStepStopsIt()
    {
        var pause = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = Runner(_ => pause.Task);
        var registry = ActionRegistry.CreateDemo(macros:
        [
            Steps(1, Do("counter.increment"), Wait(5000), Do("counter.increment")),
            Steps(2, Do("counter.reset"))
        ], macroRunner: runner);
        foreach (string id in new[] { "macro.slot1", "macro.slot2", "counter.increment", "counter.reset" })
            registry.SetAllowed(id, true);

        Assert.True(registry.TryRun("macro.slot1")!.Succeeded);
        SpinWait.SpinUntil(() => logs.Count > 0, TimeSpan.FromSeconds(5));
        Assert.True(logs.TryTake(out var first, TimeSpan.FromSeconds(5)));
        Assert.Equal("Macro slot 1 step 1 (counter.increment): Counter: 1", first);
        Assert.Equal(1, runner.Running);
        var busy = registry.TryRun("macro.slot2")!;
        Assert.False(busy.Succeeded);
        Assert.Equal("Macro slot 1 is still running.", busy.Message);
        Assert.False(registry.TryRun("macro.slot1")!.Succeeded);

        registry.SetAllowed("counter.increment", false);
        pause.SetResult();
        Assert.Equal("Macro slot 1 stopped at step 3 (counter.increment): blocked.", NextEnd());
        SpinWait.SpinUntil(() => runner.Running is null, TimeSpan.FromSeconds(5));
        Assert.Equal(0, registry.TryRun("counter.reset")!.CounterValue);
        Assert.True(registry.TryRun("macro.slot2")!.Succeeded);
        Assert.Equal("Macro slot 2 finished.", NextEnd());
    }

    [Fact]
    public void AFailedStepStopsTheRest()
    {
        var launches = new List<DesktopApplication>();
        var registry = ActionRegistry.CreateDemo(startApplication: application =>
        {
            launches.Add(application);
            return application == DesktopApplication.Notepad;
        }, macros: [Steps(1, Do("app.calculator"), Do("app.notepad"))], macroRunner: Runner());
        foreach (string id in new[] { "macro.slot1", "app.calculator", "app.notepad" }) registry.SetAllowed(id, true);
        Assert.True(registry.TryRun("macro.slot1")!.Succeeded);
        Assert.Equal("Macro slot 1 stopped at step 1.", NextEnd());
        Assert.Equal(new[] { DesktopApplication.Calculator }, launches);
    }

    [Fact]
    public void TabletRequestsUseMacroFeedbackAndCarryNoSteps()
    {
        var runner = Runner();
        var registry = ActionRegistry.CreateDemo(macros: [Steps(1, Do("counter.increment"))], macroRunner: runner);
        var protocol = new ProbeProtocol(registry);
        var snapshot = new HostSnapshot(false, 1);
        Assert.Equal("denied", Status(protocol.Respond(Fixture("execute_macro"), authenticated: true, session: snapshot)));
        registry.SetAllowed("macro.slot1", true);
        Assert.Equal("failed", Status(protocol.Respond(Request("macro.slot1"), authenticated: true, session: snapshot)));
        registry.SetAllowed("counter.increment", true);
        Assert.Equal("denied", Status(protocol.Respond(Request("macro.slot2"), authenticated: true, session: snapshot)));
        var fresh = new ProbeProtocol(registry).Respond(Fixture("execute_macro"), authenticated: true, session: snapshot);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Fixture("execute_macro_ack")), JsonNode.Parse(fresh!.Body)));
        Assert.Equal("Tablet macro.slot1: Macro started: slot 1 (1 steps).", fresh.LogMessage);
        Assert.Equal("Macro slot 1 finished.", NextEnd());

        foreach (var input in new[]
        {
            Request("macro.slot0"), Request("macro.slot5"), Request("macro.slot1", feedback: "script"),
            Request("macro.slot1", feedback: "launch"), Request("script.slot1", feedback: "macro"),
            JsonSerializer.SerializeToUtf8Bytes(new
            {
                version = 1, type = "execute", requestId = Guid.NewGuid(), actionId = "macro.slot1",
                feedback = "macro", steps = new[] { "app.notepad" }
            })
        })
        {
            Assert.Null(protocol.Respond(input, authenticated: true, session: snapshot));
        }

        static string? Status(ProbeProtocol.Reply? reply)
        {
            using var body = JsonDocument.Parse(reply!.Body);
            Assert.False(body.RootElement.TryGetProperty("counterValue", out _));
            return body.RootElement.GetProperty("status").GetString();
        }
    }

    private string Write(object value)
    {
        string file = Path.Combine(root, MacroLaunch.FileName);
        File.WriteAllText(file, JsonSerializer.Serialize(value));
        return file;
    }

    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, name + ".json"));

    private static byte[] Request(string actionId, string feedback = "macro") =>
        JsonSerializer.SerializeToUtf8Bytes(new
        {
            version = 1, type = "execute", requestId = Guid.NewGuid(), actionId, feedback
        });
}
