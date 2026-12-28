using System.Text.Json;

namespace ShieldBreaker.Host.Tests;

/// <summary>
/// Both ends of a Claude Code connection. Tests say what the program writes and read what the adapter sends and
/// tells its sink.
/// </summary>
internal sealed class FakeClaude : IAgentTransport, IAgentSink
{
    internal const string Opened =
        """{"type":"control_response","response":{"subtype":"success","request_id":"init","response":{}}}""";
    internal const string Completed = """{"type":"result","subtype":"success","is_error":false,"result":"Done."}""";
    internal const string Folder = @"C:\Work\Shield";

    private Action<JsonElement> output = _ => { };
    private Action<int?> end = _ => { };

    internal static AgentDefinition Definition(AgentAccess access = AgentAccess.Read) =>
        new("Claude", AgentKind.ClaudeCode, @"C:\Tools\claude.exe", access);

    internal List<AgentCommand> Commands { get; } = [];
    internal List<string> Sent { get; } = [];
    internal List<string> Calls { get; } = [];
    internal List<AgentChange> Changes { get; } = [];
    internal List<AgentApproval> Approvals { get; } = [];
    internal Action<AgentApproval>? OnApproval { get; set; }
    internal bool Disposed { get; private set; }

    internal IAgentTransport Start(AgentCommand command, Action<JsonElement> onMessage, Action<int?> onExit)
    {
        Commands.Add(command);
        output = onMessage;
        end = onExit;
        return this;
    }

    internal void Says(params string[] messages)
    {
        foreach (string message in messages)
        {
            using var document = JsonDocument.Parse(message);
            output(document.RootElement.Clone());
        }
    }

    internal void Ends(int? exitCode) => end(exitCode);

    public void Send(object message) => Sent.Add(JsonSerializer.Serialize(message));

    public void Dispose() => Disposed = true;

    public void Ready(string savedId) => Calls.Add($"ready {savedId}");

    public void Event(AgentEventKind kind, string text) => Calls.Add($"{kind}: {text}");

    public void Changed(AgentChange change) => Changes.Add(change);

    public void TurnEnded(AgentTurn result, string? error = null) =>
        Calls.Add(error is null ? $"turn {result}" : $"turn {result}: {error}");

    public void RequestApproval(AgentApproval approval)
    {
        Approvals.Add(approval);
        Calls.Add($"approval {approval.Id} | {approval.Title}");
        OnApproval?.Invoke(approval);
    }

    public void ApprovalClosed(string approvalId) => Calls.Add($"closed {approvalId}");

    public void Exited(string? error) => Calls.Add($"exited {error}");
}
