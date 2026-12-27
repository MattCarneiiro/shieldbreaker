using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace ShieldBreaker.Host;

/// <summary>What a configured command is for. Each kind has its own tablet request and grant.</summary>
internal enum TaskKind
{
    Task,
    Test,
    Build
}

/// <summary>A command the PC owner listed for one workspace. The tablet only names it.</summary>
internal sealed record WorkspaceTask(string Workspace, string Name, TaskKind Kind, string Program,
    IReadOnlyList<string> Arguments);

internal sealed record TaskConfiguration(IReadOnlyList<WorkspaceTask> Tasks, IReadOnlyList<string> Warnings);

/// <summary>Loads the owner's command list and builds the fixed way to start an entry.</summary>
internal static class TaskLaunch
{
    internal const int MaxTasks = 16;
    internal const int MaxTasksPerWorkspace = 8;
    internal const int MaxArguments = 16;
    internal const int MaxArgumentLength = 256;
    internal const int MaxConfigurationBytes = 16 * 1024;
    internal const string FileName = "workspace-tasks.json";

    private static readonly JsonDocumentOptions Options = new() { AllowDuplicateProperties = false, MaxDepth = 4 };

    // A batch file reads these as separators, so an argument that holds one is quoted.
    private static readonly char[] BatchSeparators = [' ', ',', ';', '=', '(', ')'];

    internal static string Wire(TaskKind kind) => kind switch
    {
        TaskKind.Task => "task",
        TaskKind.Test => "test",
        TaskKind.Build => "build",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    internal static string DefaultPath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ShieldBreaker", FileName);

    /// <summary>Reads the owner's list once at startup. Problems skip entries but never stop the Host.</summary>
    internal static TaskConfiguration Load(string file, WorkspaceRegistry workspaces, Func<string, bool> fileExists)
    {
        var warnings = new List<string>();
        var tasks = new List<WorkspaceTask>();
        try
        {
            if (!File.Exists(file)) return new(tasks, warnings);
            if (new FileInfo(file).Length > MaxConfigurationBytes)
                return new(tasks, ["Tasks ignored: the file is larger than 16 KB."]);
            using var document = JsonDocument.Parse(TargetLaunch.ReadJson(file), Options);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != 2 ||
                !root.TryGetProperty("version", out var version) || version.GetRawText() != "1" ||
                !root.TryGetProperty("tasks", out var list) || list.ValueKind != JsonValueKind.Array)
            {
                return new(tasks, ["Tasks ignored: expected version 1 and a tasks list."]);
            }
            int position = 0;
            foreach (var entry in list.EnumerateArray())
            {
                position++;
                if (tasks.Count == MaxTasks)
                {
                    warnings.Add($"Skipped task {position}: at most {MaxTasks} tasks are allowed.");
                    continue;
                }
                if (entry.ValueKind != JsonValueKind.Object || entry.EnumerateObject().Count() != 5 ||
                    Text(entry, "workspace") is not { } workspaceName || Text(entry, "name") is not { } name ||
                    Text(entry, "kind") is not { } kindName || Text(entry, "program") is not { } program ||
                    !entry.TryGetProperty("args", out var args) || args.ValueKind != JsonValueKind.Array)
                {
                    warnings.Add($"Skipped task {position}: each entry needs only a workspace, name, kind, " +
                        "program and args.");
                    continue;
                }
                if (workspaces.Find(workspaceName) is not { } workspace)
                {
                    warnings.Add($"Skipped task {position}: its workspace is not registered.");
                    continue;
                }
                if (!WorkspaceRegistry.IsName(name))
                {
                    warnings.Add($"Skipped task {position}: use a name of 1 to {WorkspaceRegistry.MaxNameLength} " +
                        "letters, digits, single spaces, dots, hyphens or underscores that starts with a letter or digit.");
                    continue;
                }
                var sameWorkspace = tasks.Where(task => task.Workspace == workspace.Name).ToArray();
                if (sameWorkspace.Any(task => string.Equals(task.Name, name, StringComparison.OrdinalIgnoreCase)))
                {
                    warnings.Add($"Skipped task {position}: {workspace.Name} already has a task named {name}.");
                    continue;
                }
                if (sameWorkspace.Length == MaxTasksPerWorkspace)
                {
                    warnings.Add($"Skipped task {name}: a workspace has at most {MaxTasksPerWorkspace} tasks.");
                    continue;
                }
                var kinds = Enum.GetValues<TaskKind>().Where(kind => Wire(kind) == kindName).ToArray();
                if (kinds.Length != 1)
                {
                    warnings.Add($"Skipped task {name}: the kind must be " +
                        $"{string.Join(" or ", Enum.GetValues<TaskKind>().Select(Wire))}.");
                    continue;
                }
                if (ReadArguments(args) is not { } arguments)
                {
                    warnings.Add($"Skipped task {name}: use at most {MaxArguments} string args of at most " +
                        $"{MaxArgumentLength} characters without control characters.");
                    continue;
                }
                if (!CheckProgram(program, arguments, fileExists))
                {
                    warnings.Add($"Skipped task {name}: use an existing local .exe, .cmd or .bat path. " +
                        "Batch paths and args can't contain % ^ & | < > ! or quotes.");
                    continue;
                }
                tasks.Add(new WorkspaceTask(workspace.Name, name, kinds[0], program, arguments));
            }
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException
            or InvalidOperationException)
        {
            tasks.Clear();
            warnings.Add("Tasks ignored: the file could not be read as JSON.");
        }
        return new(tasks, warnings);
    }

    /// <summary>Checks the program and, for a batch file, the arguments. Callers repeat this before each run.</summary>
    internal static bool CheckProgram(string program, IReadOnlyList<string> arguments, Func<string, bool> fileExists)
    {
        if (TargetLaunch.Canonical(program) is null) return false;
        if (IsBatch(program))
        {
            return program.IndexOfAny(ScriptLaunch.BatchSpecial) < 0 &&
                arguments.All(argument => argument.IndexOfAny(ScriptLaunch.BatchSpecial) < 0) && fileExists(program);
        }
        return Path.GetExtension(program).Equals(".exe", StringComparison.OrdinalIgnoreCase) && fileExists(program);
    }

    /// <summary>Builds the command. Nothing comes from the tablet and the Host expands no variables.</summary>
    internal static ProcessStartInfo StartInfo(WorkspaceTask task, string folder, string systemDirectory)
    {
        var info = new ProcessStartInfo
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = folder,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        if (!IsBatch(task.Program))
        {
            info.FileName = task.Program;
            foreach (string argument in task.Arguments) info.ArgumentList.Add(argument);
            return info;
        }
        info.FileName = Path.Combine(systemDirectory, "cmd.exe");
        // Plain /c drops the first and last quote of a line with more than one quoted part, which breaks a path
        // with spaces. With /s it always removes exactly the outer pair added here and keeps the inner quotes.
        var line = new StringBuilder("/d /s /c \"\"").Append(task.Program).Append('"');
        foreach (string argument in task.Arguments)
        {
            line.Append(' ');
            if (argument.Length == 0 || argument.IndexOfAny(BatchSeparators) >= 0)
                line.Append('"').Append(argument).Append('"');
            else line.Append(argument);
        }
        info.Arguments = line.Append('"').ToString();
        return info;
    }

    private static bool IsBatch(string program)
    {
        string extension = Path.GetExtension(program);
        return extension.Equals(".cmd", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".bat", StringComparison.OrdinalIgnoreCase);
    }

    private static string? Text(JsonElement entry, string key) =>
        entry.TryGetProperty(key, out var field) && field.ValueKind == JsonValueKind.String ? field.GetString() : null;

    private static string[]? ReadArguments(JsonElement list)
    {
        if (list.GetArrayLength() > MaxArguments) return null;
        var arguments = new List<string>();
        foreach (var item in list.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String || item.GetString() is not { } argument ||
                argument.Length > MaxArgumentLength || argument.Any(char.IsControl)) return null;
            arguments.Add(argument);
        }
        return [.. arguments];
    }
}
