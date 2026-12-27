namespace ShieldBreaker.Host.Commands;

/// <summary>Shows the registered workspaces on the local console only. The tablet has no route to it.</summary>
internal sealed class WorkspaceCommands : ICommandHandler
{
    public string Domain => "workspace";
    public IReadOnlyDictionary<string, Func<CommandResult>> Actions { get; }

    public WorkspaceCommands(WorkspaceRegistry registry, Func<string, bool> folderExists)
    {
        Actions = new Dictionary<string, Func<CommandResult>>
        {
            ["list"] = () => new CommandResult(List(registry, folderExists))
        };
    }

    internal static string List(WorkspaceRegistry registry, Func<string, bool> folderExists)
    {
        if (registry.All.Count == 0)
        {
            return @"No workspaces registered. Add them to %LOCALAPPDATA%\ShieldBreaker\workspaces.json and restart the Host.";
        }
        // The folder is checked again, so a workspace removed after startup shows as missing.
        return string.Join(Environment.NewLine, registry.All.Select(workspace =>
            $"{workspace.Name}: {workspace.Path}" +
            (WorkspaceRegistry.IsAvailable(workspace, folderExists) ? "" : " [missing]")));
    }
}
