using System.Text.Json;
using ShieldBreaker.Host.Commands;

namespace ShieldBreaker.Host.Tests;

public class ActionRegistryTests
{
    [Fact]
    public void OnlyAnExplicitGrantAllowsTheCallbackUntilRevocation()
    {
        int calls = 0;
        var registry = new ActionRegistry(new ActionDefinition("sample.count", "Count calls.", () => new ActionOutcome($"{++calls}")));

        Assert.Null(registry.TryRun("sample.count"));
        Assert.True(registry.SetAllowed("sample.count", true));
        Assert.True(registry.SetAllowed("sample.count", true));
        Assert.True(Assert.Single(registry.List()).Allowed);
        Assert.Equal(0, calls);
        Assert.Equal("1", registry.TryRun("sample.count")?.Message);
        Assert.True(registry.SetAllowed("sample.count", false));
        Assert.True(registry.SetAllowed("sample.count", false));
        Assert.Null(registry.TryRun("sample.count"));
        Assert.False(Assert.Single(registry.List()).Allowed);
        Assert.Equal(1, calls);
    }

    [Theory]
    [InlineData("host.exit")]
    [InlineData("action.allow")]
    [InlineData("local.triangle")]
    [InlineData("Counter.increment")]
    [InlineData("counter.increment\n")]
    [InlineData("counter.increment extra")]
    [InlineData("counter.increment.more")]
    [InlineData("counter.*")]
    [InlineData("counter")]
    [InlineData("")]
    public void InvalidOrReservedIdsCannotBeRegisteredGrantedOrRun(string id)
    {
        Assert.Throws<ArgumentException>(() => new ActionRegistry(new ActionDefinition(id, "Test.", () => new ActionOutcome("ok"))));
        var registry = ActionRegistry.CreateDemo();
        registry.SetAllowed("counter.increment", true);
        Assert.False(registry.SetAllowed(id, true));
        Assert.Null(registry.TryRun(id));
        Assert.Equal(1L, registry.TryRun("counter.increment")?.CounterValue);
    }

    [Fact]
    public void DuplicateRegistrationsFailAtStartup()
    {
        var entry = new ActionDefinition("sample.count", "Count calls.", () => new ActionOutcome("ok"));
        Assert.Throws<InvalidOperationException>(() => new ActionRegistry(entry, entry with { Run = () => new ActionOutcome("replacement") }));
    }

    [Fact]
    public void GrantsAndCounterValuesAreScopedToOneRegistry()
    {
        var first = ActionRegistry.CreateDemo();
        var second = ActionRegistry.CreateDemo();
        Assert.False(first.SetAllowed("counter.unknown", true));
        Assert.Null(first.TryRun("counter.unknown"));
        first.SetAllowed("counter.increment", true);
        Assert.Equal(1L, first.TryRun("counter.increment")?.CounterValue);
        Assert.Null(second.TryRun("counter.increment"));
        second.SetAllowed("counter.increment", true);
        Assert.Equal(1L, second.TryRun("counter.increment")?.CounterValue);
        Assert.Equal(2L, first.TryRun("counter.increment")?.CounterValue);
    }

    [Fact]
    public void ConsoleListsLivePermissionsAndTestsOnlyTheChosenAction()
    {
        var dispatcher = new CommandDispatcher(new ActionCommands(ActionRegistry.CreateDemo()));
        Assert.Contains("counter.increment [blocked]", dispatcher.Dispatch("action.list").Message);
        Assert.Equal("Blocked: counter.increment.", dispatcher.Dispatch("action.test counter.increment").Message);
        Assert.Equal("Allowed: counter.increment.", dispatcher.Dispatch(" ACTION.ALLOW Counter.Increment ").Message);
        string? list = dispatcher.Dispatch("action.list").Message;
        Assert.Contains("counter.increment [allowed]", list);
        Assert.Contains("counter.reset [blocked]", list);
        Assert.Equal("Counter: 1", dispatcher.Dispatch("action.test counter.increment").Message);
        Assert.Equal("Blocked: counter.reset.", dispatcher.Dispatch("action.test counter.reset").Message);
        Assert.Equal("Counter: 2", dispatcher.Dispatch("action.test counter.increment").Message);
        dispatcher.Dispatch("action.allow counter.reset");
        Assert.Equal("Counter: 0", dispatcher.Dispatch("action.test counter.reset").Message);
        dispatcher.Dispatch("action.revoke counter.reset");
        Assert.Equal("Blocked: counter.reset.", dispatcher.Dispatch("action.test counter.reset").Message);
        Assert.Equal("Counter: 1", dispatcher.Dispatch("action.test counter.increment").Message);
    }

    [Theory]
    [InlineData("action.allow counter.increment; host.exit")]
    [InlineData("action.allow counter.increment extra")]
    [InlineData("action.allow host.exit")]
    [InlineData("action.allow local.triangle")]
    [InlineData("action.allow *")]
    [InlineData("action.test host.exit")]
    [InlineData("counter.increment")]
    public void ConsoleRejectsUnregisteredLinesWithoutGrantingOrExiting(string line)
    {
        var registry = ActionRegistry.CreateDemo();
        var dispatcher = new CommandDispatcher(new HostCommands(new HostRuntime(TimeProvider.System)),
            new ActionCommands(registry));
        Assert.Equal(new CommandResult($"Unknown command. {dispatcher.Help}"), dispatcher.Dispatch(line));
        Assert.All(registry.List(), entry => Assert.False(entry.Allowed));
        Assert.True(dispatcher.Dispatch("host.exit").ShouldExit);
    }

    [Theory]
    [InlineData("action.allow")]
    [InlineData("action.test")]
    [InlineData("action.execute")]
    [InlineData("state")]
    [InlineData("heartbeat")]
    public void ActionRequestsAreRejectedEvenInPairedSessions(string type)
    {
        var protocol = new ProbeProtocol();
        byte[] request = JsonSerializer.SerializeToUtf8Bytes(new
        {
            version = 1, type, requestId = Guid.NewGuid(), actionId = "counter.increment"
        });
        Assert.Null(protocol.Respond(request));
        Assert.Null(protocol.Respond(request, allowIdentify: false, authenticated: true));
        Assert.Null(protocol.Respond(request, allowIdentify: false, authenticated: true, session: new HostSnapshot(false, 1)));
    }
}
