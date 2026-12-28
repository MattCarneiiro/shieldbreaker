using System.Text.Json.Nodes;

namespace ShieldBreaker.Host.Tests;

public sealed class CodexAgentTests
{
    private sealed class Sink : IAgentSink
    {
        internal List<string> Calls { get; } = [];
        internal List<AgentApproval> Approvals { get; } = [];
        internal List<AgentChange> Changes { get; } = [];
        internal Action<AgentApproval>? OnApproval { get; set; }
        internal Action<string>? OnReady { get; set; }

        public void Ready(string savedId)
        {
            Calls.Add($"ready {savedId}");
            OnReady?.Invoke(savedId);
        }

        public void Event(AgentEventKind kind, string text) => Calls.Add($"{kind} {text}");
        public void Changed(AgentChange change) => Changes.Add(change);
        public void TurnEnded(AgentTurn result, string? error = null) => Calls.Add($"turn {result} {error}".TrimEnd());

        public void RequestApproval(AgentApproval approval)
        {
            Approvals.Add(approval);
            Calls.Add($"approval {approval.Id} {approval.Title}");
            OnApproval?.Invoke(approval);
        }

        public void ApprovalClosed(string approvalId) => Calls.Add($"closed {approvalId}");
        public void Exited(string? error) => Calls.Add($"exited {error}".TrimEnd());

        internal string[] Take()
        {
            string[] calls = [.. Calls];
            Calls.Clear();
            return calls;
        }
    }

    private const string Folder = @"C:\Work\Shield";

    private readonly FakeTransport program = new();
    private readonly Sink sink = new();

    private IAgentConnection Connect(AgentAccess access = AgentAccess.Read, string? savedId = null) =>
        new CodexAdapter(program.Start).Open(FakeAgent.Definition with { Access = access }, Folder, savedId, sink);

    private IAgentConnection Ready()
    {
        var connection = Connect();
        program.Receive("""{"id":1,"result":{}}""");
        program.Receive("""{"id":2,"result":{"thread":{"id":"T"}}}""");
        program.Take();
        sink.Take();
        return connection;
    }

    private IAgentConnection Working()
    {
        var connection = Ready();
        connection.Prompt("Hello");
        program.Receive("""{"id":3,"result":{"turn":{"id":"U"}}}""");
        program.Take();
        return connection;
    }

    private void Notify(string method, string fields = "", string thread = "T") => program.Receive(
        $"{{\"method\":\"{method}\",\"params\":{{\"threadId\":\"{thread}\"{(fields.Length > 0 ? "," : "")}{fields}}}}}");

    private void Item(string item, string thread = "T") => Notify("item/completed", $"\"item\":{item}", thread);

    private void Completed(string turn = "U", string status = "completed", string error = "null") =>
        Notify("turn/completed", $"\"turn\":{{\"id\":\"{turn}\",\"status\":\"{status}\",\"error\":{error}}}");

    private void Ask(string id, string method = "item/commandExecution/requestApproval",
        string fields = "\"command\":\"git push\"", string thread = "T") => program.Receive(
        $"{{\"id\":{id},\"method\":\"{method}\",\"params\":{{\"threadId\":\"{thread}\",{fields}}}}}");

    private static string Decision(string id, bool allow) =>
        $"{{\"id\":{id},\"result\":{{\"decision\":\"{(allow ? "accept" : "decline")}\"}}}}";

    [Theory]
    [InlineData(false, "read-only")]
    [InlineData(true, "workspace-write")]
    public void AConversationStartsAfterTheHandshake(bool write, string sandbox)
    {
        Connect(write ? AgentAccess.Write : AgentAccess.Read);
        Assert.Equal((@"C:\Tools\codex.exe", Folder), (program.Command!.Program, program.Command.Folder));
        Assert.Equal(["app-server"], program.Command.Arguments);
        var initialize = JsonNode.Parse(Assert.Single(program.Take()))!;
        Assert.Equal((1, "initialize", "shieldbreaker_host", "ShieldBreaker"),
            (initialize["id"]!.GetValue<int>(), initialize["method"]!.GetValue<string>(),
                initialize["params"]!["clientInfo"]!["name"]!.GetValue<string>(),
                initialize["params"]!["clientInfo"]!["title"]!.GetValue<string>()));
        Assert.Matches(@"\A\d+\.\d+\.\d+\z", initialize["params"]!["clientInfo"]!["version"]!.GetValue<string>());
        Assert.True(initialize["params"]!["capabilities"]!["experimentalApi"]!.GetValue<bool>());
        Assert.Null(initialize["jsonrpc"]);

        program.Receive("""{"id":1,"result":{"userAgent":"codex"}}""");
        program.Receive("""{"id":1,"result":{}}""");
        string[] sent = program.Take();
        Assert.Equal("""{"method":"initialized"}""", sent[0]);
        Assert.Equal($$$"""{"id":2,"method":"thread/start","params":{"cwd":"C:\\Work\\Shield","sandbox":"{{{sandbox}}}","approvalPolicy":"on-request"}}""",
            sent[1]);
        Assert.Equal(2, sent.Length);

        program.Receive("""{"id":2,"result":{"thread":{"id":"T"}}}""");
        program.Receive("""{"id":2,"result":{"thread":{"id":"other"}}}""");
        Assert.Equal(["ready T"], sink.Take());
        Assert.Empty(program.Take());
    }

    [Fact]
    public void ASavedConversationIsResumed()
    {
        Connect(AgentAccess.Write, "old");
        program.Receive("""{"id":1,"result":{}}""");
        Assert.Equal("""{"id":2,"method":"thread/resume","params":{"threadId":"old","excludeTurns":true,"cwd":"C:\\Work\\Shield","sandbox":"workspace-write","approvalPolicy":"on-request"}}""",
            program.Take()[^1]);
    }

    [Theory]
    [InlineData(1, "Sign in first.")]
    [InlineData(2, "No such conversation.")]
    public void AConversationThatCannotOpenEndsTheConnection(int request, string message)
    {
        var connection = Connect();
        connection.Prompt("Hello");
        if (request == 2) program.Receive("""{"id":1,"result":{}}""");
        program.Receive($$$"""{"id":{{{request}}},"error":{"code":1,"message":"{{{message}}}"}}""");
        Assert.Equal([$"exited {message}"], sink.Take());
        Assert.True(program.Disposed);

        program.Exit(1);
        program.Receive("""{"id":2,"result":{"thread":{"id":"T"}}}""");
        connection.Prompt("Again");
        connection.Interrupt();
        Assert.Empty(sink.Take());
    }

    [Fact]
    public void AnAnswerWithoutAConversationEndsTheConnection()
    {
        Connect();
        program.Receive("""{"id":1,"result":{}}""");
        program.Receive("""{"id":2,"result":{}}""");
        Assert.StartsWith("exited Codex didn't open", Assert.Single(sink.Take()));
        Assert.True(program.Disposed);
    }

    [Fact]
    public void APromptWaitsForTheConversation()
    {
        var connection = Connect();
        connection.Prompt("Fix it");
        Assert.Single(program.Take());
        program.Receive("""{"id":1,"result":{}}""");
        program.Take();
        program.Receive("""{"id":2,"result":{"thread":{"id":"T"}}}""");
        Assert.Equal("""{"id":3,"method":"turn/start","params":{"threadId":"T","input":[{"type":"text","text":"Fix it"}]}}""",
            Assert.Single(program.Take()));
        Assert.Equal(["ready T"], sink.Take());
    }

    [Fact]
    public void APromptFromReadyIsSentOnce()
    {
        var connection = Connect();
        sink.OnReady = _ => connection.Prompt("Now");
        program.Receive("""{"id":1,"result":{}}""");
        program.Take();
        program.Receive("""{"id":2,"result":{"thread":{"id":"T"}}}""");
        Assert.Contains("\"Now\"", Assert.Single(program.Take()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnEarlyInterruptionIsSentWhenTheTurnHasAnId(bool answerFirst)
    {
        var connection = Connect();
        connection.Interrupt();
        connection.Prompt("Hello");
        connection.Interrupt();
        connection.Interrupt();
        program.Receive("""{"id":1,"result":{}}""");
        program.Receive("""{"id":2,"result":{"thread":{"id":"T"}}}""");
        Assert.DoesNotContain("turn/interrupt", string.Concat(program.Take()));

        void Answered() => program.Receive("""{"id":3,"result":{"turn":{"id":"U"}}}""");
        void Started() => Notify("turn/started", "\"turn\":{\"id\":\"U\"}");
        if (answerFirst) { Answered(); Started(); }
        else { Started(); Answered(); }
        Assert.Equal("""{"id":4,"method":"turn/interrupt","params":{"threadId":"T","turnId":"U"}}""",
            Assert.Single(program.Take()));

        connection.Interrupt();
        Assert.Contains("\"id\":5,\"method\":\"turn/interrupt\"", Assert.Single(program.Take()));
        program.Receive("""{"id":5,"error":{"message":"Too late"}}""");
        sink.Take();
        Completed(status: "interrupted");
        Assert.Equal("""{"id":6,"method":"thread/backgroundTerminals/clean","params":{"threadId":"T"}}""",
            Assert.Single(program.Take()));
        // An older or newer Codex can refuse it. The turn has ended anyway.
        program.Receive("""{"id":6,"error":{"code":-32600,"message":"unknown"}}""");
        connection.Interrupt();
        Assert.Empty(program.Take());
        Assert.Equal(["turn Interrupted"], sink.Take());
        Assert.Empty(program.Take());
    }

    [Fact]
    public void ATurnShowsMessagesAndWhatTheAgentDid()
    {
        Working();
        Notify("item/started", "\"item\":{\"type\":\"commandExecution\",\"id\":\"c\",\"command\":\"dotnet test\"}");
        Item("""{"type":"userMessage","id":"u","content":[]}""");
        Item("""{"type":"reasoning","id":"r","text":"hidden"}""");
        Item("""{"type":"somethingNew","id":"n","text":"hidden"}""");
        Item("""{"type":"agentMessage","id":"m","text":"On it"}""");
        Item("""{"type":"agentMessage","id":"m","text":"On it"}""");
        Item("""{"type":"plan","id":"p","text":"1. Test"}""");
        Item("""{"type":"commandExecution","id":"c","command":"dotnet test","status":"completed","exitCode":0}""");
        Item("""{"type":"commandExecution","id":"shell","command":"\"powershell.exe\" -Command 'git status'","commandActions":[{"type":"unknown","command":"git status"}],"exitCode":0}""");
        Item("""{"type":"commandExecution","id":"f","command":"false","status":"failed","exitCode":1}""");
        Item("""{"type":"commandExecution","id":"g","command":"gone","status":"failed"}""");
        Item("""{"type":"commandExecution","id":"d","command":"rm x","status":"declined"}""");
        Item("""{"type":"fileChange","id":"e","status":"completed","changes":[{"path":"C:\\Work\\Shield\\src\\A.cs"},{"path":"B.cs"},{"path":"C:\\Work\\Other\\C.cs"}]}""");
        Item("""{"type":"fileChange","id":"x","status":"failed","changes":[{"path":"C:\\Work\\Shield\\A.cs"}]}""");
        Item("""{"type":"fileChange","id":"y","status":"declined","changes":[{"path":"C:\\Work\\Shield\\A.cs"}]}""");
        Item("""{"type":"fileChange","id":"z","changes":[]}""");
        Item("""{"type":"mcpToolCall","id":"t","server":"docs","tool":"search","status":"completed"}""");
        Item("""{"type":"mcpToolCall","id":"s","server":"docs","tool":"search","status":"failed"}""");
        Item("""{"type":"webSearch","id":"w","query":"xunit"}""");
        Item("""{"type":"agentMessage","id":"other","text":"subagent"}""", thread: "S");
        Completed();
        Assert.Equal(
        [
            "Message On it", "Message 1. Test", "Activity Ran: dotnet test", "Activity Ran: git status",
            "Activity Failed (exit 1): false",
            "Activity Failed: gone", "Activity Declined: rm x", @"Activity Changed: src\A.cs, B.cs, ..\Other\C.cs",
            "Activity Failed to change: A.cs", "Activity Declined changes: A.cs", "Activity Used tool: docs/search",
            "Activity Tool failed: docs/search", "Activity Searched the web: xunit", "turn Completed"
        ], sink.Take());
    }

    private static string FileChange(string id, string status, params string[] changes) =>
        $$"""{"type":"fileChange","id":"{{id}}","status":"{{status}}","changes":[{{string.Join(',', changes)}}]}""";

    private static string FileUpdate(string path, string kind, string diff, string extra = "") =>
        $$"""{"path":"{{path}}","kind":{"type":"{{kind}}"{{extra}}},"diff":"{{diff}}"}""";

    [Fact]
    public void AppliedFileChangesAreReportedWithTheirDiffs()
    {
        Working();
        Item(FileChange("a", "completed",
            FileUpdate(@"C:\\Work\\Shield\\new.txt", "add", "one\\n\\n- two\\n"),
            FileUpdate("old.txt", "delete", "gone\\n"),
            FileUpdate("a.cs", "update", "@@ -1 +1 @@\\n-a\\n+b\\n"),
            FileUpdate(@"C:\\Work\\Shield\\b.cs", "update",
                "@@ -1 +1 @@\\n-c\\n+d\\n\\n\\nMoved to: C:\\\\Work\\\\Shield\\\\src\\\\c.cs",
                """, "move_path":"C:\\Work\\Shield\\src\\c.cs" """)));
        Assert.Equal(
        [
            new AgentChange("new.txt", AgentChangeKind.Added, "+one\n+\n+- two"),
            new AgentChange("old.txt", AgentChangeKind.Deleted, "-gone"),
            new AgentChange("a.cs", AgentChangeKind.Modified, "@@ -1 +1 @@\n-a\n+b\n"),
            new AgentChange(@"b.cs → src\c.cs", AgentChangeKind.Modified, "@@ -1 +1 @@\n-c\n+d\n")
        ], sink.Changes);
    }

    [Fact]
    public void OnlyACompletedFileChangeOfThisConversationIsReportedOnce()
    {
        Working();
        string update = FileUpdate("a.cs", "update", "@@ -1 +1 @@\\n-a\\n+b");
        Notify("item/started", $"\"item\":{FileChange("a", "inProgress", update)}");
        Item(FileChange("f", "failed", update));
        Item(FileChange("d", "declined", update));
        Item(FileChange("s", "completed", update), thread: "S");
        Assert.Empty(sink.Changes);
        Item(FileChange("a", "completed", update));
        Item(FileChange("a", "completed", update));
        Assert.Single(sink.Changes);
    }

    [Fact]
    public void LongCommandsAreShortened()
    {
        Working();
        Item($$"""{"type":"commandExecution","id":"c","command":"{{new string('a', 999)}}😀b","exitCode":0}""");
        Assert.Equal($"Activity Ran: {new string('a', 999)}…", Assert.Single(sink.Take()));
    }

    [Fact]
    public void RepeatedAndLateEndsDoNotTouchTheNextTurn()
    {
        var connection = Ready();
        connection.Prompt("One");
        // The end comes before the answer to turn/start.
        Completed("U1");
        program.Receive("""{"id":3,"result":{"turn":{"id":"U1"}}}""");
        Completed("U1");
        Assert.Equal(["turn Completed"], sink.Take());

        connection.Prompt("Two");
        Notify("turn/started", "\"turn\":{\"id\":\"U1\"}");
        program.Receive("""{"id":3,"result":{"turn":{"id":"U1"}}}""");
        Completed("U1");
        Assert.Empty(sink.Take());
        program.Receive("""{"id":4,"result":{"turn":{"id":"U2"}}}""");
        Completed("U3");
        Assert.Empty(sink.Take());
        program.Take();
        connection.Interrupt();
        Assert.Contains("\"turnId\":\"U2\"", Assert.Single(program.Take()));
        Completed("U2", "interrupted");
        Assert.Equal(["turn Interrupted"], sink.Take());
    }

    [Fact]
    public void FailuresAreReportedOnce()
    {
        var connection = Working();
        Notify("error", "\"error\":{\"message\":\"No network\"},\"willRetry\":true");
        Notify("error", "\"error\":{\"message\":\"No network\"},\"willRetry\":true");
        Notify("error", "\"error\":{\"message\":\"Gave up\"},\"willRetry\":false");
        Completed(status: "failed", error: "{\"message\":\"Gave up\"}");
        Assert.Equal(["Notice Codex is trying again: No network", "turn Failed Gave up"], sink.Take());

        // Without a message in the turn, the one of the error notification counts.
        connection.Prompt("Two");
        Notify("error", "\"error\":{\"message\":\"Quota\"},\"willRetry\":false");
        Completed("U2", "failed");
        Assert.Equal(["turn Failed Quota"], sink.Take());

        connection.Prompt("Three");
        program.Receive("""{"id":5,"error":{"message":"Busy"}}""");
        Assert.Equal(["turn Failed Busy"], sink.Take());

        Notify("error", "\"error\":{\"message\":\"Later\"},\"willRetry\":false");
        Assert.Equal(["Error Later"], sink.Take());
        Assert.False(program.Disposed);
    }

    [Fact]
    public void AnApprovalNamesTheInnerCommandAndKeepsTheWholeLine()
    {
        Working();
        Ask("7", fields: "\"command\":\"pwsh -Command 'git push'\",\"commandActions\":[{\"type\":\"unknown\",\"command\":\"git push\"}]");
        Ask("8", fields: "\"command\":\"a; b\",\"commandActions\":[{\"command\":\"a\"},{\"command\":\"b\"}]");
        Assert.Equal(["approval codex-1 Run git push", "approval codex-2 Run a; b"], sink.Take());
        Assert.Equal("Command:\n    pwsh -Command 'git push'", sink.Approvals[0].Detail);
    }

    [Fact]
    public void ApprovalsAreAnsweredWithTheProgramsOwnId()
    {
        var connection = Working();
        Ask("7", fields: "\"command\":\"git  push\\norigin\",\"reason\":\"Needs network\"");
        Ask("7");
        Ask("\"7\"", fields: "\"reason\":null");
        Assert.Equal(["approval codex-1 Run git push origin", "approval codex-2 Run a command"], sink.Take());
        Assert.Equal("Command:\n    git  push\n    origin\n" +
            "Agent's reason (text of the agent, not a part of the command):\n    Needs network", sink.Approvals[0].Detail);
        Assert.Empty(program.Take());

        connection.Answer("codex-2", allow: false);
        connection.Answer("codex-1", allow: true);
        connection.Answer("codex-1", allow: false);
        connection.Answer("unknown", allow: true);
        Assert.Equal([Decision("\"7\"", false), Decision("7", true)], program.Take());

        Notify("serverRequest/resolved", "\"requestId\":7");
        Assert.Empty(sink.Take());
    }

    private void Changing(string item, string diff, string method = "item/started") => Notify(method,
        method == "item/started"
            ? $"\"item\":{{\"type\":\"fileChange\",\"id\":\"{item}\",\"changes\":[{Change(diff)}]}}"
            : $"\"itemId\":\"{item}\",\"changes\":[{Change(diff)}]");

    private static string Change(string diff) =>
        $"{{\"path\":\"C:\\\\Work\\\\Shield\\\\A.cs\",\"kind\":{{\"type\":\"update\"}},\"diff\":\"{diff}\"}}";

    [Fact]
    public void AFileApprovalShowsTheChangeOfItsItem()
    {
        Working();
        Changing("e", "+one");
        Ask("1", "item/fileChange/requestApproval", "\"itemId\":\"e\",\"reason\":\"Fix\"");
        Assert.Equal(["approval codex-1 Change files"], sink.Take());
        Assert.Equal("Change file:\n    A.cs\nDiff:\n    +one\n" +
            "Agent's reason (text of the agent, not a part of the change):\n    Fix", sink.Approvals[0].Detail);
        Assert.Empty(program.Take());
    }

    [Fact]
    public void AFileApprovalWithoutAKnownChangeIsDeclined()
    {
        Working();
        Ask("2", "item/fileChange/requestApproval", "\"itemId\":\"missing\"");
        Notify("item/started", "\"item\":{\"type\":\"fileChange\",\"id\":\"n\",\"changes\":[{\"path\":\"A.cs\"}]}");
        Ask("3", "item/fileChange/requestApproval", "\"itemId\":\"n\"");
        Ask("4", fields: "\"command\":\"ls\",\"scope\":\"session\"");
        Assert.Empty(sink.Approvals);
        Assert.Equal([Decision("2", false), Decision("3", false), Decision("4", false)], program.Take());
        Assert.Equal(["Notice Declined: Change files. The Host doesn't know which files would change.",
            "Notice Declined: Change files. The Host doesn't know which files would change.",
            "Notice Declined: Run ls. It asks for something that the Host can't show."], sink.Take());
    }

    [Theory]
    [InlineData("item/started")]
    [InlineData("item/fileChange/patchUpdated")]
    public void ARewrittenChangeDeclinesItsWaitingRequest(string method)
    {
        var connection = Working();
        Changing("e", "+one");
        Ask("1", "item/fileChange/requestApproval", "\"itemId\":\"e\"");
        sink.Take();
        Changing("e", "+one", method);
        Assert.Empty(sink.Take());
        Changing("e", "+two", method);
        Assert.Equal(["closed codex-1", "Notice Declined: Change files. The change was rewritten after the request."],
            sink.Take());
        Assert.Equal([Decision("1", false)], program.Take());
        connection.Answer("codex-1", allow: true);
        Assert.Empty(program.Take());
        Ask("2", "item/fileChange/requestApproval", "\"itemId\":\"e\"");
        Assert.Contains("+two", sink.Approvals[^1].Detail);
    }

    [Fact]
    public void ResolvedAndFinishedTurnsCloseApprovals()
    {
        var connection = Working();
        Ask("\"a\"");
        Ask("8");
        sink.Take();
        Notify("serverRequest/resolved", "\"requestId\":\"a\"");
        Notify("serverRequest/resolved", "\"requestId\":\"a\"");
        Notify("serverRequest/resolved", "\"requestId\":\"8\"");
        Assert.Equal(["closed codex-1"], sink.Take());
        Completed(status: "interrupted");
        Assert.Equal(["closed codex-2", "turn Interrupted"], sink.Take());
        program.Take();
        connection.Answer("codex-1", allow: true);
        connection.Answer("codex-2", allow: true);
        Assert.Empty(program.Take());
    }

    [Fact]
    public void TheSinkMayAnswerWhileItIsAsked()
    {
        var connection = Working();
        sink.OnApproval = approval => connection.Answer(approval.Id, allow: false);
        Ask("9");
        Assert.Equal(Decision("9", false), Assert.Single(program.Take()));
    }

    [Fact]
    public void OtherRequestsAndSubagentsAreRefused()
    {
        Working();
        Ask("3", "item/tool/requestUserInput", "\"questions\":[]");
        Ask("4", thread: "S");
        Ask("5", "item/fileChange/requestApproval", "\"reason\":null", thread: "S");
        Assert.Empty(sink.Take());
        Assert.Equal(["""{"id":3,"error":{"code":-32601,"message":"Not supported"}}""",
            Decision("4", false), Decision("5", false)], program.Take());
        Notify("turn/completed", "\"turn\":{\"id\":\"U\",\"status\":\"completed\"}", "S");
        program.Receive("""{"method":"account/updated","params":{}}""");
        program.Receive("""{"method":"item/completed"}""");
        program.Receive("""{"id":"x","result":{}}""");
        Assert.Empty(sink.Take());
    }

    [Theory]
    [InlineData(0, "exited")]
    [InlineData(null, "exited")]
    [InlineData(5, "exited Codex ended with exit code 5.")]
    public void TheEndOfTheProgramIsReportedOnce(int? code, string expected)
    {
        var connection = Working();
        Ask("1");
        sink.Take();
        program.Exit(code);
        program.Exit(code);
        Completed();
        connection.Answer("codex-1", allow: true);
        connection.Prompt("More");
        Assert.Equal([expected], sink.Take());
        Assert.Empty(program.Take());
    }

    [Fact]
    public void AClosedConnectionIsSilent()
    {
        var connection = Working();
        connection.Dispose();
        connection.Dispose();
        Assert.True(program.Disposed);
        Completed();
        program.Exit(1);
        Assert.Empty(sink.Take());
    }

    private Task<IReadOnlyList<SavedAgentSession>> ListSaved(CancellationToken stop = default) =>
        ((IAgentAdapter)new CodexAdapter(program.Start)).ListSaved(FakeAgent.Definition, Folder, stop);

    [Fact]
    public async Task SavedConversationsAreListedOnAShortConnection()
    {
        var listing = ListSaved();
        Assert.Equal(Folder, program.Command!.Folder);
        Assert.Contains("\"method\":\"initialize\"", Assert.Single(program.Take()));
        program.Receive("""{"id":1,"result":{}}""");
        Assert.Equal(["""{"method":"initialized"}""",
            """{"id":2,"method":"thread/list","params":{"cwd":"C:\\Work\\Shield","limit":10,"sortKey":"updated_at","sourceKinds":["cli","vscode","exec","appServer"]}}"""],
            program.Take());
        program.Receive("""{"id":9,"method":"item/tool/requestUserInput","params":{}}""");
        program.Receive("""{"method":"thread/started","params":{}}""");
        Assert.False(listing.IsCompleted);
        program.Receive("""{"id":2,"result":{"data":[{"id":"a","name":"Named","preview":"ignored","updatedAt":1798400000},{"id":"b","name":null,"preview":"First words","updatedAt":5},{"preview":"no id"},{"id":"c"}]}}""");

        Assert.Equal([new("a", "Named", DateTimeOffset.FromUnixTimeSeconds(1798400000)),
            new("b", "First words", DateTimeOffset.FromUnixTimeSeconds(5)), new("c", "", DateTimeOffset.UnixEpoch)],
            await listing);
        Assert.True(program.Disposed);
        Assert.Empty(sink.Take());
    }

    [Theory]
    [InlineData("""{"id":1,"error":{"message":"Sign in first."}}""")]
    [InlineData("""{"id":2,"error":{"message":"Broken"}}""")]
    [InlineData("""{"id":2,"result":{}}""")]
    [InlineData(null)]
    public async Task AListThatFailsClosesTheConnection(string? answer)
    {
        var listing = ListSaved();
        if (answer?.StartsWith("{\"id\":2") == true) program.Receive("""{"id":1,"result":{}}""");
        if (answer is null) program.Exit(1);
        else program.Receive(answer);
        await Assert.ThrowsAsync<IOException>(() => listing);
        Assert.True(program.Disposed);
    }

    [Fact]
    public async Task AListStopsWhenTheCallerGivesUp()
    {
        using var stop = new CancellationTokenSource();
        var listing = ListSaved(stop.Token);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => listing);
        Assert.True(program.Disposed);
    }

    [Fact]
    public void TheHostSessionFollowsACodexConversation()
    {
        using var hub = new AgentHub([FakeAgent.Definition], [new CodexAdapter(program.Start)], _ => { }, _ => true);
        Assert.Equal(AgentStart.Started, hub.Start(FakeAgent.Definition, new("Demo", Folder), null, out var session));
        Assert.Equal(AgentPrompt.Accepted, session!.Prompt("Hello"));
        program.Receive("""{"id":1,"result":{}}""");
        program.Receive("""{"id":2,"result":{"thread":{"id":"T"}}}""");
        program.Receive("""{"id":3,"result":{"turn":{"id":"U"}}}""");
        Item("""{"type":"agentMessage","id":"m","text":"Hi"}""");
        Ask("1");
        Assert.Equal(Decision("1", false), program.Take()[^1]);
        Completed();
        Assert.Equal((AgentState.Idle, AgentTurn.Completed, "T"),
            (session.Snapshot.State, session.Snapshot.LastTurn, session.SavedId));
        Assert.Equal([new(AgentEventKind.Prompt, "Hello"), new(AgentEventKind.Message, "Hi"),
            new(AgentEventKind.Notice, "Declined: Run git push")], session.Read(0, 10).Events);

        program.Failure = new IOException();
        Assert.Equal(AgentStart.Failed, hub.Start(FakeAgent.Definition, new("Demo", Folder), null, out _));
    }
}
