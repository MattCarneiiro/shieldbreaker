namespace ShieldBreaker.Host;

internal enum AgentKind { Codex, ClaudeCode }

/// <summary>What an agent may do without an approval. Read asks before every change. Write may edit project files.</summary>
internal enum AgentAccess { Read, Write }

/// <summary>An agent program that the PC owner configured. The tablet only knows its name and kind.</summary>
internal sealed record AgentDefinition(string Name, AgentKind Kind, string Program, AgentAccess Access);

/// <summary>Waiting means that the agent asked for an approval. Ended means that its process is gone.</summary>
internal enum AgentState { Starting, Idle, Working, Waiting, Ended }

/// <summary>How the latest turn ended. A turn is everything that follows one prompt.</summary>
internal enum AgentTurn { Completed, Interrupted, Failed }

/// <summary>
/// Prompt is what the user sent, Message what the agent answered, Activity a command, an edit or another tool,
/// Notice something from the Host and Error a failure in words.
/// </summary>
internal enum AgentEventKind { Prompt, Message, Activity, Notice, Error }

internal sealed record AgentEvent(AgentEventKind Kind, string Text);

internal enum AgentChangeKind { Added, Modified, Deleted }

/// <summary>
/// One file that the agent changed. The path is relative to the project, and a renamed file has "old → new". The
/// diff marks lines with +, - or a space and the start of a part with @@.
/// </summary>
internal sealed record AgentChange(string Path, AgentChangeKind Kind, string Diff);

/// <summary>Something the agent may only do after an answer. The ID belongs to the adapter.</summary>
internal sealed record AgentApproval(string Id, string Title, string Detail);

/// <summary>A conversation that the agent can continue. The ID belongs to the agent.</summary>
internal sealed record SavedAgentSession(string Id, string Title, DateTimeOffset Updated);

/// <summary>
/// Translates one agent program. An adapter has no state of its own and holds no session limits, grants or tablet
/// messages. Those belong to the Host.
/// </summary>
internal interface IAgentAdapter
{
    AgentKind Kind { get; }

    /// <summary>
    /// Starts the program in the folder and returns without waiting for it. A saved ID continues that conversation.
    /// Throws IOException, Win32Exception, InvalidOperationException or UnauthorizedAccessException when it can't start.
    /// </summary>
    IAgentConnection Open(AgentDefinition agent, string folder, string? savedId, IAgentSink sink);

    /// <summary>Lists conversations of this folder, newest first. It may take several seconds.</summary>
    Task<IReadOnlyList<SavedAgentSession>> ListSaved(AgentDefinition agent, string folder, CancellationToken stop) =>
        Task.FromResult<IReadOnlyList<SavedAgentSession>>([]);
}

/// <summary>
/// One running agent process. Every call returns at once and may come from any thread. An adapter must not hold a
/// lock while it calls the sink.
/// </summary>
internal interface IAgentConnection : IDisposable
{
    /// <summary>Starts a turn. The adapter keeps the text until the program is ready.</summary>
    void Prompt(string text);

    /// <summary>Asks the agent to end the current turn. The sink still receives TurnEnded.</summary>
    void Interrupt();

    void Answer(string approvalId, bool allow);
}

/// <summary>Receives what an agent does. Calls may come from any thread, in order.</summary>
internal interface IAgentSink
{
    /// <summary>The program accepted the conversation. The ID can continue it later.</summary>
    void Ready(string savedId);

    void Event(AgentEventKind kind, string text);

    /// <summary>A file changed. Called only after the change was applied.</summary>
    void Changed(AgentChange change);

    void TurnEnded(AgentTurn result, string? error = null);

    /// <summary>The connection receives exactly one Answer, unless ApprovalClosed comes first.</summary>
    void RequestApproval(AgentApproval approval);

    /// <summary>The agent no longer waits for this approval.</summary>
    void ApprovalClosed(string approvalId);

    /// <summary>The process is gone. No other call follows.</summary>
    void Exited(string? error);
}
