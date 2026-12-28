using System.Text.Json;

namespace ShieldBreaker.Host;

/// <summary>What the sessions of one Host share: whether the tablet may answer, and the numbers of the requests.</summary>
internal sealed class AgentApprovalDesk(Func<bool>? granted = null)
{
    private long numbers;

    /// <summary>Reads the grant. Never call it while holding the lock of a session or the hub.</summary>
    internal bool Granted => granted?.Invoke() == true;

    internal long Next() => Interlocked.Increment(ref numbers);
}

/// <summary>A request as the tablet may see it. Seconds is the time that is left to answer it.</summary>
internal sealed record WaitingApproval(long Number, string Title, string Detail, long Seconds);

/// <summary>
/// The requests of a session that wait for the tablet. Whoever takes a request out of the list, under the lock, is
/// the only one who may answer it, so each request gets one answer.
/// </summary>
internal sealed partial class AgentSession
{
    internal const int MaxApprovals = 8;
    // The longest detail as JSON. It leaves room in the reply frame for the rest of an agent_approval reply.
    internal const int MaxDetailBytes = 14 * 1024;

    internal static readonly TimeSpan ApprovalLimit = TimeSpan.FromMinutes(5);

    private const string Revoked = "The grant agent.approve was revoked.";
    private const string Expired = "No answer arrived in 5 minutes.";

    private sealed class Request(long number, string id, string title, string detail, long asked)
    {
        internal long Number => number;
        /// <summary>The adapter's ID. The tablet never sees it.</summary>
        internal string Id => id;
        internal string Title => title;
        internal string Detail => detail;
        internal long Asked => asked;
        internal ITimer? Timer { get; set; }
        /// <summary>The whole request was sent to the tablet, so it can be allowed.</summary>
        internal bool Shown { get; set; }
    }

    // Oldest first.
    private readonly List<Request> requests = [];

    public void RequestApproval(AgentApproval approval)
    {
        // The grant is read before the lock: DevRequests holds its own lock while it calls a session.
        bool granted = desk.Granted;
        string title = AgentApprovalText.Title(approval.Title);
        var (detail, refusal) = Showable(approval.Detail);
        List<Request> revoked = [];
        IAgentConnection? target = null;
        bool waits = false;
        lock (gate)
        {
            if (!granted) revoked = Withdraw(Revoked);
            // A repeated request is still the same one and gets one answer.
            else if (requests.Any(item => item.Id == approval.Id)) return;
            if (granted && InTurn && stopTimer is null && refusal is null && requests.Count < MaxApprovals)
            {
                var request = new Request(desk.Next(), approval.Id, title, detail, time.GetTimestamp());
                requests.Add(request);
                state = AgentState.Waiting;
                Add(AgentEventKind.Notice, $"Asked: {title}");
                request.Timer = time.CreateTimer(Expire, request, ApprovalLimit, Timeout.InfiniteTimeSpan);
                waits = true;
            }
            else
            {
                string reason = !granted ? ""
                    : !InTurn ? ". No turn is running."
                    : stopTimer is not null ? ". The turn is stopping."
                    : refusal is not null ? $". {refusal}"
                    : ". Too many requests are waiting.";
                if (state != AgentState.Ended) Add(AgentEventKind.Notice, $"Declined: {title}{reason}");
                target = connection;
            }
        }
        if (waits)
        {
            notify?.Invoke(AgentNoticeKind.Waiting);
            return;
        }
        Decline(target, revoked);
        target?.Answer(approval.Id, allow: false);
    }

    public void ApprovalClosed(string approvalId)
    {
        lock (gate)
            foreach (var request in Withdraw(null, item => item.Id == approvalId))
                if (state != AgentState.Ended) Add(AgentEventKind.Notice, $"No longer asked: {request.Title}");
    }

    /// <summary>Declines the requests that are too old, or all of them once the grant is gone.</summary>
    internal void CheckApprovals()
    {
        bool granted = desk.Granted;
        List<Request> declined;
        IAgentConnection? target;
        lock (gate)
        {
            declined = granted ? Withdraw(Expired, Overdue) : Withdraw(Revoked);
            target = connection;
        }
        Decline(target, declined);
    }

    /// <summary>The oldest request and how many wait. Sending it is what makes it possible to allow it.</summary>
    internal (WaitingApproval? Oldest, int Waiting) OldestApproval()
    {
        CheckApprovals();
        lock (gate)
        {
            if (requests.Count == 0) return (null, 0);
            var request = requests[0];
            request.Shown = true;
            long left = (long)Math.Max(0, (ApprovalLimit - time.GetElapsedTime(request.Asked)).TotalSeconds);
            return (new(request.Number, request.Title, request.Detail, left), requests.Count);
        }
    }

    /// <summary>
    /// Passes the answer for one request to the agent. False when it no longer waits, or for an allow of a request
    /// that was never sent to the tablet.
    /// </summary>
    internal bool AnswerApproval(long number, bool allow)
    {
        CheckApprovals();
        List<Request> taken;
        IAgentConnection? target;
        lock (gate)
        {
            taken = Withdraw(null, item => item.Number == number && (!allow || item.Shown));
            if (taken.Count == 0) return false;
            Add(AgentEventKind.Notice, $"{(allow ? "Allowed" : "Declined")}: {taken[0].Title}");
            target = connection;
        }
        target?.Answer(taken[0].Id, allow);
        return true;
    }

    private void Expire(object? waiting)
    {
        var request = (Request)waiting!;
        bool granted = desk.Granted;
        List<Request> declined;
        IAgentConnection? target;
        lock (gate)
        {
            // An answer or the end of the turn can come just before this call.
            if (!requests.Contains(request)) return;
            declined = granted ? Withdraw(Expired, item => item == request) : Withdraw(Revoked);
            target = connection;
        }
        Decline(target, declined);
    }

    private bool Overdue(Request request) => time.GetElapsedTime(request.Asked) >= ApprovalLimit;

    /// <summary>
    /// Takes requests out of the list and ends their timers. The caller holds the lock and must answer them after
    /// releasing it, unless the agent no longer waits.
    /// </summary>
    private List<Request> Withdraw(string? reason, Func<Request, bool>? which = null)
    {
        var taken = requests.Where(request => which?.Invoke(request) ?? true).ToList();
        foreach (var request in taken)
        {
            requests.Remove(request);
            request.Timer?.Dispose();
            if (reason is not null && state != AgentState.Ended)
                Add(AgentEventKind.Notice, $"Declined: {request.Title}. {reason}");
        }
        if (requests.Count == 0 && state == AgentState.Waiting) state = AgentState.Working;
        return taken;
    }

    private static void Decline(IAgentConnection? target, List<Request> declined)
    {
        foreach (var request in declined) target?.Answer(request.Id, allow: false);
    }

    /// <summary>The escaped detail, and why it can't be shown whole when that is so.</summary>
    private static (string Detail, string? Refusal) Showable(string detail)
    {
        const string TooLarge = "It is too large to show whole on the tablet.";
        if (string.IsNullOrWhiteSpace(detail)) return ("", "The request has no detail to show.");
        // Each character needs at least one byte, so longer text is not worth escaping.
        if (detail.Length > MaxDetailBytes) return ("", TooLarge);
        string shown = AgentApprovalText.Escape(detail);
        return JsonSerializer.SerializeToUtf8Bytes(shown, ProbeProtocol.DisplayReplyOptions).Length > MaxDetailBytes
            ? ("", TooLarge) : (shown, null);
    }
}
