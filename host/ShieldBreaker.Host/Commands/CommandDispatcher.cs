namespace ShieldBreaker.Host.Commands;

internal sealed class CommandDispatcher
{
    private readonly Dictionary<string, Func<CommandResult>> routes =
        new(StringComparer.OrdinalIgnoreCase);

    public string Help { get; }

    public CommandDispatcher(params ICommandHandler[] handlers)
    {
        foreach (var handler in handlers)
        {
            foreach (var (name, execute) in handler.Actions)
            {
                string id = $"{handler.Domain}.{name}";
                if (!routes.TryAdd(id, execute))
                {
                    throw new InvalidOperationException($"Duplicate command ID: {id}");
                }
            }
        }

        Help = "Commands: " + string.Join(", ", routes.Keys);
    }

    public CommandResult Dispatch(string input)
    {
        string id = input.Trim();
        if (id.Length == 0)
        {
            return new CommandResult();
        }

        return routes.TryGetValue(id, out var execute)
            ? execute()
            : new CommandResult($"Unknown command. {Help}");
    }
}
