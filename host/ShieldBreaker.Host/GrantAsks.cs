using System.Text.Json;
using System.Text.RegularExpressions;

namespace ShieldBreaker.Host;

/// <summary>A question that waits for the person at the PC. Each is a new object, so a click can't answer a later one.</summary>
internal sealed class GrantQuestion(string id, string description, long now)
{
    internal string Id { get; } = id;
    internal string Description { get; } = description;

    // Only GrantAsks reads and changes these, inside its lock.
    internal long Opened { get; } = now;
    internal long Seen { get; set; } = now;
    internal bool Granting { get; set; }
}

/// <summary>
/// The tablet asks the PC for a permission, one question at a time. The tablet only asks and reads the state. Only the
/// person at the PC grants: with the window of the program, or with a command of the console.
///
/// No method calls HostGrants while it holds its own lock. A request arrives inside the lock of DevRequests, and an
/// answer of the window takes that lock to grant, so the two locks would be taken in both orders.
/// </summary>
internal sealed class GrantAsks
{
    /// <summary>How long a question can wait.</summary>
    internal static readonly TimeSpan Longest = TimeSpan.FromSeconds(60);

    /// <summary>A tablet that waits asks again each second. After this silence it no longer waits.</summary>
    internal static readonly TimeSpan Silence = TimeSpan.FromSeconds(5);

    /// <summary>After a no, the same permission can't be asked for this long.</summary>
    internal static readonly TimeSpan Quiet = TimeSpan.FromSeconds(60);

    /// <summary>After this many no in a row, nothing can be asked until the Host starts again.</summary>
    internal const int MostRefusals = 3;

    private readonly HostGrants grants;
    private readonly IReadOnlyDictionary<string, DevPermission?> types;
    private readonly Func<bool> locked;
    private readonly TimeProvider time;
    private readonly TextWriter output;
    private readonly Lock gate = new();
    private readonly Dictionary<string, long> refused = new(StringComparer.Ordinal);
    private GrantQuestion? current;
    // A question that ran out of time while the tablet still asks for it. It must not open again by itself.
    private (string Id, long Seen)? lapsed;
    private int refusals;

    internal GrantAsks(HostGrants grants, IReadOnlyDictionary<string, DevPermission?> types, Func<bool> locked,
        TimeProvider time, TextWriter output)
    {
        this.grants = grants;
        this.types = types;
        this.locked = locked;
        this.time = time;
        this.output = output;
        grants.BlockedAll += Refuse;
    }

    /// <summary>The program shows a window. Without one, the console prints the command that allows.</summary>
    internal bool HasWindow { get; set; }

    /// <summary>The question that waits for an answer now, or null.</summary>
    internal GrantQuestion? Current
    {
        get
        {
            GrantQuestion? open;
            lock (gate)
            {
                Lapse();
                open = current;
            }
            if (open is null || Find(open.Id) is not { Allowed: true }) return open;
            // The person allowed it in another way.
            lock (gate) Settle(open.Id);
            return null;
        }
    }

    /// <summary>
    /// The tablet asks for a grant ID, or for the grant that a request type needs. Asking again for the same one only
    /// reads the state. Returns waiting, allowed, declined, busy, unknown or unavailable.
    /// </summary>
    internal string Ask(string what)
    {
        string? id = what.Contains('.') ? what : types.GetValueOrDefault(what)?.Id;
        if (id is null || Find(id) is not { } grant) return "unknown";
        // Nobody can see a window behind the lock screen.
        bool hidden = locked();
        lock (gate)
        {
            Lapse();
            if (grant.Allowed)
            {
                Settle(id);
                return "allowed";
            }
            long now = time.GetTimestamp();
            if (current?.Id == id)
            {
                current.Seen = now;
                return "waiting";
            }
            if (lapsed is { } ended && ended.Id == id && Since(ended.Seen) < Silence)
            {
                lapsed = (id, now);
                return "declined";
            }
            if (refused.TryGetValue(id, out long at) && Since(at) < Quiet) return "declined";
            if (current is not null) return "busy";
            if (refusals >= MostRefusals || hidden) return "unavailable";
            current = new(id, grant.Description, now);
            lapsed = null;
            output.WriteLine(HasWindow ? $"Tablet asks for {id}."
                : $"Tablet asks for {id}. To allow it, type: {grants.AllowCommand(id)}");
            return "waiting";
        }
    }

    /// <summary>The answer of the person at the PC, only from the window. A question that ended takes no answer.</summary>
    internal void Answer(GrantQuestion question, bool allow)
    {
        lock (gate)
        {
            Lapse();
            if (!ReferenceEquals(current, question) || question.Granting) return;
            if (!allow)
            {
                Decline(question);
                return;
            }
            question.Granting = true;
        }
        // Outside the lock. The grant is saved like every other.
        try
        {
            grants.SetAllowed(question.Id, true);
        }
        finally
        {
            lock (gate)
            {
                question.Granting = false;
                Settle(question.Id);
            }
        }
    }

    /// <summary>The person at the PC blocked everything, so an open question ends with a no.</summary>
    internal void Refuse()
    {
        lock (gate)
        {
            Lapse();
            if (current is { Granting: false }) Decline(current);
        }
    }

    /// <summary>The connection of the tablet ended.</summary>
    internal void End()
    {
        lock (gate)
        {
            lapsed = null;
            if (current is not { Granting: false }) return;
            output.WriteLine($"The question for {current.Id} ended with the connection.");
            current = null;
        }
    }

    private HostGrant? Find(string id) => grants.List().FirstOrDefault(grant => grant.Id == id);

    private TimeSpan Since(long then) => time.GetElapsedTime(then);

    /// <summary>The open question got its permission.</summary>
    private void Settle(string id)
    {
        if (current is not { Granting: false } || current.Id != id) return;
        current = null;
        refusals = 0;
        refused.Remove(id);
        output.WriteLine($"The PC allowed {id}.");
    }

    private void Decline(GrantQuestion question)
    {
        current = null;
        refused[question.Id] = time.GetTimestamp();
        output.WriteLine($"The PC refused {question.Id}.");
        if (++refusals == MostRefusals)
            output.WriteLine("The tablet can't ask again until ShieldBreaker starts again.");
    }

    private void Lapse()
    {
        if (current is not { Granting: false } question) return;
        bool silent = Since(question.Seen) >= Silence;
        if (!silent && Since(question.Opened) < Longest) return;
        lapsed = silent ? null : (question.Id, question.Seen);
        current = null;
        output.WriteLine($"The question for {question.Id} ended without an answer.");
    }
}

/// <summary>
/// The tablet asks for a permission, or asks how the question stands. It needs no grant of its own and it can grant
/// nothing: no request of the tablet answers a question.
/// </summary>
internal sealed class GrantAskRequest(Func<GrantAsks> asks) : IDevRequest
{
    private static readonly Regex Wanted =
        new(@"\A(?:[a-z][a-z0-9]{0,30}\.[a-z][a-z0-9]{0,30}|[a-z][a-z0-9_]{1,31})\z", RegexOptions.CultureInvariant);

    public string Type => "grant_ask";

    public bool IsValid(JsonElement root, int extraFields) =>
        extraFields == 1 && InputPointerHandler.Text(root, "for") is { } what && Wanted.IsMatch(what);

    public DevReply Respond(JsonElement root, DevSession session) =>
        new(asks().Ask(InputPointerHandler.Text(root, "for")!));
}
