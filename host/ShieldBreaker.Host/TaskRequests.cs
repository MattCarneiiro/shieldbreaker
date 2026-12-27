using System.Text.Json;

namespace ShieldBreaker.Host;

/// <summary>Lists the commands of the selected project and the latest result. The configuration file is the opt-in.</summary>
internal sealed class TaskListHandler(IReadOnlyList<WorkspaceTask> tasks, TaskRunner runner) : IDevRequest
{
    // Eight names of 32 three-byte characters, the project name and the last result do not fit in 1 KiB.
    internal const int ReplyBytes = 4096;

    public string Type => "tasks_list";
    public int MaxReplyBytes => ReplyBytes;

    public DevReply Respond(JsonElement root, DevSession session)
    {
        if (session.Projects.Current() is not { } project) return new("no_project");
        var last = runner.Latest;
        return new("ok", new
        {
            project = project.Name,
            tasks = tasks.Where(task => task.Workspace == project.Name)
                .Select(task => new { name = task.Name, kind = TaskLaunch.Wire(task.Kind) }).ToArray(),
            last = last is null || last.Command.Workspace != project.Name ? null : Describe(last)
        });
    }

    /// <summary>The wire form of a run, shared with the output reply.</summary>
    internal static object Describe(RunSnapshot run) => new
    {
        name = run.Command.Name,
        kind = TaskLaunch.Wire(run.Command.Kind),
        state = Wire(run.State),
        exitCode = run.ExitCode,
        seconds = run.Seconds
    };

    private static string Wire(RunState state) => state switch
    {
        RunState.Running => "running",
        RunState.Succeeded => "succeeded",
        RunState.Failed => "failed",
        RunState.TimedOut => "timed_out",
        RunState.Stopped => "stopped",
        _ => throw new ArgumentOutOfRangeException(nameof(state))
    };
}

/// <summary>
/// Starts one configured command of a single kind. The base checks one grant per request type, so each kind has
/// its own type and grant and shares this implementation.
/// </summary>
internal sealed class TaskRunHandler(string type, DevPermission permission, TaskKind kind,
    IReadOnlyList<WorkspaceTask> tasks, TaskRunner runner) : IDevRequest
{
    public string Type => type;
    public DevPermission? Permission => permission;

    public bool IsValid(JsonElement root, int extraFields) =>
        extraFields == 1 && root.TryGetProperty("task", out var task) && task.ValueKind == JsonValueKind.String &&
        WorkspaceRegistry.IsName(task.GetString()!);

    public DevReply Respond(JsonElement root, DevSession session)
    {
        if (session.Projects.Current() is not { } project) return Reply("no_project", "no project selected");
        string name = root.GetProperty("task").GetString()!;
        var command = tasks.FirstOrDefault(task => task.Kind == kind && task.Workspace == project.Name &&
            string.Equals(task.Name, name, StringComparison.OrdinalIgnoreCase));
        if (command is null) return Reply("not_found", $"no such {TaskLaunch.Wire(kind)} in {project.Name}");
        string label = $"{command.Name} in {project.Name}";
        return runner.Start(command, project.Path) switch
        {
            RunStart.Started => Reply("started", $"started {label}"),
            RunStart.Busy => Reply("busy", $"another run is active, did not start {label}"),
            _ => Reply("failed", $"could not start {label}")
        };
    }

    private DevReply Reply(string status, string detail) => new(status, Log: $"Tablet {type}: {detail}.");
}
