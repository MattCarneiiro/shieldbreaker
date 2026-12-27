namespace ShieldBreaker.Host;

/// <summary>Selected workspace and its available alternatives for one paired socket.</summary>
internal sealed class ProjectSelection(WorkspaceRegistry registry, Func<string, bool> folderExists)
{
    internal sealed record Snapshot(string[] Names, string? Selected, string Status);

    private Workspace? selected;

    internal Workspace? Current()
    {
        if (selected is not null && !WorkspaceRegistry.IsAvailable(selected, folderExists)) selected = null;
        return selected;
    }

    internal Snapshot Describe(bool change, string? name)
    {
        var available = registry.All.Where(workspace => WorkspaceRegistry.IsAvailable(workspace, folderExists)).ToArray();
        if (selected is not null && !available.Contains(selected)) selected = null;

        string status = "listed";
        if (change)
        {
            if (name is null)
            {
                selected = null;
                status = "cleared";
            }
            else
            {
                var requested = registry.Find(name);
                if (requested is not null && available.Contains(requested))
                {
                    selected = requested;
                    status = "selected";
                }
                else status = "unavailable";
            }
        }
        return new(available.Select(workspace => workspace.Name).ToArray(), selected?.Name, status);
    }
}
