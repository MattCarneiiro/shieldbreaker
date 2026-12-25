using System.Text.RegularExpressions;

namespace ShieldBreaker.Host;

internal sealed record ActionDefinition(string Id, string Description, Func<string> Run);
internal sealed record ActionStatus(string Id, string Description, bool Allowed);

// Owned by the local console. Only the Host supplies definitions and callbacks.
internal sealed class ActionRegistry
{
    private readonly Dictionary<string, ActionDefinition> catalog = new(StringComparer.Ordinal);
    private readonly HashSet<string> allowed = new(StringComparer.Ordinal);

    public ActionRegistry(params ActionDefinition[] definitions)
    {
        foreach (var definition in definitions)
        {
            string id = definition.Id;
            if (!Regex.IsMatch(id, @"\A[a-z][a-z0-9]*\.[a-z][a-z0-9]*\z") ||
                id.StartsWith("host.", StringComparison.Ordinal) ||
                id.StartsWith("action.", StringComparison.Ordinal) ||
                id.StartsWith("local.", StringComparison.Ordinal) ||
                string.IsNullOrWhiteSpace(definition.Description) || definition.Run is null)
            {
                throw new ArgumentException("Invalid action definition.", nameof(definitions));
            }
            if (!catalog.TryAdd(id, definition))
            {
                throw new InvalidOperationException($"Duplicate action ID: {id}");
            }
        }
    }

    public IEnumerable<ActionStatus> List() =>
        catalog.Values.Select(entry => new ActionStatus(entry.Id, entry.Description, allowed.Contains(entry.Id)));

    public bool SetAllowed(string id, bool enabled)
    {
        if (!catalog.ContainsKey(id)) return false;
        if (enabled) allowed.Add(id);
        else allowed.Remove(id);
        return true;
    }

    public string? TryRun(string id) =>
        allowed.Contains(id) && catalog.TryGetValue(id, out var entry) ? entry.Run() : null;

    public static ActionRegistry CreateDemo()
    {
        long count = 0;
        return new ActionRegistry(
            new ActionDefinition("counter.increment", "Add one to the Host test counter.", () => $"Counter: {++count}"),
            new ActionDefinition("counter.reset", "Clear the Host test counter.", () =>
            {
                count = 0;
                return "Counter: 0";
            }));
    }
}
