using System.Text.Json.Nodes;

namespace ShieldBreaker.Host.Tests.Integration;

public sealed class GrantAskFlowTests
{
    private static async Task<string> Status(Tablet tablet, string type, params (string, string?)[] fields) =>
        (await tablet.Request(type, fields))["status"]!.GetValue<string>();

    private static Task<string> Ask(Tablet tablet, string what) => Status(tablet, "grant_ask", ("for", what));

    [Fact]
    public async Task TheTabletAsksAndOnlyThePcAllows()
    {
        await using var host = new HostFixture();
        await host.Start();
        using var tablet = await host.Open();
        await host.Command("dev.allow input.mouse");

        Assert.Equal("waiting", await Ask(tablet, "input.keyboard"));
        Assert.Contains("Tablet asks for input.keyboard. To allow it, type: dev.allow input.keyboard", host.Output.ToString());
        // The permission that the tablet has can't be used to answer.
        Assert.Equal("protected", await Status(tablet, "input_pointer", ("action", "click"), ("x", "0"), ("y", "0")));
        Assert.Equal("blocked", await Status(tablet, "input_key", ("key", "enter")));
        Assert.Equal("waiting", await Ask(tablet, "input.keyboard"));
        Assert.Empty(host.Actions);

        host.Services.Asks.Answer(host.Services.Asks.Current!, allow: true);

        Assert.Equal("allowed", await Ask(tablet, "input.keyboard"));
        Assert.True(host.Services.Grants.List().Single(grant => grant.Id == "input.keyboard").Allowed);
        Assert.Equal("done", await Status(tablet, "input_key", ("key", "enter")));
    }

    [Fact]
    public async Task AQuestionEndsWithTheConnectionAndTheConsoleCanAllow()
    {
        await using var host = new HostFixture();
        await host.Start();
        var tablet = await host.Open();
        Assert.Equal("waiting", await Ask(tablet, "docker_list"));
        var question = host.Services.Asks.Current!;
        await host.Close(tablet);
        Assert.Null(host.Services.Asks.Current);
        host.Services.Asks.Answer(question, allow: true);
        Assert.DoesNotContain(host.Services.Grants.List(), grant => grant.Allowed);

        using var next = await host.Open();
        Assert.Equal("waiting", await Ask(next, "docker_list"));
        await host.Command("dev.allow docker.read");
        Assert.Equal("allowed", await Ask(next, "docker_list"));
        Assert.Null(host.Services.Asks.Current);
    }
}
