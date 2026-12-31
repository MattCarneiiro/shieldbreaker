using System.Text;
using System.Text.Json.Nodes;

namespace ShieldBreaker.Host.Tests.Integration;

public sealed class SessionTests
{
    [Fact]
    public async Task APairedSessionRunsAGrantedActionAndANewOneStartsWithoutAProject()
    {
        await using var host = new HostFixture();
        host.RegisterProjects();
        await host.Start();
        using (var check = await host.Connect()) await check.Request("hello");

        var tablet = await host.Open();
        Assert.Equal("usb", Text(await tablet.Request("state"), "transport"));
        await tablet.Request("heartbeat");
        Assert.Equal(HostFixture.ProjectName,
            Text(await tablet.Request("projects", ("project", HostFixture.ProjectName)), "selected"));
        Assert.Equal("denied", Text(await tablet.Request("execute", ("actionId", "counter.increment")), "status"));
        Assert.Contains("Allowed: counter.increment", await host.Command("action.allow counter.increment"));
        var run = await tablet.Request("execute", ("actionId", "counter.increment"), ("feedback", "counter"));
        Assert.Equal("executed", Text(run, "status"));
        // The blocked request did not run.
        Assert.Equal(1, run["counterValue"]!.GetValue<long>());
        Assert.Contains("connected via USB", await host.Command("host.connection"));
        await host.Close(tablet);
        Assert.Contains("waiting on USB", await host.Command("host.connection"));

        using var again = await host.Open();
        Assert.Null((await again.Request("projects"))["selected"]);
        Assert.Equal("no_project", Text(await again.Request("git_status"), "status"));
        var state = await again.Request("state", ("include", "allowedActions"));
        Assert.Equal("""["counter.increment"]""", state["allowedActions"]!.ToJsonString());
        var second = await again.Request("execute", ("actionId", "counter.increment"), ("feedback", "counter"));
        Assert.Equal(2, second["counterValue"]!.GetValue<long>());
    }

    [Fact]
    public async Task EveryRegisteredRequestNeedsItsGrantAndRefusesAnythingElse()
    {
        await using var host = new HostFixture();
        host.RegisterProjects();
        host.RegisterAgents();
        host.RegisterTasks(("Lint", "task", "exit /b 0"), ("Unit", "test", "exit /b 0"), ("Release", "build", "exit /b 0"));
        await host.Start();
        // The list comes from the registry, so a new request type without an example fails here.
        var types = host.Services.Requests.Types;
        Assert.All(types.Keys, type => Assert.Contains(type, Contracts.Messages()));
        // These have no grant of their own. A new one must be added here on purpose.
        Assert.Equal(["agent_notices", "grant_ask", "screen_get", "servers_status", "slots_list", "tasks_list"],
            types.Where(entry => entry.Value is null).Select(entry => entry.Key).Order(StringComparer.Ordinal));

        var tablet = await host.Open();
        await tablet.Request("projects", ("project", HostFixture.ProjectName));
        foreach (var (type, permission) in types)
        {
            string status = Text(await tablet.Send(Contracts.Read(type)), "status");
            if (permission is null) Assert.NotEqual("blocked", status);
            else Assert.True(status == "blocked", $"{type} answered {status} without a grant.");
        }
        Assert.Equal("off", Text(await tablet.Send(Contracts.Read("agent_notices")), "status"));

        foreach (string id in types.Values.Where(value => value is not null).Select(value => value!.Id).Distinct())
            Assert.Contains("Allowed", await host.Command($"dev.allow {id}"));
        foreach (string type in types.Keys)
        {
            string status = Text(await tablet.Send(Contracts.Read(type)), "status");
            Assert.True(status is not ("blocked" or "off"), $"{type} answered {status} with its grant.");
        }
        await host.Close(tablet);

        foreach (string type in types.Keys)
            foreach (var broken in Broken(Contracts.Read(type)))
            {
                var next = await host.Open();
                var reply = await next.Exchange(Encoding.UTF8.GetBytes(broken));
                Assert.True(reply is null, $"The Host answered {broken}");
                await host.Close(next);
            }
    }

    /// <summary>One copy with an extra field and one per field with a value of another JSON type.</summary>
    private static IEnumerable<string> Broken(JsonObject sample)
    {
        var extra = sample.DeepClone().AsObject();
        extra["unexpected"] = "value";
        yield return extra.ToJsonString();
        foreach (var (name, value) in sample)
        {
            var copy = sample.DeepClone().AsObject();
            copy[name] = value!.GetValueKind() == System.Text.Json.JsonValueKind.String ? 1 : "1";
            yield return copy.ToJsonString();
        }
    }

    private static string Text(JsonNode reply, string name) => reply[name]!.GetValue<string>();
}
