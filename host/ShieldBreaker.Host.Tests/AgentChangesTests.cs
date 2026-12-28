using System.Text;
using System.Text.Json.Nodes;

namespace ShieldBreaker.Host.Tests;

/// <summary>Keeps the changes of a fake agent and reads them through the paired protocol.</summary>
public sealed class AgentChangesTests : IDisposable
{
    private readonly FakeAgent fake = new();
    private readonly Workspace project = new("ShieldBreaker", @"C:\Work\Shield");
    private readonly ProjectSelection projects;
    private readonly AgentHub hub;
    private readonly DevRequests dev;
    private readonly ProbeProtocol protocol;
    private readonly List<string> console = [];

    public AgentChangesTests()
    {
        projects = new(new WorkspaceRegistry([project, new("Other", @"C:\Work\Other")]), _ => true);
        hub = new([FakeAgent.Definition], [fake], console.Add, _ => true);
        dev = new(new AgentChangesHandler(hub), new AgentChangeHandler(hub));
        protocol = new(dev: dev);
    }

    public void Dispose() => hub.Dispose();

    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, name + ".json"));

    private static byte[] Request(string type, string extra) => Encoding.UTF8.GetBytes(
        $"{{\"version\":1,\"type\":\"{type}\",\"requestId\":\"9b4f2d61-7a3c-4e58-8c1d-2f6a9e0b5c34\"{extra}}}");

    private ProbeProtocol.Reply? Raw(byte[] request) => protocol.Respond(request, authenticated: true,
        session: new HostSnapshot(false, 1), projects: projects);

    private JsonNode Send(byte[] request, int limit)
    {
        var reply = Raw(request);
        Assert.NotNull(reply);
        Assert.InRange(reply.Body.Length, 1, limit);
        return JsonNode.Parse(reply.Body)!;
    }

    private JsonNode List(string session = "1") => Send(
        Request("agent_changes", $",\"session\":\"{session}\""), AgentChangesHandler.ReplyBytes);

    private JsonNode Read(string change) => Send(
        Request("agent_change", $",\"change\":\"{change}\""), AgentChangeHandler.ReplyBytes);

    private static string Status(JsonNode reply) => reply["status"]!.GetValue<string>();
    private static bool Flag(JsonNode reply, string name) => reply["data"]![name]!.GetValue<bool>();
    private static JsonNode[] Listed(JsonNode reply) =>
        [.. reply["data"]!["changes"]!.AsArray().Select(change => change!)];
    private static string Value(JsonNode node, string name) => node[name]!.GetValue<string>();
    private static int Count(JsonNode node, string name) => node[name]!.GetValue<int>();

    private void Allow()
    {
        projects.Describe(true, "ShieldBreaker");
        dev.SetAllowed("agent.read", true);
    }

    private AgentSession Start()
    {
        Assert.Equal(AgentStart.Started, hub.Start(FakeAgent.Definition, project, null, out var session));
        session!.Ready("thread");
        return session;
    }

    private static void Change(AgentSession session, string diff, string path = "a.cs",
        AgentChangeKind kind = AgentChangeKind.Modified) => session.Changed(new(path, kind, diff));

    /// <summary>Reads every part of one diff.</summary>
    private (string Text, List<string> Parts) Drain(string change)
    {
        var parts = new List<string>();
        for (int position = 0; ;)
        {
            var reply = Read($"{change}:{position}");
            Assert.Equal("ok", Status(reply));
            parts.Add(Value(reply["data"]!, "text"));
            Assert.InRange(parts.Count, 1, 100);
            if (reply["data"]!["next"] is not { } next) return (string.Concat(parts), parts);
            Assert.True(next.GetValue<int>() > position, "The position must move.");
            position = next.GetValue<int>();
        }
    }

    [Fact]
    public void FixturesMatchASessionAndReadingNeedsItsGrant()
    {
        var session = Start();
        Change(session, "@@ -7,2 +7,2 @@\r\n var line = reader.ReadLine();\r\n-if (line == \"\") break;\r\n" +
            "+if (line is null) break;\r\n", @"src\Parser.cs");
        Change(session, "+one\n+two\n+three\n", @"src\ParserTests.cs", AgentChangeKind.Added);
        foreach (string name in new[] { "agent_changes", "agent_change" })
            Assert.Equal("blocked", Status(Send(Fixture(name), AgentChangeHandler.ReplyBytes)));
        dev.SetAllowed("agent.read", true);
        foreach (string name in new[] { "agent_changes", "agent_change" })
            Assert.Equal("no_project", Status(Send(Fixture(name), AgentChangeHandler.ReplyBytes)));
        projects.Describe(true, "ShieldBreaker");
        foreach (string name in new[] { "agent_changes", "agent_change" })
        {
            var reply = Send(Fixture(name), AgentChangeHandler.ReplyBytes);
            Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Fixture(name + "_ack")), reply), reply.ToJsonString());
        }
    }

    [Fact]
    public void OnlyOpeningADiffIsLoggedWithoutItsPath()
    {
        Allow();
        Change(Start(), "+Secret words\n+more", "secret.txt");
        console.Clear();
        Assert.Equal("", Raw(Request("agent_changes", ",\"session\":\"1\""))!.LogMessage);
        Assert.Equal("Tablet agent_change: showing a change of Codex in ShieldBreaker.",
            Raw(Request("agent_change", ",\"change\":\"1:1:0\""))!.LogMessage);
        Assert.Equal("", Raw(Request("agent_change", ",\"change\":\"1:1:3\""))!.LogMessage);
        Assert.Empty(console);
    }

    [Fact]
    public void AnotherProjectAClosedSessionOrAnUnknownChangeIsGone()
    {
        Allow();
        var session = Start();
        Assert.Equal("ok", Status(List()));
        Assert.Empty(Listed(List()));
        Change(session, "+a");
        Assert.Equal("gone", Status(List("2")));
        Assert.Equal("gone", Status(Read("2:1:0")));
        Assert.Equal("gone", Status(Read("1:2:0")));
        Assert.Equal("gone", Status(Read("1:1:3")));
        projects.Describe(true, "Other");
        Assert.Equal("gone", Status(List()));
        Assert.Equal("gone", Status(Read("1:1:0")));
        projects.Describe(true, "ShieldBreaker");
        session.Exited(null);
        // The changes of an ended session stay readable, and nothing is added to them.
        Change(session, "+late");
        Assert.Single(Listed(List()));
        Assert.Equal(AgentClose.Closed, hub.Close(1, "ShieldBreaker"));
        Start();
        Assert.Equal("gone", Status(List()));
        Assert.Empty(Listed(List("2")));
    }

    [Fact]
    public void TheListCountsLinesAndShowsTheNewestFirst()
    {
        Allow();
        var session = Start();
        Change(session, "@@\n context\n-old\n+new\n+newer\n", @"src\a.cs");
        Change(session, "-gone\n", "b → c", AgentChangeKind.Deleted);
        session.Changed(new("\u0001", AgentChangeKind.Added, "+ignored"));
        var listed = Listed(List());
        Assert.Equal(2, listed.Length);
        Assert.Equal((2, "b → c", "deleted", 0, 1), (Count(listed[0], "id"), Value(listed[0], "path"),
            Value(listed[0], "kind"), Count(listed[0], "added"), Count(listed[0], "removed")));
        Assert.Equal((1, "modified", 2, 1), (Count(listed[1], "id"), Value(listed[1], "kind"),
            Count(listed[1], "added"), Count(listed[1], "removed")));
        Assert.False(listed[0]["truncated"]!.GetValue<bool>());
        Assert.False(Flag(List(), "skipped"));
    }

    [Fact]
    public void ControlCharactersAreDropped()
    {
        Allow();
        Change(Start(), "+a\u001b[31m\r\n+\tb\u0000", "a\n\tb.cs");
        Assert.Equal("ab.cs", Value(Listed(List())[0], "path"));
        Assert.Equal("+a[31m\n+\tb", Drain("1:1").Text);
    }

    [Fact]
    public void OnlyTheNewestChangesStay()
    {
        Allow();
        var session = Start();
        for (int number = 1; number <= AgentChanges.MaxChanges + 3; number++) Change(session, "+a", $"{number}");
        var (changes, skipped) = session.Changes.List();
        Assert.Equal((AgentChanges.MaxChanges, true, 53L, 4L),
            (changes.Length, skipped, changes[0].Id, changes[^1].Id));
        Assert.True(Flag(List(), "skipped"));
        Assert.Equal("gone", Status(Read("1:3:0")));
    }

    [Fact]
    public void TheTextOfAllChangesIsLimited()
    {
        var session = Start();
        string diff = string.Join('\n', Enumerable.Repeat("+" + new string('x', 99), 600));
        for (int number = 0; number < 12; number++) Change(session, diff);
        var (changes, skipped) = session.Changes.List();
        Assert.True(skipped);
        Assert.InRange(changes.Sum(change => Encoding.UTF8.GetByteCount(change.Text)),
            AgentChanges.MaxTotalBytes - 64 * 1024, AgentChanges.MaxTotalBytes);
        Assert.All(changes, change => Assert.False(change.Truncated));
    }

    [Theory]
    [InlineData("x")]
    [InlineData("漢")]
    public void ALongDiffIsCutAfterAWholeLine(string unit)
    {
        Allow();
        var session = Start();
        string line = "+" + string.Concat(Enumerable.Repeat(unit, 99));
        Change(session, string.Join('\n', Enumerable.Repeat(line, 2000)));
        var change = session.Changes.Find(1)!;
        Assert.True(change.Truncated);
        Assert.Equal(2000, change.Added);
        Assert.InRange(Encoding.UTF8.GetByteCount(change.Text), AgentChanges.MaxDiffBytes - 400,
            AgentChanges.MaxDiffBytes);
        Assert.All(change.Text.Split('\n'), kept => Assert.Equal(line, kept));
        Assert.True(Listed(List())[0]["truncated"]!.GetValue<bool>());
        Assert.True(Flag(Read("1:1:0"), "truncated"));
    }

    [Fact]
    public void ALineBeyondTheWholeLimitIsNotKept()
    {
        var session = Start();
        Change(session, "@@\n+" + new string('x', AgentChanges.MaxDiffBytes));
        var change = session.Changes.Find(1)!;
        Assert.Equal(("@@", 1, true), (change.Text, change.Added, change.Truncated));
    }

    [Theory]
    [InlineData("a")]
    [InlineData("\"\\")]
    [InlineData("漢")]
    [InlineData("😀")]
    [InlineData("\u00a0\ue000")]
    public void PartsEndAfterALineAndDeliverTheWholeDiff(string unit)
    {
        Allow();
        var session = Start();
        string line = "+" + string.Concat(Enumerable.Repeat(unit, 200 / unit.Length));
        string diff = string.Join('\n', Enumerable.Repeat(line, 150));
        Change(session, diff, new string('漢', AgentChanges.MaxPathChars));
        var kept = session.Changes.Find(1)!.Text;
        var (text, parts) = Drain("1:1");
        Assert.Equal(kept, text);
        Assert.All(parts.Take(parts.Count - 1), part => Assert.EndsWith("\n", part));
    }

    [Theory]
    [InlineData("a")]
    [InlineData("\"")]
    [InlineData("😀")]
    [InlineData("\u00a0")]
    public void ALineLongerThanAPartIsDividedBetweenCharacters(string unit)
    {
        Allow();
        var session = Start();
        string diff = "@@\n+x" + string.Concat(Enumerable.Repeat(unit, 30000 / unit.Length)) + "\n+end";
        Change(session, diff, new string('p', AgentChanges.MaxPathChars));
        var (text, parts) = Drain("1:1");
        Assert.Equal(diff, text);
        Assert.True(parts.Count > 2);
        // A half character would arrive as the replacement character.
        Assert.DoesNotContain('\ufffd', text);
    }

    [Fact]
    public void ALongListFitsTheFrameAndShortensPathsInTheMiddle()
    {
        Allow();
        var session = Start();
        for (int number = 0; number < AgentChanges.MaxChanges; number++)
            Change(session, "+a", $@"src\{new string('漢', 300)}\File{number}.cs");
        var reply = List();
        var listed = Listed(reply);
        Assert.InRange(listed.Length, 1, AgentChanges.MaxChanges - 1);
        Assert.True(Flag(reply, "skipped"));
        Assert.Equal(AgentChanges.MaxChanges, Count(listed[0], "id"));
        string path = Value(listed[0], "path");
        Assert.Equal(AgentChangesHandler.ListedPathChars, path.Length);
        Assert.StartsWith(@"src\", path);
        Assert.EndsWith(@"\File49.cs", path);
        Assert.Contains('…', path);
        // The diff screen gets the whole path.
        Assert.EndsWith(@"\File49.cs", Value(Read("1:50:0")["data"]!, "path"));
        Assert.DoesNotContain('…', Value(Read("1:50:0")["data"]!, "path"));
    }

    [Theory]
    [InlineData("agent_changes", "")]
    [InlineData("agent_changes", ",\"session\":1")]
    [InlineData("agent_changes", ",\"session\":\"0\"")]
    [InlineData("agent_changes", ",\"session\":\"01\"")]
    [InlineData("agent_changes", ",\"session\":\"1\\n\"")]
    [InlineData("agent_changes", ",\"session\":\"1\",\"agent\":\"Codex\"")]
    [InlineData("agent_change", "")]
    [InlineData("agent_change", ",\"change\":\"1:1\"")]
    [InlineData("agent_change", ",\"change\":\"0:1:0\"")]
    [InlineData("agent_change", ",\"change\":\"1:0:0\"")]
    [InlineData("agent_change", ",\"change\":\"1:1:-1\"")]
    [InlineData("agent_change", ",\"change\":\"1:1:9999999999999999999\"")]
    [InlineData("agent_change", ",\"change\":1")]
    public void MalformedRequestsCloseTheConnection(string type, string extra)
    {
        Allow();
        Assert.Null(Raw(Request(type, extra)));
    }
}
