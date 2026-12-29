using System.Text.Json;

namespace ShieldBreaker.Host.Tests;

public class HostGrantsTests
{
    private sealed class Request(string id) : IDevRequest
    {
        public string Type => "sample";
        public DevPermission? Permission => new(id, "Sample.");
        public DevReply Respond(JsonElement root, DevSession session) => new("ok");
    }

    private static ActionRegistry Actions() => new(new ActionDefinition("counter.increment", "Add one.", () => new("Added.")));

    [Fact]
    public void ListsAndChangesTheGrantsOfBothRegistries()
    {
        var actions = Actions();
        var dev = new DevRequests(new Request("sample.run"));
        var grants = new HostGrants(actions, dev);
        int changes = 0;
        grants.Changed += () => changes++;

        Assert.Equal([new("counter.increment", "Add one.", false), new("sample.run", "Sample.", false)], grants.List());
        Assert.True(grants.SetAllowed("counter.increment", true));
        Assert.True(grants.SetAllowed("sample.run", true));
        Assert.False(grants.SetAllowed("unknown.id", true));
        Assert.Equal(2, changes);
        Assert.True(actions.IsAllowed("counter.increment"));
        Assert.True(dev.IsAllowed("sample.run"));

        grants.BlockAll();
        Assert.Equal(3, changes);
        Assert.DoesNotContain(grants.List(), grant => grant.Allowed);
        Assert.Null(actions.TryRun("counter.increment"));
    }

    [Fact]
    public void RestoresExactlyTheGivenGrantsWithOneChange()
    {
        var grants = new HostGrants(Actions(), new DevRequests(new Request("sample.run")));
        grants.SetAllowed("counter.increment", true);
        int changes = 0;
        grants.Changed += () => changes++;

        grants.Restore(new HashSet<string> { "sample.run", "unknown.id" });

        Assert.Equal(1, changes);
        Assert.Equal("sample.run", Assert.Single(grants.List(), grant => grant.Allowed).Id);
    }

    [Fact]
    public void RefusesOneIdForTwoGrants() => Assert.Throws<ArgumentException>(() =>
        new HostGrants(Actions(), new DevRequests(new Request("counter.increment"))));
}
