using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Input = ShieldBreaker.Host.KeyboardShortcuts.Input;

namespace ShieldBreaker.Host.Tests;

/// <summary>The keys for the PC, on a PC that only writes down what it is asked to do.</summary>
public sealed class PcKeyTests
{
    private static readonly HostSnapshot Snapshot = new(false, 1);

    private sealed class FakePc : TimeProvider
    {
        internal readonly List<string> Done = [];
        internal readonly List<string> Log = [];
        internal readonly HashSet<ushort> Held = [];
        internal readonly List<Timer> Timers = [];
        internal bool Locked, InFront, Accepts = true;
        internal uint? Inserted;

        internal PcKeys Keys()
        {
            var power = new PowerDevice(() => Act("lock"), () => Act("screen off"), () => Act("sleep"));
            var input = new RemoteInput(new(Send, Held.Contains, () => false, () => InFront, () => Locked), this);
            return new PcKeys(power, input, this, Log.Add);
        }

        private bool Act(string what)
        {
            Done.Add(what);
            return Accepts;
        }

        private uint Send(Input[] inputs)
        {
            uint count = Inserted ?? (uint)inputs.Length;
            Inserted = null;
            Done.AddRange(inputs.Take((int)count).Select(input =>
                $"{input.Data.Keyboard.VirtualKey:X2}{((input.Data.Keyboard.Flags & 1) != 0 ? "e" : "")}" +
                ((input.Data.Keyboard.Flags & 2) == 0 ? "+" : "-")));
            return count;
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new Timer(callback, state, dueTime);
            Timers.Add(timer);
            return timer;
        }

        internal sealed class Timer(TimerCallback callback, object? state, TimeSpan due) : ITimer
        {
            internal TimeSpan Due => due;
            internal bool Ended { get; private set; }

            internal void Expire()
            {
                if (!Ended) callback(state);
            }

            public bool Change(TimeSpan dueTime, TimeSpan period) => true;
            public void Dispose() => Ended = true;
            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }

    private readonly FakePc pc = new();

    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, name + ".json"));

    private static ActionRegistry Registry(PcKeys keys) => ActionRegistry.CreateDemo(runPcKey: keys.Run);

    [Fact]
    public void TheCatalogueIsFixed() =>
        Assert.Equal(["pc.lock", "pc.screenoff", "pc.desktop", "pc.taskview", "pc.screenshot", "pc.sleep"],
            PcKeys.Catalog.Select(action => action.Id));

    [Theory]
    [InlineData("pc.desktop", "5Be+ 44+ 44- 5Be-", "Sent Win+D.")]
    [InlineData("pc.taskview", "5Be+ 09+ 09- 5Be-", "Sent Win+Tab.")]
    [InlineData("pc.screenshot", "5Be+ 2Ce+ 2Ce- 5Be-", "Sent Win+PrintScreen.")]
    public void AShortcutOfWindowsIsSentAtOnceEvenWithTheHostWindowInFront(string id, string sent, string message)
    {
        using var keys = pc.Keys();
        pc.InFront = true;
        var registry = Registry(keys);
        registry.SetAllowed(id, true);

        var outcome = registry.TryRun(id)!;

        Assert.True(outcome.Succeeded);
        Assert.Equal(message, outcome.Message);
        Assert.Equal(sent, string.Join(' ', pc.Done));
        Assert.Empty(pc.Timers);
    }

    [Theory]
    [InlineData("pc.desktop", 0x44)]
    [InlineData("pc.taskview", 0x09)]
    [InlineData("pc.screenshot", 0x2C)]
    public void AShortcutSendsNothingWhileThePcIsLockedOrSomeoneHoldsAKey(string id, int own)
    {
        var command = PcKeys.Catalog.Single(action => action.Id == id).Command;
        using var keys = pc.Keys();
        pc.Locked = true;
        Assert.False(keys.Run(command).Succeeded);
        pc.Locked = false;
        foreach (int held in new[] { 0x10, 0x11, 0x12, 0x5B, 0x5C, own })
        {
            pc.Held.Clear();
            pc.Held.Add((ushort)held);
            Assert.False(keys.Run(command).Succeeded);
        }
        Assert.Empty(pc.Done);
    }

    [Fact]
    public void AShortcutThatWindowsTakesInPartLetsItsKeysGo()
    {
        using var keys = pc.Keys();
        pc.Inserted = 2;

        var outcome = keys.Run(PcCommand.Desktop);

        Assert.False(outcome.Succeeded);
        Assert.Equal("Could not send Win+D.", outcome.Message);
        Assert.Equal("5Be+ 44+ 44- 5Be-", string.Join(' ', pc.Done));
    }

    [Fact]
    public void LocksAtOnceAndSaysSoWhenWindowsRefuses()
    {
        using var keys = pc.Keys();
        Assert.True(keys.Run(PcCommand.Lock).Succeeded);
        pc.Accepts = false;
        Assert.Equal("Could not lock the PC.", keys.Run(PcCommand.Lock).Message);
        Assert.Equal(["lock", "lock"], pc.Done);
    }

    [Theory]
    [InlineData(true, "screen off")]
    [InlineData(false, "suspend")]
    public void SleepTurnsTheScreenOffOnlyWithModernStandby(bool modernStandby, string expected)
    {
        var done = new List<string>();
        bool Act(string what)
        {
            done.Add(what);
            return true;
        }

        Assert.True(PowerDevice.PutToSleep(modernStandby, () => Act("screen off"), () => Act("suspend")));
        Assert.Equal([expected], done);
    }

    [Theory]
    [InlineData("pc.screenoff", "screen off")]
    [InlineData("pc.sleep", "sleep")]
    public void TheScreenAndSleepWaitForTheAnswerToLeave(string id, string done)
    {
        var command = PcKeys.Catalog.Single(action => action.Id == id).Command;
        using var keys = pc.Keys();

        Assert.True(keys.Run(command).Succeeded);
        // A second tap adds nothing.
        Assert.True(keys.Run(command).Succeeded);

        Assert.Empty(pc.Done);
        var timer = Assert.Single(pc.Timers);
        Assert.Equal(PcKeys.Moment, timer.Due);
        timer.Expire();
        Assert.Equal([done], pc.Done);
        Assert.Empty(pc.Log);

        // After it has happened the key works again, and a refusal of Windows is written down.
        pc.Accepts = false;
        keys.Run(command);
        pc.Timers[1].Expire();
        Assert.Equal([done, done], pc.Done);
        Assert.Single(pc.Log);
    }

    [Fact]
    public void WhatStillWaitsIsDroppedWhenTheHostEnds()
    {
        var keys = pc.Keys();
        keys.Run(PcCommand.Sleep);
        keys.Run(PcCommand.ScreenOff);

        keys.Dispose();
        foreach (var timer in pc.Timers) timer.Expire();

        Assert.Empty(pc.Done);
        Assert.False(keys.Run(PcCommand.Sleep).Succeeded);
    }

    [Fact]
    public void EveryPcActionStartsBlockedAndNeedsItsOwnGrant()
    {
        var ran = new List<PcCommand>();
        var registry = ActionRegistry.CreateDemo(runPcKey: command =>
        {
            ran.Add(command);
            return new("Done.");
        });
        var protocol = new ProbeProtocol(registry);
        foreach (var key in PcKeys.Catalog) Check(protocol, Request(key.Id), "denied");
        Assert.Empty(ran);

        foreach (var key in PcKeys.Catalog)
        {
            ran.Clear();
            registry.SetAllowed(key.Id, true);
            foreach (var other in PcKeys.Catalog)
                Check(protocol, Request(other.Id), other == key ? "executed" : "denied");
            Assert.Equal([key.Command], ran);
            registry.SetAllowed(key.Id, false);
        }
    }

    [Fact]
    public void TheRequestMatchesTheContractAndTakesNoOtherFeedback()
    {
        using var keys = pc.Keys();
        var registry = Registry(keys);
        registry.SetAllowed("pc.lock", true);
        var protocol = new ProbeProtocol(registry);
        var request = Fixture("execute_pc");
        string valid = Encoding.UTF8.GetString(request);

        foreach (string frame in new[]
        {
            valid.Replace("\"pc\"", "\"shortcut\""),
            valid.Replace("\"pc\"", "\"media\""),
            valid.Replace("pc.lock", "pc.shutdown"),
            valid.Replace("pc.lock", "pc.restart"),
            valid.Replace("{", "{\"force\":true,")
        })
            Assert.Null(protocol.Respond(Encoding.UTF8.GetBytes(frame), authenticated: true, session: Snapshot));
        Assert.Empty(pc.Done);

        var reply = Check(protocol, request, "executed");
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Fixture("execute_pc_ack")), JsonNode.Parse(reply.Body)));
        Assert.Equal("Tablet pc.lock: Locked the PC.", reply.LogMessage);
        Assert.Equal(["lock"], pc.Done);
    }

    [Fact]
    public void AMacroCanUseAPcKeyOnlyWithTheKeyGrant()
    {
        var ran = new List<PcCommand>();
        var warnings = new List<string>();
        using var finished = new ManualResetEventSlim();
        var runner = new MacroRunner(_ => Task.CompletedTask, message =>
        {
            if (message == "Macro slot 1 finished.") finished.Set();
        });
        var registry = ActionRegistry.CreateDemo(macros: [new Macro(1, [new MacroStep("pc.desktop")])], macroRunner: runner,
            warnings: warnings, runPcKey: command =>
            {
                ran.Add(command);
                return new("Done.");
            });
        Assert.Empty(warnings);
        registry.SetAllowed("macro.slot1", true);
        Assert.False(registry.TryRun("macro.slot1")!.Succeeded);
        Assert.Empty(ran);
        registry.SetAllowed("pc.desktop", true);
        Assert.True(registry.TryRun("macro.slot1")!.Succeeded);
        Assert.True(finished.Wait(TimeSpan.FromSeconds(5)));
        Assert.Equal([PcCommand.Desktop], ran);
    }

    private static byte[] Request(string actionId) => JsonSerializer.SerializeToUtf8Bytes(new
    {
        version = 1, type = "execute", requestId = Guid.NewGuid(), actionId, feedback = "pc"
    });

    private static ProbeProtocol.Reply Check(ProbeProtocol protocol, byte[] request, string expected)
    {
        var reply = protocol.Respond(request, authenticated: true, session: Snapshot);
        Assert.NotNull(reply);
        using var body = JsonDocument.Parse(reply.Body);
        Assert.Equal(expected, body.RootElement.GetProperty("status").GetString());
        return reply;
    }
}
