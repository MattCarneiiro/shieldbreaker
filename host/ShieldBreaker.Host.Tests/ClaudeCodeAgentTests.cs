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
        Assert.Equal(["approval a | Bash: git push | git push"], claude.Calls);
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
        Assert.Equal([@"approval a | Write: a.txt | a.txt"], claude.Calls);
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
            $"approval a | {("Bash: " + command)[..80]}… | {command}",
            "approval b | Bash: git add .… | git add .\ngit commit",
            "approval c | WebFetch: https://example.com | https://example.com",
            """approval d | mcp__files__remove | {"id":7}""",
            "approval e | Grep: src | src"
        ], claude.Calls);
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
            Assistant("""{"type":"text","text":"Declined."}"""), FakeClaude.Completed);

        Assert.Equal((AgentState.Idle, AgentTurn.Completed), (session.Snapshot.State, session.Snapshot.LastTurn));
        Assert.Equal(claude.Commands[0].Arguments[^1], session.SavedId);
        Assert.Equal([AgentEventKind.Prompt, AgentEventKind.Notice, AgentEventKind.Message],
            session.Read(0, 10).Events.Select(item => item.Kind));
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
