namespace ShieldBreaker.Host.Commands;

/// <summary>Shows the configured commands and the latest run on the local console only.</summary>
internal sealed class TaskCommands : ICommandHandler
{
    public string Domain => "task";
    public IReadOnlyDictionary<string, Func<CommandResult>> Actions { get; }

    public TaskCommands(IReadOnlyList<WorkspaceTask> tasks, TaskRunner runner)
    {
        Actions = new Dictionary<string, Func<CommandResult>>
        {
            ["list"] = () => new CommandResult(List(tasks, runner)),
            ["output"] = () => new CommandResult(Output(runner)),
            ["stop"] = () => new CommandResult(runner.Stop() is { } command
                ? $"Stopping {command.Name} in {command.Workspace}."
                : "Nothing is running.")
        };
    }

    private static string List(IReadOnlyList<WorkspaceTask> tasks, TaskRunner runner)
    {
        if (tasks.Count == 0)
        {
            return @"No tasks configured. Add them to %LOCALAPPDATA%\ShieldBreaker\workspace-tasks.json and restart the Host.";
        }
        var lines = tasks.Select(task =>
            $"{task.Workspace} / {task.Name} [{TaskLaunch.Wire(task.Kind)}]: {task.Program}" +
            string.Concat(task.Arguments.Select(argument =>
                argument.Length == 0 || argument.Contains(' ') ? $" \"{argument}\"" : " " + argument))).ToList();
        if (runner.Latest is { } last) lines.Add($"Last run: {Summary(last)}.");
        return string.Join(Environment.NewLine, lines);
    }

    private static string Output(TaskRunner runner)
    {
        if (runner.Latest is not { } last) return "Nothing has run yet.";
        // Drop control characters so program output cannot send escape sequences to this console.
        string text = new(runner.Output().Where(c => c is '\n' or '\t' || !char.IsControl(c)).ToArray());
        return $"Output of {Summary(last)}:{Environment.NewLine}" + (text.Length == 0 ? "(no output)" : text.TrimEnd('\n'));
    }

    private static string Summary(RunSnapshot run) =>
        $"{run.Command.Name} in {run.Command.Workspace}, which {TaskRunner.Describe(run.State, run.ExitCode)}, " +
        $"{run.Seconds} s";
}
