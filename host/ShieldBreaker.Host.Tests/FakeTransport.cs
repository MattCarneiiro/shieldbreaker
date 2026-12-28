using System.Text.Json;
using System.Text.Json.Nodes;

namespace ShieldBreaker.Host.Tests;

/// <summary>Transport without a process. Tests read what was sent and play the answers of the agent program.</summary>
internal sealed class FakeTransport : IAgentTransport
{
    private Action<JsonElement> onMessage = _ => { };
    private Action<int?> onExit = _ => { };
    private int read;

    internal AgentCommand? Command { get; private set; }
    internal List<JsonNode> Sent { get; } = [];
    internal bool Disposed { get; private set; }
    internal Exception? Failure { get; set; }

    /// <summary>Runs after each message, so that a test can answer like a program.</summary>
    internal Action<JsonNode>? Script { get; set; }

    internal IAgentTransport Start(AgentCommand command, Action<JsonElement> message, Action<int?> exit)
    {
        if (Failure is not null) throw Failure;
        Command = command;
        onMessage = message;
        onExit = exit;
        return this;
    }

    public void Send(object message)
    {
        if (Disposed) return;
        var sent = JsonNode.Parse(JsonSerializer.Serialize(message))!;
        lock (Sent) Sent.Add(sent);
        Script?.Invoke(sent);
    }

    /// <summary>The messages that were sent since the last call, one per line.</summary>
    internal string[] Take()
    {
        lock (Sent)
        {
            var next = Sent.Skip(read).Select(message => message.ToJsonString()).ToArray();
            read = Sent.Count;
            return next;
        }
    }

    internal void Receive(string json)
    {
        using var document = JsonDocument.Parse(json);
        onMessage(document.RootElement.Clone());
    }

    internal void Exit(int? code = 0) => onExit(code);

    public void Dispose() => Disposed = true;
}
