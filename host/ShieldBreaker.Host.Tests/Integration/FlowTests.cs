using System.Text.Json.Nodes;

namespace ShieldBreaker.Host.Tests.Integration;

public sealed class FlowTests
{
    [Fact]
    public async Task AConfiguredTaskRunsInTheProjectAndItsOutputAndResultReachTheTablet()
    {
        await using var host = new HostFixture();
        host.RegisterProjects();
        host.RegisterTasks(("Lint", "task", "echo Checking\r\necho 3 done\r\ncd"));
        await host.Start();
        using var tablet = await host.Open();
        await tablet.Request("projects", ("project", HostFixture.ProjectName));
        await host.Command("dev.allow task.run");
        await host.Command("dev.allow log.read");
        Assert.Null((await tablet.Request("tasks_list"))["data"]!["last"]);
        Assert.Equal("started", Text(await tablet.Request("tasks_run", ("task", "Lint")), "status"));

        string output = "", cursor = "0:0";
        await HostFixture.Until(() =>
        {
            var data = tablet.Request("logs_read", ("cursor", cursor)).GetAwaiter().GetResult()["data"]!;
            cursor = Text(data, "cursor");
            output += Text(data, "text");
            return Text(data["run"]!, "state") != "running" && !data["more"]!.GetValue<bool>();
        }, "the output of the task");

        Assert.Contains("Checking\n3 done\n", output);
        Assert.Contains(host.Project, output, StringComparison.OrdinalIgnoreCase);
        var last = (await tablet.Request("tasks_list"))["data"]!["last"]!;
        Assert.Equal(("succeeded", 0), (Text(last, "state"), last["exitCode"]!.GetValue<int>()));
        Assert.Contains("3 done", await host.Command("task.output"));
    }

    [Fact]
    public async Task AnAgentTakesAPromptAsksForApprovalReportsItsChangesAndCloses()
    {
        await using var host = new HostFixture();
        host.RegisterProjects();
        host.RegisterAgents();
        await host.Start();
        using var tablet = await host.Open();
        await tablet.Request("projects", ("project", HostFixture.ProjectName));
        foreach (string grant in new[] { "agent.read", "agent.prompt", "agent.approve", "agent.cancel" })
            await host.Command($"dev.allow {grant}");
        string cursor = Text((await tablet.Request("agent_notices", ("cursor", "new")))["data"]!, "cursor");

        var accepted = await tablet.Request("agent_prompt", ("agent", "Codex"), ("session", "0"), ("text", "Fix it."));
        Assert.Equal("accepted", Text(accepted, "status"));
        var agent = Assert.Single(host.Codex.Opened);
        Assert.Equal(host.Project, agent.Folder);
        agent.Sink.Ready("conversation-1");
        agent.Sink.Event(AgentEventKind.Message, "Looking at the parser.");
        var events = (await tablet.Request("agent_events", ("cursor", "1:0")))["data"]!;
        Assert.Equal(["prompt: Fix it.", "message: Looking at the parser."],
            events["events"]!.AsArray().Select(item => $"{Text(item!, "kind")}: {Text(item!, "text")}"));

        agent.Sink.RequestApproval(new("request-1", "Run git push", "Command:\n    git push"));
        Assert.Equal("waiting", await State(tablet));
        var approval = (await tablet.Request("agent_approval", ("session", "1")))["data"]!["approval"]!;
        Assert.Equal("Run git push", Text(approval, "title"));
        var answered = await tablet.Request("agent_answer", ("session", "1"),
            ("approval", approval["id"]!.ToJsonString()), ("decision", "allow"));
        Assert.Equal("answered", Text(answered, "status"));
        Assert.Contains("answer request-1 allow", agent.Calls);

        agent.Sink.Changed(new("src\\Parser.cs", AgentChangeKind.Modified, "@@ -1,1 +1,1 @@\n-old\n+new"));
        var changes = (await tablet.Request("agent_changes", ("session", "1")))["data"]!["changes"]!;
        Assert.Equal("src\\Parser.cs", Text(changes[0]!, "path"));
        var diff = await tablet.Request("agent_change", ("change", "1:1:0"));
        Assert.Contains("+new", Text(diff["data"]!, "text"));

        agent.Sink.TurnEnded(AgentTurn.Completed);
        Assert.Equal("idle", await State(tablet));
        var notices = (await tablet.Request("agent_notices", ("cursor", cursor)))["data"]!["notices"]!.AsArray();
        Assert.Equal(["waiting", "completed"], notices.Select(notice => Text(notice!, "kind")));

        Assert.Equal("closed", Text(await tablet.Request("agent_close", ("session", "1")), "status"));
        Assert.Contains("dispose", agent.Calls);
        Assert.Empty((await tablet.Request("agent_sessions"))["data"]!["sessions"]!.AsArray());
    }

    private static async Task<string> State(Tablet tablet) =>
        Text((await tablet.Request("agent_state", ("agent", "Codex")))["data"]!["session"]!, "state");

    private static string Text(JsonNode reply, string name) => reply[name]!.GetValue<string>();
}
