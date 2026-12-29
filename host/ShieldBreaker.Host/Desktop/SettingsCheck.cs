using System.Security.Cryptography;

namespace ShieldBreaker.Host.Desktop;

/// <summary>The field that is wrong and what it needs.</summary>
internal sealed record FieldProblem(string Field, string Text);

/// <summary>
/// Turns what the owner typed into an entry, with the rules of the configuration readers. Returns null when the entry
/// is good. The other entries of the list never include the one that is edited.
/// </summary>
internal static class SettingsCheck
{
    internal const string Name = "Name";
    internal const string Folder = "Folder";
    internal const string Project = "Project";
    internal const string Program = "Program";
    internal const string Arguments = "Arguments";
    internal const string Port = "Port";
    internal const string Health = "Health path";
    internal const string File = "File";

    internal static FieldProblem? CheckProject(string name, string folder, IReadOnlyCollection<Workspace> others,
        out Workspace? project)
    {
        project = null;
        if (CheckName(name, others.Select(other => other.Name), "Another project") is { } wrong) return wrong;
        if (others.Count >= WorkspaceRegistry.MaxWorkspaces)
            return new(Name, $"There can be at most {WorkspaceRegistry.MaxWorkspaces} projects.");
        if (WorkspaceRegistry.CheckPath(Clean(folder), Directory.Exists) is not { } path)
            return new(Folder, "Choose an existing folder of this PC that is not a whole drive.");
        if (others.FirstOrDefault(other => Same(other.Path, path)) is { } twin)
            return new(Folder, $"The project {twin.Name} already has this folder.");
        project = new(name.Trim(), path);
        return null;
    }

    internal static FieldProblem? CheckTask(string projectName, string name, TaskKind kind, string program,
        IReadOnlyList<string> arguments, IReadOnlyCollection<WorkspaceTask> others, out WorkspaceTask? task)
    {
        task = null;
        if (projectName.Length == 0) return new(Project, "Choose a project.");
        var neighbors = others.Where(other => other.Workspace == projectName).ToArray();
        if (CheckName(name, neighbors.Select(other => other.Name), "Another task of this project") is { } wrong)
            return wrong;
        if (others.Count >= TaskLaunch.MaxTasks)
            return new(Name, $"There can be at most {TaskLaunch.MaxTasks} tasks.");
        if (neighbors.Length >= TaskLaunch.MaxTasksPerWorkspace)
            return new(Project, $"A project can have at most {TaskLaunch.MaxTasksPerWorkspace} tasks.");
        if (arguments.Count > TaskLaunch.MaxArguments)
            return new(Arguments, $"Use at most {TaskLaunch.MaxArguments} arguments.");
        if (arguments.Any(argument => argument.Length > TaskLaunch.MaxArgumentLength || argument.Any(char.IsControl)))
        {
            return new(Arguments,
                $"An argument has at most {TaskLaunch.MaxArgumentLength} characters and no tab.");
        }
        string path = Clean(program);
        if (!TaskLaunch.CheckProgram(path, [], System.IO.File.Exists))
        {
            return new(Program, "Choose an existing .exe, .cmd or .bat file of this PC. The path of a .cmd or .bat " +
                "can't contain % ^ & | < > ! or quotes.");
        }
        if (!TaskLaunch.CheckProgram(path, arguments, System.IO.File.Exists))
            return new(Arguments, "The arguments of a .cmd or .bat can't contain % ^ & | < > ! or quotes.");
        task = new(projectName, name.Trim(), kind, path, arguments);
        return null;
    }

    internal static FieldProblem? CheckTarget(int slot, string path, out LaunchTarget? target)
    {
        target = null;
        path = Clean(path);
        if (TargetLaunch.Check(path, TargetLaunch.Probe, Environment.GetEnvironmentVariable("PATHEXT")) is not { } kind)
            return new(File, "Choose an existing file or folder of this PC. A program, script or shortcut is refused.");
        target = new(slot, path, kind);
        return null;
    }

    /// <summary>Pins the script as it is now.</summary>
    internal static FieldProblem? CheckScript(int slot, string path, out AuthorizedScript? script)
    {
        script = null;
        path = Clean(path);
        if (ScriptLaunch.Check(path) is not { } kind)
        {
            return new(File, "Choose a .ps1, .bat or .cmd file of this PC. The path of a .ps1 can't contain [ or ]. " +
                "The path of a .bat or .cmd can't contain % ^ & | < > ! or quotes.");
        }
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > ScriptLaunch.MaxScriptBytes) return new(File, "The script is larger than 1 MB.");
            script = new(slot, path, Convert.ToHexString(SHA256.HashData(stream)), kind);
            return null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return new(File, "The script could not be read.");
        }
    }

    internal static FieldProblem? CheckServer(string name, string port, string health,
        IReadOnlyCollection<LocalServer> others, out LocalServer? server)
    {
        server = null;
        if (CheckName(name, others.Select(other => other.Name), "Another server") is { } wrong) return wrong;
        if (others.Count >= LocalServers.MaxServers)
            return new(Name, $"There can be at most {LocalServers.MaxServers} servers.");
        if (!int.TryParse(port.Trim(), System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out int number) || number is < 1 or > 65535)
            return new(Port, "Use a port from 1 to 65535.");
        string path = health.Trim();
        if (path.Length > 0 && !LocalServers.IsHealthPath(path))
        {
            return new(Health, $"Start with one /. Use at most {LocalServers.MaxHealthLength} URL characters, " +
                "without # or \\.");
        }
        server = new(name.Trim(), number, path.Length == 0 ? null : path);
        return null;
    }

    internal static FieldProblem? CheckAgent(string name, AgentKind kind, string program, AgentAccess access,
        IReadOnlyCollection<AgentDefinition> others, out AgentDefinition? agent)
    {
        agent = null;
        if (CheckName(name, others.Select(other => other.Name), "Another agent") is { } wrong) return wrong;
        if (others.Count >= AgentConfiguration.MaxAgents)
            return new(Name, $"There can be at most {AgentConfiguration.MaxAgents} agents.");
        string path = Clean(program);
        if (!AgentConfiguration.CheckProgram(path, System.IO.File.Exists))
            return new(Program, "Choose an existing .exe file of this PC.");
        agent = new(name.Trim(), kind, path, access);
        return null;
    }

    /// <summary>What the list shows when the Host would skip the entry. Empty for a good entry.</summary>
    internal static string State(Workspace project) =>
        WorkspaceRegistry.IsAvailable(project, Directory.Exists) ? "" : "Folder not found";

    internal static string State(WorkspaceTask task) => System.IO.File.Exists(task.Program) ? "" : "Program not found";

    internal static string State(AgentDefinition agent) =>
        System.IO.File.Exists(agent.Program) ? "" : "Program not found";

    internal static string State(LaunchTarget target) => TargetLaunch.Probe(target.Path) is null ? "Not found" : "";

    internal static string State(AuthorizedScript script) =>
        !System.IO.File.Exists(script.Path) ? "Not found"
        : ScriptLaunch.Matches(script.Path, script.Sha256) ? "" : "Changed since you added it";

    private static FieldProblem? CheckName(string name, IEnumerable<string> others, string other)
    {
        name = name.Trim();
        if (!WorkspaceRegistry.IsName(name))
        {
            return new(Name, $"Use 1 to {WorkspaceRegistry.MaxNameLength} letters, digits, single spaces, dots, " +
                "hyphens or underscores. Start with a letter or digit.");
        }
        return others.Contains(name, StringComparer.OrdinalIgnoreCase)
            ? new(Name, $"{other} already has this name.") : null;
    }

    // The Explorer copies a path with quotes.
    private static string Clean(string path)
    {
        path = path.Trim();
        return path.Length > 1 && path[0] == '"' && path[^1] == '"' ? path[1..^1] : path;
    }

    private static bool Same(string one, string other) =>
        string.Equals(one, other, StringComparison.OrdinalIgnoreCase);
}
