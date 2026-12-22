namespace ShieldBreaker.Host.Commands;

internal interface ICommandHandler
{
    string Domain { get; }
    IReadOnlyDictionary<string, Func<CommandResult>> Actions { get; }
}
