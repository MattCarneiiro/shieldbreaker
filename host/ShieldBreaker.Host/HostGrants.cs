namespace ShieldBreaker.Host;

/// <summary>One thing that the tablet may do, and whether the owner allows it.</summary>
internal sealed record HostGrant(string Id, string Description, bool Allowed);

/// <summary>
/// Every grant of the Host in one list, for a window or a store. Only the person at the PC changes grants. The
/// console commands change the registries directly and raise no event.
/// </summary>
internal sealed class HostGrants
{
    private readonly ActionRegistry actions;
    private readonly DevRequests dev;

    internal HostGrants(ActionRegistry actions, DevRequests dev)
    {
        this.actions = actions;
        this.dev = dev;
        var known = actions.List().Select(action => action.Id).ToHashSet(StringComparer.Ordinal);
        if (dev.Permissions.FirstOrDefault(permission => known.Contains(permission.Id)) is { } repeated)
            throw new ArgumentException($"Two grants have the ID {repeated.Id}.", nameof(dev));
    }

    /// <summary>Raised on the thread of the caller after a change through this class.</summary>
    internal event Action? Changed;

    /// <summary>Raised on the thread of the caller when the owner blocks everything.</summary>
    internal event Action? BlockedAll;

    internal IReadOnlyList<HostGrant> List() =>
    [
        .. actions.List().Select(action => new HostGrant(action.Id, action.Description, action.Allowed)),
        .. dev.Permissions.Select(permission => new HostGrant(permission.Id, permission.Description, dev.IsAllowed(permission.Id)))
    ];

    /// <summary>Returns false for an ID that no grant has.</summary>
    internal bool SetAllowed(string id, bool enabled)
    {
        if (!Set(id, enabled)) return false;
        Changed?.Invoke();
        return true;
    }

    internal void BlockAll()
    {
        Restore(new HashSet<string>());
        BlockedAll?.Invoke();
    }

    /// <summary>The grants that a change really turned on and off.</summary>
    internal sealed record GrantChange(IReadOnlyList<string> Allowed, IReadOnlyList<string> Blocked);

    /// <summary>
    /// Allows and blocks as one change, and returns what was different before. It raises nothing: the caller calls
    /// <see cref="Announce"/> once, after it released its own lock.
    /// </summary>
    internal GrantChange Change(IReadOnlyCollection<string> allow, IReadOnlyCollection<string> block)
    {
        var before = List().ToDictionary(grant => grant.Id, grant => grant.Allowed, StringComparer.Ordinal);
        string[] allowed = [.. allow.Where(id => before.TryGetValue(id, out bool on) && !on).Distinct()
            .Order(StringComparer.Ordinal)];
        string[] blocked = [.. block.Where(id => before.TryGetValue(id, out bool on) && on).Distinct()
            .Order(StringComparer.Ordinal)];
        foreach (string id in allowed) Set(id, true);
        foreach (string id in blocked) Set(id, false);
        return new(allowed, blocked);
    }

    /// <summary>Raises Changed after <see cref="Change"/>.</summary>
    internal void Announce() => Changed?.Invoke();

    /// <summary>The console command that allows this grant.</summary>
    internal string AllowCommand(string id) =>
        (dev.Permissions.Any(permission => permission.Id == id) ? "dev.allow " : "action.allow ") + id;

    /// <summary>Allows exactly these grants and raises Changed once, not once for each grant.</summary>
    internal void Restore(IReadOnlySet<string> allowed)
    {
        foreach (var grant in List()) Set(grant.Id, allowed.Contains(grant.Id));
        Changed?.Invoke();
    }

    /// <summary>The hash of what a slot grant allows, or null for a grant that its ID describes fully.</summary>
    internal string? Fingerprint(string id) => actions.Fingerprint(id);

    private bool Set(string id, bool enabled) => actions.SetAllowed(id, enabled) || dev.SetAllowed(id, enabled);
}
