namespace ShieldBreaker.Host.Tests;

/// <summary>Adapter without a process. Tests read its calls and drive its sink.</summary>
internal sealed class FakeAgent(AgentKind kind = AgentKind.Codex) : IAgentAdapter
{
    internal sealed class Connection(IAgentSink sink, string folder, string? savedId) : IAgentConnection
    {
        internal IAgentSink Sink => sink;
        internal string Folder => folder;
        internal string? SavedId => savedId;
        internal List<string> Calls { get; } = [];
        public void Prompt(string text) => Calls.Add($"prompt {text}");
        public void Interrupt() => Calls.Add("interrupt");
        public void Answer(string approvalId, bool allow) => Calls.Add($"answer {approvalId} {(allow ? "allow" : "decline")}");
        public void Dispose() => Calls.Add("dispose");
    }

    internal static readonly AgentDefinition Definition = new("Codex", AgentKind.Codex, @"C:\Tools\codex.exe", AgentAccess.Read);

    internal List<Connection> Opened { get; } = [];
    internal List<SavedAgentSession> Saved { get; } = [];
    internal Exception? Failure { get; set; }

    public AgentKind Kind => kind;

    public IAgentConnection Open(AgentDefinition agent, string folder, string? savedId, IAgentSink sink)
    {
        if (Failure is not null) throw Failure;
        var connection = new Connection(sink, folder, savedId);
        Opened.Add(connection);
        return connection;
    }

    public Task<IReadOnlyList<SavedAgentSession>> ListSaved(AgentDefinition agent, string folder, CancellationToken stop) =>
        Failure is null ? Task.FromResult<IReadOnlyList<SavedAgentSession>>([.. Saved])
            : Task.FromException<IReadOnlyList<SavedAgentSession>>(Failure);
}
