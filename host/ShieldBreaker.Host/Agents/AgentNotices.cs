using System.Security.Cryptography;

namespace ShieldBreaker.Host;

/// <summary>Ended means that the program ended without being asked to. Waiting means that it needs an approval.</summary>
internal enum AgentNoticeKind { Completed, Failed, Ended, Waiting }

/// <summary>Something a session did that the user may want to know. It holds no text of the agent.</summary>
internal sealed record AgentNotice(AgentNoticeKind Kind, string Agent, string Workspace, long Session);

/// <summary>
/// Notices that follow a position. First is the position of the first one. Skipped means that older notices are
/// gone before it.
/// </summary>
internal sealed record AgentNoticePart(long First, IReadOnlyList<AgentNotice> Notices, bool Skipped);

/// <summary>The latest notices of all sessions, in memory only. It takes no other lock.</summary>
internal sealed class AgentNotices
{
    internal const int MaxNotices = 32;

    private readonly Lock gate = new();
    private readonly Queue<AgentNotice> latest = new();
    private long total;

    /// <summary>Tells the positions of this Host run apart from those of an earlier one.</summary>
    internal string Instance { get; } = RandomNumberGenerator.GetHexString(8, lowercase: true);

    /// <summary>The position after the latest notice.</summary>
    internal long Position
    {
        get { lock (gate) return total; }
    }

    internal void Add(AgentNotice notice)
    {
        lock (gate)
        {
            latest.Enqueue(notice);
            total++;
            if (latest.Count > MaxNotices) latest.Dequeue();
        }
    }

    /// <summary>Without a position, or with one that never existed, the part starts at the oldest notice.</summary>
    internal AgentNoticePart Read(long? position)
    {
        lock (gate)
        {
            long oldest = total - latest.Count;
            bool known = position >= 0 && position <= total;
            long first = known ? Math.Max(position!.Value, oldest) : oldest;
            return new(first, [.. latest.Skip((int)(first - oldest))], first > (known ? position!.Value : 0));
        }
    }
}
