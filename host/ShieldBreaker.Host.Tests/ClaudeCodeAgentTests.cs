using System.Text.Json;

namespace ShieldBreaker.Host.Tests;

public sealed class ClaudeCodeAgentTests
{
    private const string Initialize =
        """{"type":"control_request","request_id":"init","request":{"subtype":"initialize"}}""";
    private const string Hello = """{"type":"user","message":{"role":"user","content":"Hello"}}""";

    private readonly FakeClaude claude = new();

    private IAgentConnection Open(string? savedId = null, AgentAccess access = AgentAccess.Read) =>
        new ClaudeCodeAdapter(claude.Start)
            .Open(FakeClaude.Definition(access), FakeClaude.Folder, savedId, claude);

    private IAgentConnection Ready()
    {
        var connection = Open();
        claude.Says(FakeClaude.Opened);
        claude.Calls.Clear();
        claude.Sent.Clear();
        return connection;
    }

    private static string Assistant(string content, string extra = "") =>
        $$"""{"type":"assistant","message":{"content":[{{content}}]}{{extra}}}""";

    private static string Ask(string requestId, string tool, string input) =>
        $$$"""{"type":"control_request","request_id":"{{{requestId}}}","request":{"subtype":"can_use_tool","tool_name":"{{{tool}}}","input":{{{input}}},"tool_use_id":"t"}}""";

    private static string Response(string requestId, string decision) =>
        $$$"""{"type":"control_response","response":{"subtype":"success","request_id":"{{{requestId}}}","response":{{{decision}}}}}""";

    [Fact]
    public void ANewConversationStartsWithAFixedCommandAndItsOwnId()
    {
        Open();
        var command = claude.Commands[0];
        Assert.Equal((@"C:\Tools\claude.exe", FakeClaude.Folder), (command.Program, command.Folder));
        string id = command.Arguments[^1];
        Assert.True(Guid.TryParseExact(id, "D", out _));
        Assert.Equal(["-p", "--input-format", "stream-json", "--output-format", "stream-json", "--verbose",
            "--permission-prompt-tool", "stdio", "--permission-mode", "manual", "--session-id", id], command.Arguments);
        Assert.Equal([Initialize], claude.Sent);
        Assert.Empty(claude.Calls);

        claude.Says(FakeClaude.Opened, FakeClaude.Opened);
        Assert.Equal([$"ready {id}"], claude.Calls);
    }

    [Fact]
    public void AContinuedConversationKeepsItsIdAndWriteAllowsEdits()
    {
        string id = Guid.NewGuid().ToString();
        Open(id, AgentAccess.Write);
        Assert.Equal(["--permission-mode", "acceptEdits", "--resume", id], claude.Commands[0].Arguments.TakeLast(4));
        claude.Says(FakeClaude.Opened);
        Assert.Equal([$"ready {id}"], claude.Calls);
    }

    [Theory]
    [InlineData("--dangerously-skip-permissions")]
    [InlineData("thread_1")]
    [InlineData("")]
    public void AnIdOfAnotherFormStartsNothing(string savedId)
    {
        Assert.Throws<InvalidOperationException>(() => Open(savedId));
        Assert.Empty(claude.Commands);
    }

    [Fact]
    public void APromptWaitsUntilTheProgramIsReady()
    {
        var connection = Open();
        connection.Prompt("Hello");
        Assert.Equal([Initialize], claude.Sent);
        claude.Says(FakeClaude.Opened, FakeClaude.Opened);
        Assert.Equal([Initialize, Hello], claude.Sent);
    }

    [Fact]
    public void AnInterruptBeforeReadyEndsTheTurnWithoutSendingThePrompt()
    {
        var connection = Open();
        connection.Interrupt();
        Assert.Empty(claude.Calls);
        connection.Prompt("Hello");
        connection.Interrupt();
        connection.Interrupt();
        claude.Says(FakeClaude.Opened);
        Assert.Equal([Initialize], claude.Sent);
        Assert.Equal("turn Interrupted", claude.Calls[0]);
        Assert.Equal(2, claude.Calls.Count);
    }

    [Fact]
    public void AFailedInitializationEndsTheConnection()
    {
        var connection = Open();
        connection.Prompt("Hello");
        claude.Says("""{"type":"control_response","response":{"subtype":"error","request_id":"init","error":"No."}}""",
            FakeClaude.Opened);
        claude.Ends(1);
        connection.Prompt("Hello");
        Assert.Equal(["exited Claude Code could not open the conversation. No."], claude.Calls);
        Assert.Equal([Initialize], claude.Sent);
        Assert.True(claude.Disposed);
    }

    [Theory]
    [InlineData(null, "Claude Code could not open the conversation.")]
    [InlineData(1, "Claude Code could not open the conversation. Exit code 1.")]
    public void AnEndBeforeReadyHasAClearText(int? exitCode, string error)
    {
        Open();
        claude.Ends(exitCode);
        claude.Ends(exitCode);
        Assert.Equal([$"exited {error}"], claude.Calls);
    }

    [Fact]
    public void TextAndToolsBecomeEvents()
    {
        Ready().Prompt("Hello");
        claude.Says(
            Assistant("""{"type":"thinking","thinking":"x"},{"type":"text","text":"I will look."}""",
                ",\"parent_tool_use_id\":null"),
            Assistant("""{"type":"tool_use","id":"1","name":"Bash","input":{"command":"git status"}}"""),
            Assistant("""{"type":"tool_use","id":"2","name":"PowerShell","input":{"command":"Get-Date"}}"""),
            Assistant("""{"type":"tool_use","id":"3","name":"Edit","input":{"file_path":"C:\\Work\\Shield\\src\\a.cs"}}"""),
            Assistant("""{"type":"tool_use","id":"4","name":"Write","input":{"file_path":"C:\\Work\\notes.txt"}}"""),
            Assistant("""{"type":"tool_use","id":"5","name":"Read","input":{"file_path":"c:\\work\\shield\\b.md"}}"""),
            Assistant("""{"type":"tool_use","id":"6","name":"WebSearch","input":{"query":"x"}}"""),
            Assistant("""{"type":"tool_use","id":"6","name":"WebSearch","input":{"query":"x"}}"""),
            Assistant("""{"type":"text","text":"Inside a subagent."}""", ",\"parent_tool_use_id\":\"7\""),
            Assistant("""{"type":"text","text":"Please run /login."}""", ",\"error\":\"authentication_failed\""),
            """{"type":"user","message":{"content":[{"type":"tool_result","is_error":true,"content":"no"}]}}""",
            """{"type":"system","subtype":"init"}""",
            """{"type":"stream_event"}""",
            """{"type":"assistant","message":{"content":"plain"}}""",
            """{"other":1}""");
        Assert.Equal(
        [
            "Message: I will look.",
            "Activity: Bash: git status",
            "Activity: PowerShell: Get-Date",
            @"Activity: Edit: src\a.cs",
            @"Activity: Write: ..\notes.txt",
            "Activity: Read: b.md",
            "Activity: WebSearch"
        ], claude.Calls);
    }

    [Theory]
    [InlineData(FakeClaude.Completed, "turn Completed")]
    [InlineData("""{"type":"result","subtype":"success","is_error":true,"result":"Please run /login."}""",
        "turn Failed: Please run /login.")]
    [InlineData("""{"type":"result","subtype":"error_during_execution","is_error":true,"errors":["One.","Two."]}""",
        "turn Failed: One.\nTwo.")]
    [InlineData("""{"type":"result","subtype":"error_max_turns"}""",
        "turn Failed: Claude Code could not finish the turn.")]
    public void TheResultClosesTheTurnOnce(string result, string expected)
    {
        Ready().Prompt("Hello");
        claude.Says(result, result);
        Assert.Equal([expected], claude.Calls);
    }

    [Fact]
    public void AnInterruptAsksTheProgramAndTheResultConfirmsIt()
    {
        var connection = Ready();
        connection.Interrupt();
        Assert.Empty(claude.Sent);
        connection.Prompt("Hello");
        connection.Interrupt();
        connection.Interrupt();
        Assert.Equal(
        [
            Hello,
            """{"type":"control_request","request_id":"interrupt-1","request":{"subtype":"interrupt"}}""",
            """{"type":"control_request","request_id":"interrupt-2","request":{"subtype":"interrupt"}}"""
        ], claude.Sent);
        claude.Says("""{"type":"control_response","response":{"subtype":"success","request_id":"interrupt-1"}}""",
            """{"type":"result","subtype":"error_during_execution","is_error":true,"errors":["Aborted."]}""");

        // The request belongs to its turn. A normal result still counts.
        connection.Prompt("Hello");
        claude.Says("""{"type":"result","subtype":"error_during_execution","is_error":true,"result":"Broken."}""");
        connection.Prompt("Hello");
        connection.Interrupt();
        claude.Says(FakeClaude.Completed);
        Assert.Equal(["turn Interrupted", "turn Failed: Broken.", "turn Completed"], claude.Calls);
    }

    [Fact]
    public void AnAllowedToolGetsItsOwnInputBack()
    {
        var connection = Ready();
        claude.Says(Ask("a", "Bash", """{"command":"git push","timeout":5}"""));
        claude.Says(Ask("a", "Bash", """{"command":"git push","timeout":5}"""));
        Assert.Equal(["approval a | Bash: git push"], claude.Calls);
        Assert.Equal("Tool:\n    Bash\nTarget:\n    git push\nInput:\n    {\n      \"command\": \"git push\"," +
            "\n      \"timeout\": 5\n    }", claude.Approvals[0].Detail);
        Assert.Empty(claude.Sent);
        connection.Answer("a", allow: true);
        connection.Answer("a", allow: false);
        connection.Answer("unknown", allow: true);
        Assert.Equal([Response("a", """{"behavior":"allow","updatedInput":{"command":"git push","timeout":5}}""")],
            claude.Sent);
    }

    [Fact]
    public void TheSinkMayAnswerAtOnce()
    {
        var connection = Ready();
        claude.OnApproval = approval => connection.Answer(approval.Id, allow: false);
        claude.Says(Ask("a", "Write", """{"file_path":"C:\\Work\\Shield\\a.txt","content":"x"}"""));
        Assert.Equal([@"approval a | Write: a.txt"], claude.Calls);
        Assert.Equal("Tool:\n    Write\nFile:\n    a.txt\nNew content of the whole file:\n+ x",
            claude.Approvals[0].Detail);
        Assert.Equal([Response("a", """{"behavior":"deny","message":"Declined by the user."}""")], claude.Sent);
    }

    [Fact]
    public void TitlesAreShortAndUnknownInputStaysReadable()
    {
        Ready();
        string command = new('x', 100);
        claude.Says(Ask("a", "Bash", $$"""{"command":"{{command}}"}"""),
            Ask("b", "Bash", """{"command":"git add .\ngit commit"}"""),
            Ask("c", "WebFetch", """{"url":"https://example.com"}"""),
            Ask("d", "mcp__files__remove", """{"id":7}"""),
            Ask("e", "Grep", """{"pattern":"x","path":"C:\\Work\\Shield\\src"}"""));
        Assert.Equal(
        [
            $"approval a | {("Bash: " + command)[..80]}…",
            "approval b | Bash: git add .…",
            "approval c | WebFetch: https://example.com",
            "approval d | mcp__files__remove",
            "approval e | Grep: src"
        ], claude.Calls);
        Assert.Contains($"Target:\n    {command}\n", claude.Approvals[0].Detail);
        Assert.Contains("Target:\n    git add .\n    git commit\n", claude.Approvals[1].Detail);
        Assert.Contains("\"id\": 7", claude.Approvals[3].Detail);
        Assert.Contains("\"pattern\": \"x\"", claude.Approvals[4].Detail);
    }

    [Fact]
    public void ACancelledRequestIsClosedAndNeedsNoAnswer()
    {
        var connection = Ready();
        claude.Says(Ask("a", "Bash", """{"command":"git push"}"""));
        claude.Calls.Clear();
        claude.Says("""{"type":"control_cancel_request","request_id":"a"}""",
            """{"type":"control_cancel_request","request_id":"a"}""",
            """{"type":"control_cancel_request","request_id":"b"}""");
        connection.Answer("a", allow: true);
        Assert.Equal(["closed a"], claude.Calls);
        Assert.Empty(claude.Sent);
    }

    [Fact]
    public void OtherRequestsAreRefused()
    {
        Ready();
        claude.Says("""{"type":"control_request","request_id":"h","request":{"subtype":"hook_callback"}}""");
        Assert.Empty(claude.Calls);
        Assert.Equal(
            ["""{"type":"control_response","response":{"subtype":"error","request_id":"h","error":"Not supported"}}"""],
            claude.Sent);
    }

    [Fact]
    public void AnEndDuringATurnClosesOpenRequestsFirst()
    {
        var connection = Ready();
        connection.Prompt("Hello");
        claude.Says(Ask("a", "Bash", """{"command":"git push"}"""));
        claude.Calls.Clear();
        claude.Sent.Clear();
        claude.Ends(3);
        connection.Answer("a", allow: true);
        connection.Interrupt();
        claude.Says(FakeClaude.Completed);
        Assert.Equal(["closed a", "exited Claude Code stopped. Exit code 3."], claude.Calls);
        Assert.Empty(claude.Sent);
    }

    [Fact]
    public void AClosedConnectionIsSilent()
    {
        var connection = Ready();
        connection.Prompt("Hello");
        connection.Dispose();
        claude.Says(FakeClaude.Completed);
        claude.Ends(0);
        Assert.True(claude.Disposed);
        Assert.Empty(claude.Calls);
    }

    private static string Use(string id, string tool, object input) => Assistant(JsonSerializer.Serialize(
        new { type = "tool_use", id, name = tool, input }));

    private static string Result(string id, bool failed = false, string parent = "null") =>
        $$$"""{"type":"user","parent_tool_use_id":{{{parent}}},"message":{"content":[{"type":"tool_result","tool_use_id":"{{{id}}}","is_error":{{{(failed ? "true" : "false")}}},"content":"x"}]}}""";

    private static object Replace(string path, string before, string after) =>
        new { file_path = path, old_string = before, new_string = after };

    [Fact]
    public void AnEditBecomesAChangeWhenItsToolSucceeds()
    {
        Ready().Prompt("Hello");
        claude.Says(Use("1", "Edit", Replace(@"C:\Work\Shield\src\a.cs", "one\ntwo", "one\nthree")),
            Use("2", "Write", new { file_path = "notes.txt", content = "first\nsecond\n" }),
            Use("3", "MultiEdit", new
            {
                file_path = @"C:\Work\Shield\b.cs",
                edits = new object[]
                {
                    new { old_string = "a", new_string = "b" },
                    new { old_string = "c", new_string = "", replace_all = true }
                }
            }));
        Assert.Empty(claude.Changes);
        claude.Says(Result("2"), Result("1"), Result("3"), Result("1"), Result("unknown"));
        Assert.Equal(
        [
            new AgentChange("notes.txt", AgentChangeKind.Modified, "+first\n+second"),
            new AgentChange(@"src\a.cs", AgentChangeKind.Modified, "@@\n one\n-two\n+three"),
            new AgentChange("b.cs", AgentChangeKind.Modified, "@@\n-a\n+b\n@@ every occurrence @@\n-c")
        ], claude.Changes);
    }

    [Fact]
    public void AFailedToolChangesNothingAndASubagentDoes()
    {
        Ready().Prompt("Hello");
        claude.Says(Use("1", "Edit", Replace("a.cs", "a", "b")), Result("1", failed: true), Result("1"));
        Assert.Empty(claude.Changes);
        claude.Calls.Clear();
        claude.Says(Assistant(JsonSerializer.Serialize(new
        {
            type = "tool_use", id = "2", name = "Edit", input = Replace("sub.cs", "a", "b")
        }), ",\"parent_tool_use_id\":\"task\""), Result("2", parent: "\"task\""));
        Assert.Equal("sub.cs", Assert.Single(claude.Changes).Path);
        // Its steps still don't become events.
        Assert.Empty(claude.Calls);
    }

    [Theory]
    [InlineData("Read", "{\"file_path\":\"a\"}")]
    [InlineData("Edit", "{\"file_path\":\"a\",\"old_string\":\"a\"}")]
    [InlineData("Edit", "{\"old_string\":\"a\",\"new_string\":\"b\"}")]
    [InlineData("MultiEdit", "{\"file_path\":\"a\",\"edits\":[]}")]
    [InlineData("MultiEdit", "{\"file_path\":\"a\",\"edits\":\"x\"}")]
    [InlineData("Write", "{\"file_path\":\"a\",\"content\":1}")]
    public void AnotherToolOrAnUnreadableInputChangesNothing(string tool, string input)
    {
        Ready().Prompt("Hello");
        claude.Says(Assistant($$"""{"type":"tool_use","id":"1","name":"{{tool}}","input":{{input}}}"""),
            Result("1"), """{"type":"user","message":{"content":"text"}}""");
        Assert.Empty(claude.Changes);
    }

    [Fact]
    public void AnEditWithoutAResultIsForgottenAtTheEndOfTheTurn()
    {
        var connection = Ready();
        connection.Prompt("Hello");
        claude.Says(Use("1", "Edit", Replace("a.cs", "a", "b")), FakeClaude.Completed, Result("1"));
        connection.Prompt("Again");
        claude.Says(Result("1"));
        Assert.Empty(claude.Changes);
    }

    [Fact]
    public void TheWaitingEditsAreLimited()
    {
        Ready().Prompt("Hello");
        for (int number = 0; number <= ClaudeEdits.MaxWaiting; number++)
            claude.Says(Use($"{number}", "Write", new { file_path = $"{number}", content = "a" }));
        claude.Says(Result("0"), Result("1"));
        Assert.Equal("1", Assert.Single(claude.Changes).Path);

        string content = string.Concat(Enumerable.Repeat("0123456789\n", ClaudeEdits.MaxDiffChars / 8));
        claude.Says(Use("long", "Write", new { file_path = "long", content }), Result("long"));
        Assert.Equal(ClaudeEdits.MaxDiffChars, claude.Changes[^1].Diff.Length);

        // Even one huge line reaches the Host long enough to be marked as cut.
        claude.Says(Use("line", "Write", new { file_path = "line", content = new string('x', 600_000) }),
            Result("line"));
        var changes = new AgentChanges();
        changes.Add(claude.Changes[^1]);
        Assert.True(changes.Find(1)!.Truncated);
    }

    [Fact]
    public void ASessionRunsATurnThroughTheHub()
    {
        var log = new List<string>();
        using var hub = new AgentHub([FakeClaude.Definition()], [new ClaudeCodeAdapter(claude.Start)], log.Add,
            _ => true);
        var project = new Workspace("ShieldBreaker", FakeClaude.Folder);
        Assert.Equal(AgentStart.Started, hub.Start(FakeClaude.Definition(), project, null, out var session));
        Assert.Equal(AgentPrompt.Accepted, session!.Prompt("Hello"));
        claude.Says(FakeClaude.Opened, Ask("a", "Bash", """{"command":"git push"}"""),
            Use("e", "Edit", Replace("a.cs", "secret", "value")), Result("e"),
            Assistant("""{"type":"text","text":"Declined."}"""), FakeClaude.Completed);

        Assert.Equal((AgentState.Idle, AgentTurn.Completed), (session.Snapshot.State, session.Snapshot.LastTurn));
        Assert.Equal(claude.Commands[0].Arguments[^1], session.SavedId);
        Assert.Equal([AgentEventKind.Prompt, AgentEventKind.Notice, AgentEventKind.Activity, AgentEventKind.Message],
            session.Read(0, 10).Events.Select(item => item.Kind));
        Assert.Equal("a.cs", Assert.Single(session.Changes.List().NewestFirst).Path);
        Assert.DoesNotContain("secret", string.Concat(log));
        Assert.Contains(Response("a", """{"behavior":"deny","message":"Declined by the user."}"""), claude.Sent);
        Assert.DoesNotContain("git push", string.Concat(log));
    }

    [Fact]
    public async Task ARealProcessThatIsNotClaudeCodeEndsTheSession()
    {
        // ping.exe refuses these arguments and exits, so the whole path runs without Claude Code.
        var ended = new TaskCompletionSource();
        var sink = new FakeClaude();
        var adapter = new ClaudeCodeAdapter((command, onMessage, onExit) => AgentProcess.Start(
            command with { Program = Path.Combine(Environment.SystemDirectory, "ping.exe") }, onMessage,
            code =>
            {
                onExit(code);
                ended.TrySetResult();
            }));
        using var connection = adapter.Open(FakeClaude.Definition(), Path.GetTempPath(), null, sink);
        await ended.Task.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.StartsWith("exited Claude Code could not open the conversation.", Assert.Single(sink.Calls));
    }
}
