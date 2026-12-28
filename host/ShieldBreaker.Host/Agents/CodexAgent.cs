using System.Text.Json;

namespace ShieldBreaker.Host;

/// <summary>
/// Runs Codex through <c>codex app-server</c> in the project folder. The program uses its own sign-in and settings.
/// The Host sends the sandbox of the configured access and never turns approvals off.
/// </summary>
internal sealed class CodexAdapter(AgentTransportFactory start) : IAgentAdapter
{
    public AgentKind Kind => AgentKind.Codex;

    public IAgentConnection Open(AgentDefinition agent, string folder, string? savedId, IAgentSink sink)
    {
        var connection = new CodexConnection(folder, savedId, agent.Access, sink);
        connection.Connect(start, CodexWire.Command(agent, folder));
        return connection;
    }

    /// <summary>Asks a short-lived app server for the conversations of the folder. The caller limits the time.</summary>
    public async Task<IReadOnlyList<SavedAgentSession>> ListSaved(AgentDefinition agent, string folder,
        CancellationToken stop)
    {
        var list = new CodexList(folder);
        using var transport = list.Connect(start, CodexWire.Command(agent, folder));
        return await list.Result.WaitAsync(stop).ConfigureAwait(false);
    }
}

/// <summary>
/// The messages of the app server: one JSON object per line, like JSON-RPC without the version field. Reading never
/// throws, because an agent update can change a message.
/// </summary>
internal static class CodexWire
{
    internal const long InitializeRequest = 1;

    internal static AgentCommand Command(AgentDefinition agent, string folder) =>
        new(agent.Program, ["app-server"], folder);

    internal static object Initialize() => new
    {
        id = InitializeRequest,
        method = "initialize",
        @params = new
        {
            clientInfo = new
            {
                name = "shieldbreaker_host",
                title = "ShieldBreaker",
                version = typeof(CodexWire).Assembly.GetName().Version?.ToString(3) ?? "0.0.0"
            },
            // Codex accepts the request that ends the commands of an interrupted turn only with this capability.
            capabilities = new { experimentalApi = true }
        }
    };

    internal static object Initialized() => new { method = "initialized" };

    internal static object NotSupported(JsonElement id) =>
        new { id, error = new { code = -32601, message = "Not supported" } };

    internal static JsonElement? Field(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : null;

    /// <summary>The text at a path of property names, or null when it is missing or empty.</summary>
    internal static string? Text(JsonElement element, params string[] path)
    {
        foreach (string name in path)
        {
            if (Field(element, name) is not { } next) return null;
            element = next;
        }
        return element.ValueKind == JsonValueKind.String && element.GetString() is { Length: > 0 } text ? text : null;
    }

    internal static long? Number(JsonElement element, string name) =>
        Field(element, name) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt64(out long number)
            ? number : null;

    /// <summary>The message of an error answer, or null when the answer is not an error.</summary>
    internal static string? Error(JsonElement message) =>
        Field(message, "error") is { ValueKind: not JsonValueKind.Null } error
            ? Text(error, "message") ?? "Codex returned an error." : null;
}

/// <summary>
/// One Codex process with one conversation. A lock guards the state, and the sink is called after it is released.
/// Only the answers of the program lead to sink calls, so they keep their order.
/// </summary>
internal sealed class CodexConnection(string folder, string? savedId, AgentAccess access, IAgentSink sink)
    : IAgentConnection
{
    private const long ConversationRequest = 2;
    private const int TitleChars = 80;
    private const int CommandChars = 1000;

    private readonly Lock gate = new();
    // The program's own request ID of each approval that waits for an answer.
    private readonly Dictionary<string, JsonElement> approvals = new(StringComparer.Ordinal);
    private readonly HashSet<string> endedTurns = new(StringComparer.Ordinal);
    private readonly HashSet<string> shownItems = new(StringComparer.Ordinal);
    // What each file change of the turn would write, or null when it can't be shown.
    private readonly Dictionary<string, string?> changedFiles = new(StringComparer.Ordinal);
    // The item of each waiting file approval.
    private readonly Dictionary<string, string> fileApprovals = new(StringComparer.Ordinal);
    private IAgentTransport? transport;
    private bool initialized;
    private bool closed;
    private string? thread;
    private long requests = ConversationRequest;
    private long approvalCount;

    // The current turn.
    private bool inTurn;
    private string? prompt;
    private long? turnRequest;
    private string? turn;
    private bool interruptWanted;
    private bool retryShown;
    private string? turnError;

    internal void Connect(AgentTransportFactory start, AgentCommand command)
    {
        lock (gate)
        {
            transport = start(command, Receive, Exit);
            Send(CodexWire.Initialize());
        }
    }

    public void Prompt(string text)
    {
        lock (gate)
        {
            if (closed) return;
            inTurn = true;
            prompt = text;
            turn = null;
            turnRequest = null;
            turnError = null;
            interruptWanted = false;
            retryShown = false;
            shownItems.Clear();
            changedFiles.Clear();
            fileApprovals.Clear();
            if (thread is not null) StartTurn();
        }
    }

    public void Interrupt()
    {
        lock (gate)
        {
            if (closed || !inTurn) return;
            if (turn is null) interruptWanted = true;
            else SendInterrupt();
        }
    }

    public void Answer(string approvalId, bool allow)
    {
        lock (gate)
            if (!closed && approvals.Remove(approvalId, out var id)) Decide(id, allow);
    }

    public void Dispose()
    {
        IAgentTransport? target;
        lock (gate)
        {
            closed = true;
            approvals.Clear();
            target = transport;
            transport = null;
        }
        target?.Dispose();
    }

    private void Receive(JsonElement message)
    {
        var calls = new List<Action>();
        lock (gate)
        {
            if (closed) return;
            var parameters = CodexWire.Field(message, "params") ?? default;
            if (CodexWire.Text(message, "method") is not { } method) Response(message, calls);
            else if (CodexWire.Field(message, "id") is { } id) Request(method, id, parameters, calls);
            else Notification(method, parameters, calls);
        }
        foreach (var call in calls) call();
    }

    private void Exit(int? exitCode)
    {
        string? error;
        lock (gate)
        {
            if (closed) return;
            closed = true;
            approvals.Clear();
            error = turnError ?? (exitCode is null or 0 ? null : $"Codex ended with exit code {exitCode}.");
        }
        sink.Exited(error);
    }

    /// <summary>The answer to one of the Host's requests.</summary>
    private void Response(JsonElement message, List<Action> calls)
    {
        if (CodexWire.Number(message, "id") is not { } request) return;
        var result = CodexWire.Field(message, "result") ?? default;
        string? error = CodexWire.Error(message);
        if (request == CodexWire.InitializeRequest && !initialized)
        {
            if (error is not null) Fail(error, calls);
            else OpenConversation();
        }
        else if (request == ConversationRequest && initialized && thread is null)
        {
            if (error is not null) Fail(error, calls);
            else if (CodexWire.Text(result, "thread", "id") is not { } opened)
                Fail("Codex didn't open the conversation.", calls);
            else
            {
                thread = opened;
                if (inTurn) StartTurn();
                calls.Add(() => sink.Ready(opened));
            }
        }
        else if (inTurn && request == turnRequest)
        {
            if (error is not null) EndTurn(AgentTurn.Failed, error, calls);
            else if (CodexWire.Text(result, "turn", "id") is { } started) SetTurn(started);
        }
        // Answers to interruptions need no work. The end of the turn follows as a notification.
    }

    /// <summary>A request of the program. Every one gets an answer, or it would wait forever.</summary>
    private void Request(string method, JsonElement id, JsonElement parameters, List<Action> calls)
    {
        bool command = method == "item/commandExecution/requestApproval";
        if (!command && method != "item/fileChange/requestApproval")
        {
            Send(CodexWire.NotSupported(id));
            return;
        }
        // Only this conversation may ask the user. Subagents are refused.
        if (thread is null || IsForeign(parameters))
        {
            Decide(id, allow: false);
            return;
        }
        if (approvals.Values.Any(waiting => JsonElement.DeepEquals(waiting, id))) return;
        string key = $"codex-{++approvalCount}";
        string? item = command ? null : CodexWire.Text(parameters, "itemId");
        var (detail, refusal) = command ? CodexApproval.Command(parameters, folder)
            : CodexApproval.Files(parameters, item is null ? null : changedFiles.GetValueOrDefault(item));
        string title = command ? CommandTitle(parameters) : "Change files";
        if (refusal is not null)
        {
            Decide(id, allow: false);
            calls.Add(() => sink.Event(AgentEventKind.Notice,
                $"Declined: {AgentApprovalText.Title(title)}. {refusal}"));
            return;
        }
        approvals.Add(key, id.Clone());
        if (item is not null) fileApprovals.Add(key, item);
        var approval = new AgentApproval(key, title, detail);
        calls.Add(() => sink.RequestApproval(approval));
    }

    /// <summary>Keeps what an item would change. A request for an earlier form of it is declined.</summary>
    private void KeepChange(string item, JsonElement changes, List<Action> calls)
    {
        string? shown = CodexApproval.Changes(changes, folder);
        if (changedFiles.TryGetValue(item, out var known) && known == shown) return;
        changedFiles[item] = shown;
        foreach (string key in fileApprovals.Where(entry => entry.Value == item).Select(entry => entry.Key).ToArray())
        {
            fileApprovals.Remove(key);
            if (!approvals.Remove(key, out var id)) continue;
            Decide(id, allow: false);
            calls.Add(() => sink.ApprovalClosed(key));
            calls.Add(() => sink.Event(AgentEventKind.Notice,
                "Declined: Change files. The change was rewritten after the request."));
        }
    }

    private void Notification(string method, JsonElement parameters, List<Action> calls)
    {
        if (thread is null || IsForeign(parameters)) return;
        var item = CodexWire.Field(parameters, "item") ?? default;
        switch (method)
        {
            case "turn/started" when inTurn && CodexWire.Text(parameters, "turn", "id") is { } started:
                SetTurn(started);
                break;
            case "item/started" when CodexWire.Text(item, "type") == "fileChange" &&
                CodexWire.Text(item, "id") is { } changing:
                KeepChange(changing, CodexWire.Field(item, "changes") ?? default, calls);
                break;
            case "item/fileChange/patchUpdated" when CodexWire.Text(parameters, "itemId") is { } patched:
                KeepChange(patched, CodexWire.Field(parameters, "changes") ?? default, calls);
                break;
            case "item/completed":
                Completed(item, calls);
                break;
            case "error":
                Failure(parameters, calls);
                break;
            case "turn/completed":
                TurnCompleted(parameters, calls);
                break;
            case "serverRequest/resolved" when CodexWire.Field(parameters, "requestId") is { } resolved:
                if (approvals.FirstOrDefault(entry => JsonElement.DeepEquals(entry.Value, resolved)).Key is { } key)
                {
                    approvals.Remove(key);
                    calls.Add(() => sink.ApprovalClosed(key));
                }
                break;
        }
    }

    private bool IsForeign(JsonElement parameters) =>
        CodexWire.Text(parameters, "threadId") is { } other && other != thread;

    private void OpenConversation()
    {
        initialized = true;
        Send(CodexWire.Initialized());
        string sandbox = access == AgentAccess.Write ? "workspace-write" : "read-only";
        const string approvalPolicy = "on-request";
        Send(savedId is null
            ? new { id = ConversationRequest, method = "thread/start", @params = (object)new { cwd = folder, sandbox, approvalPolicy } }
            : new
            {
                id = ConversationRequest,
                method = "thread/resume",
                @params = (object)new { threadId = savedId, excludeTurns = true, cwd = folder, sandbox, approvalPolicy }
            });
    }

    private void StartTurn()
    {
        turnRequest = ++requests;
        Send(new
        {
            id = requests,
            method = "turn/start",
            @params = new { threadId = thread, input = new[] { new { type = "text", text = prompt } } }
        });
        prompt = null;
    }

    /// <summary>The turn has an ID, from the answer or from the notification, whichever came first.</summary>
    private void SetTurn(string id)
    {
        if (turn is not null || endedTurns.Contains(id)) return;
        turn = id;
        if (!interruptWanted) return;
        interruptWanted = false;
        SendInterrupt();
    }

    private void SendInterrupt() =>
        Send(new { id = ++requests, method = "turn/interrupt", @params = new { threadId = thread, turnId = turn } });

    private void TurnCompleted(JsonElement parameters, List<Action> calls)
    {
        if (!inTurn) return;
        string? id = CodexWire.Text(parameters, "turn", "id");
        // A repeated end of an earlier turn must not end this one.
        if (id is not null && (endedTurns.Contains(id) || turn is not null && id != turn)) return;
        turn ??= id;
        var result = CodexWire.Text(parameters, "turn", "status") switch
        {
            "completed" => AgentTurn.Completed,
            "interrupted" => AgentTurn.Interrupted,
            _ => AgentTurn.Failed
        };
        string? error = result == AgentTurn.Failed
            ? CodexWire.Text(parameters, "turn", "error", "message") ?? turnError : null;
        // An interruption alone leaves a running command of the turn alive.
        if (result == AgentTurn.Interrupted)
            Send(new { id = ++requests, method = "thread/backgroundTerminals/clean", @params = new { threadId = thread } });
        EndTurn(result, error, calls);
    }

    private void EndTurn(AgentTurn result, string? error, List<Action> calls)
    {
        if (turn is not null) endedTurns.Add(turn);
        inTurn = false;
        prompt = null;
        turn = null;
        turnRequest = null;
        turnError = null;
        interruptWanted = false;
        foreach (string key in approvals.Keys) calls.Add(() => sink.ApprovalClosed(key));
        approvals.Clear();
        calls.Add(() => sink.TurnEnded(result, error));
    }

    private void Failure(JsonElement parameters, List<Action> calls)
    {
        if (CodexWire.Text(parameters, "error", "message") is not { } message) return;
        if (CodexWire.Field(parameters, "willRetry") is { ValueKind: JsonValueKind.True })
        {
            if (!inTurn || retryShown) return;
            retryShown = true;
            calls.Add(() => sink.Event(AgentEventKind.Notice, $"Codex is trying again: {message}"));
        }
        // The end of the turn normally repeats this message, so it is shown there.
        else if (inTurn) turnError = message;
        else calls.Add(() => sink.Event(AgentEventKind.Error, message));
    }

    private void Completed(JsonElement item, List<Action> calls)
    {
        (AgentEventKind Kind, string? Text) shown = CodexWire.Text(item, "type") switch
        {
            "agentMessage" or "plan" => (AgentEventKind.Message, CodexWire.Text(item, "text")),
            "commandExecution" => (AgentEventKind.Activity, DescribeCommand(item)),
            "fileChange" => (AgentEventKind.Activity, DescribeChange(item)),
            "mcpToolCall" => (AgentEventKind.Activity, DescribeTool(item)),
            "webSearch" => (AgentEventKind.Activity,
                CodexWire.Text(item, "query") is { } query ? $"Searched the web: {Shorten(query, CommandChars)}" : null),
            _ => (AgentEventKind.Activity, null)
        };
        if (shown.Text is not { } text) return;
        if (CodexWire.Text(item, "id") is { } id && !shownItems.Add(id)) return;
        calls.Add(() => sink.Event(shown.Kind, text));
        if (CodexWire.Text(item, "type") != "fileChange" || CodexWire.Text(item, "status") != "completed") return;
        foreach (var change in AppliedChanges(item)) calls.Add(() => sink.Changed(change));
    }

    private static string? DescribeCommand(JsonElement item)
    {
        if (ShownCommand(item) is not { } command) return null;
        string line = Shorten(command, CommandChars);
        long? exit = CodexWire.Number(item, "exitCode");
        string? status = CodexWire.Text(item, "status");
        if (status == "declined") return $"Declined: {line}";
        if (status != "failed" && exit is null or 0) return $"Ran: {line}";
        return exit is null ? $"Failed: {line}" : $"Failed (exit {exit}): {line}";
    }

    /// <summary>
    /// The command without the shell that runs it, when Codex names one. Otherwise the whole command line.
    /// </summary>
    private static string? ShownCommand(JsonElement source) =>
        CodexWire.Field(source, "commandActions") is { ValueKind: JsonValueKind.Array } actions &&
        actions.GetArrayLength() == 1 && CodexWire.Text(actions[0], "command") is { } inner
            ? inner : CodexWire.Text(source, "command");

    private string? DescribeChange(JsonElement item)
    {
        string files = Files(item);
        if (files.Length == 0) return null;
        return CodexWire.Text(item, "status") switch
        {
            "declined" => $"Declined changes: {files}",
            "failed" => $"Failed to change: {files}",
            _ => $"Changed: {files}"
        };
    }

    private static string? DescribeTool(JsonElement item)
    {
        if (CodexWire.Text(item, "server") is not { } server || CodexWire.Text(item, "tool") is not { } tool) return null;
        return CodexWire.Text(item, "status") == "failed" ? $"Tool failed: {server}/{tool}" : $"Used tool: {server}/{tool}";
    }

    /// <summary>The paths of a file change, relative to the project.</summary>
    private string Files(JsonElement item)
    {
        if (CodexWire.Field(item, "changes") is not { ValueKind: JsonValueKind.Array } changes) return "";
        return string.Join(", ", changes.EnumerateArray()
            .Select(change => CodexWire.Text(change, "path"))
            .OfType<string>()
            .Select(Relative)
            .Distinct(StringComparer.Ordinal));
    }

    private string Relative(string path) =>
        Path.IsPathFullyQualified(path) ? Path.GetRelativePath(folder, path) : path;

    private IEnumerable<AgentChange> AppliedChanges(JsonElement item)
    {
        if (CodexWire.Field(item, "changes") is not { ValueKind: JsonValueKind.Array } changes) yield break;
        foreach (var change in changes.EnumerateArray())
        {
            if (CodexWire.Text(change, "path") is not { } path) continue;
            var kind = CodexWire.Field(change, "kind") ?? default;
            var what = CodexWire.Text(kind, "type") switch
            {
                "add" => AgentChangeKind.Added,
                "delete" => AgentChangeKind.Deleted,
                _ => AgentChangeKind.Modified
            };
            string? movedTo = CodexWire.Text(kind, "move_path");
            string diff = AgentDiff.FromCodex(what, CodexWire.Text(change, "diff") ?? "", movedTo);
            yield return new(movedTo is null ? Relative(path) : $"{Relative(path)} → {Relative(movedTo)}", what, diff);
        }
    }

    /// <summary>A short line for the event list. The detail always holds the whole command line.</summary>
    private static string CommandTitle(JsonElement parameters)
    {
        if (ShownCommand(parameters) is not { } shown) return "Run a command";
        // Only plain spaces and line ends are joined. Other blank characters stay visible as escapes.
        string line = string.Join(' ', AgentApprovalText.Escape(shown)
            .Split([' ', '\t', '\n'], StringSplitOptions.RemoveEmptyEntries));
        return $"Run {Shorten(line, TitleChars)}";
    }

    private static string Shorten(string text, int limit)
    {
        if (text.Length <= limit) return text;
        int length = char.IsHighSurrogate(text[limit - 1]) ? limit - 1 : limit;
        return text[..length] + "…";
    }

    /// <summary>The conversation can't open. Nothing else can work on this connection.</summary>
    private void Fail(string error, List<Action> calls)
    {
        closed = true;
        calls.Add(() => sink.Exited(error));
        calls.Add(Dispose);
    }

    private void Decide(JsonElement id, bool allow) =>
        Send(new { id, result = new { decision = allow ? "accept" : "decline" } });

    private void Send(object message) => transport?.Send(message);
}

/// <summary>One request for the saved conversations of a folder, on a connection of its own.</summary>
internal sealed class CodexList(string folder)
{
    private const long ListRequest = 2;
    private const int MaxSessions = 10;
    // The last second that a date can hold.
    private const long MaxUnixSeconds = 253402300799;

    private readonly Lock gate = new();
    private readonly TaskCompletionSource<IReadOnlyList<SavedAgentSession>> result =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private IAgentTransport? transport;
    private bool initialized;

    internal Task<IReadOnlyList<SavedAgentSession>> Result => result.Task;

    internal IAgentTransport Connect(AgentTransportFactory start, AgentCommand command)
    {
        lock (gate)
        {
            transport = start(command, Receive, _ => Fail("Codex ended before it answered."));
            transport.Send(CodexWire.Initialize());
            return transport;
        }
    }

    private void Receive(JsonElement message)
    {
        lock (gate)
        {
            if (CodexWire.Field(message, "method") is not null)
            {
                if (CodexWire.Field(message, "id") is { } id) transport?.Send(CodexWire.NotSupported(id));
                return;
            }
            long? request = CodexWire.Number(message, "id");
            if (request == CodexWire.InitializeRequest && !initialized)
            {
                initialized = true;
                if (CodexWire.Error(message) is { } error) Fail(error);
                else
                {
                    transport?.Send(CodexWire.Initialized());
                    transport?.Send(new
                    {
                        id = ListRequest,
                        method = "thread/list",
                        @params = new
                        {
                            cwd = folder,
                            limit = MaxSessions,
                            sortKey = "updated_at",
                            sourceKinds = new[] { "cli", "vscode", "exec", "appServer" }
                        }
                    });
                }
            }
            else if (request == ListRequest && initialized)
            {
                if (CodexWire.Error(message) is { } error) Fail(error);
                else if (CodexWire.Field(message, "result") is { } answer &&
                    CodexWire.Field(answer, "data") is { ValueKind: JsonValueKind.Array } data)
                    result.TrySetResult(Read(data));
                else Fail("Codex sent no list.");
            }
        }
    }

    private static SavedAgentSession[] Read(JsonElement data) =>
    [
        .. data.EnumerateArray()
            .Select(entry => CodexWire.Text(entry, "id") is not { } id ? null : new SavedAgentSession(id,
                CodexWire.Text(entry, "name") ?? CodexWire.Text(entry, "preview") ?? "",
                DateTimeOffset.FromUnixTimeSeconds(
                    Math.Clamp(CodexWire.Number(entry, "updatedAt") ?? 0, 0, MaxUnixSeconds))))
            .OfType<SavedAgentSession>()
            .Take(MaxSessions)
    ];

    private void Fail(string error) => result.TrySetException(new IOException(error));
}
