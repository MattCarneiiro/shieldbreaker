using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace ShieldBreaker.Host.Desktop;

/// <summary>The settings that the window edits. Each list is one configuration file.</summary>
internal sealed record HostSettings(
    IReadOnlyList<Workspace> Projects,
    IReadOnlyList<WorkspaceTask> Tasks,
    IReadOnlyList<LaunchTarget> Targets,
    IReadOnlyList<AuthorizedScript> Scripts,
    IReadOnlyList<LocalServer> Servers,
    IReadOnlyList<AgentDefinition> Agents)
{
    /// <summary>Puts a changed project in its place. Its tasks follow the new name.</summary>
    internal HostSettings WithProject(Workspace old, Workspace changed) => this with
    {
        Projects = [.. Projects.Select(project => project == old ? changed : project)],
        Tasks = [.. Tasks.Select(task => task.Workspace == old.Name ? task with { Workspace = changed.Name } : task)]
    };

    /// <summary>Removes a project together with its tasks.</summary>
    internal HostSettings WithoutProject(Workspace removed) => this with
    {
        Projects = [.. Projects.Where(project => project != removed)],
        Tasks = [.. Tasks.Where(task => task.Workspace != removed.Name)]
    };
}

internal enum SettingsPart { Projects, Tasks, Targets, Scripts, Servers, Agents }

/// <summary>
/// One opening of the settings: it reads the files with the readers of the Host and later saves only what changed.
/// A file with an error, or one that changed meanwhile, is never overwritten.
/// </summary>
internal sealed class SettingsSession
{
    private static readonly SettingsPart[] Parts = Enum.GetValues<SettingsPart>();
    // The files are for people too, so letters with accents stay readable. No page of a browser shows them.
    private static readonly JsonSerializerOptions Format = new()
    {
        WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly string folder;
    private readonly Dictionary<SettingsPart, string> stamps = [];
    private readonly Dictionary<SettingsPart, IReadOnlyList<string>> problems = [];

    internal SettingsSession(string folder)
    {
        this.folder = folder;
        // Before the content, so that a change in between counts as a change.
        foreach (var part in Parts) stamps[part] = Stamp(FilePath(part));
        var projects = ReadProjects(FilePath(SettingsPart.Projects));
        var tasks = ReadTasks(FilePath(SettingsPart.Tasks), projects.Registry);
        var targets = ReadTargets(FilePath(SettingsPart.Targets));
        var scripts = ReadScripts(FilePath(SettingsPart.Scripts));
        var servers = LocalServers.Load(FilePath(SettingsPart.Servers));
        var agents = ReadAgents(FilePath(SettingsPart.Agents));
        problems[SettingsPart.Projects] = projects.Warnings;
        problems[SettingsPart.Tasks] = tasks.Warnings;
        problems[SettingsPart.Targets] = targets.Warnings;
        problems[SettingsPart.Scripts] = scripts.Warnings;
        problems[SettingsPart.Servers] = servers.Warnings;
        problems[SettingsPart.Agents] = agents.Warnings;
        Saved = new(projects.Registry.All, tasks.Tasks, targets.Targets, scripts.Scripts, servers.Servers.All,
            agents.Agents);
    }

    /// <summary>What the files hold. Entries whose file or folder is missing are included.</summary>
    internal HostSettings Saved { get; }

    /// <summary>Why the file can't be edited here. Empty for a good or a missing file.</summary>
    internal IReadOnlyList<string> Problems(SettingsPart part) => problems[part];

    internal string FilePath(SettingsPart part) => Path.Combine(folder, FileName(part));

    internal static string FileName(SettingsPart part) => part switch
    {
        SettingsPart.Projects => WorkspaceRegistry.FileName,
        SettingsPart.Tasks => TaskLaunch.FileName,
        SettingsPart.Targets => TargetLaunch.FileName,
        SettingsPart.Scripts => ScriptLaunch.FileName,
        SettingsPart.Servers => LocalServers.FileName,
        SettingsPart.Agents => AgentConfiguration.FileName,
        _ => throw new ArgumentOutOfRangeException(nameof(part))
    };

    internal bool Changed(HostSettings settings) => Parts.Any(part => Changed(part, settings));

    private bool Changed(SettingsPart part, HostSettings settings) =>
        !Json(part, settings).AsSpan().SequenceEqual(Json(part, Saved));

    /// <summary>
    /// Saves the changed files, all or none. Returns an empty text, or else why nothing was saved. A session saves
    /// once: open a new one afterwards.
    /// </summary>
    internal string Save(HostSettings settings)
    {
        var changed = Parts.Where(part => Changed(part, settings)).ToArray();
        foreach (var part in changed)
        {
            if (problems[part].Count > 0)
                return $"{FileName(part)} has an error, so it was not changed. Correct the file first.";
            if (Stamp(FilePath(part)) != stamps[part])
                return $"{FileName(part)} changed outside this window. Nothing was saved. Open the settings again.";
        }
        if (settings.Tasks.FirstOrDefault(task => settings.Projects.All(project => project.Name != task.Workspace))
            is { } orphan)
        {
            return $"The task {orphan.Name} needs the project {orphan.Workspace}.";
        }

        var prepared = new List<(string Temporary, string Path, byte[]? Old)>();
        int done = 0;
        try
        {
            foreach (var part in changed)
            {
                string path = FilePath(part);
                byte[]? old = File.Exists(path) ? File.ReadAllBytes(path) : null;
                string temporary = SafeFile.Prepare(path, Json(part, settings));
                prepared.Add((temporary, path, old));
                // The reader of the Host has the last word, so the window never writes what the Host would skip.
                if (Check(part, temporary, settings) is { } problem) return problem;
            }
            foreach (var (temporary, path, _) in prepared)
            {
                SafeFile.Commit(temporary, path);
                done++;
            }
            return "";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return Restore(prepared.Take(done)) ? "Windows refused to write the files. Nothing was saved."
                : "Windows refused to write the files. Only a part was saved. Check the settings.";
        }
        finally
        {
            foreach (var (temporary, _, _) in prepared) TryDelete(temporary);
        }
    }

    private static bool Restore(IEnumerable<(string Temporary, string Path, byte[]? Old)> replaced)
    {
        bool whole = true;
        foreach (var (_, path, old) in replaced)
        {
            try
            {
                if (old is null) File.Delete(path);
                else SafeFile.Commit(SafeFile.Prepare(path, old), path);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                whole = false;
            }
        }
        return whole;
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The next save replaces it.
        }
    }

    private static string? Check(SettingsPart part, string file, HostSettings settings)
    {
        var read = settings;
        IReadOnlyList<string> warnings;
        switch (part)
        {
            case SettingsPart.Projects:
                var projects = ReadProjects(file);
                (read, warnings) = (read with { Projects = projects.Registry.All }, projects.Warnings);
                break;
            case SettingsPart.Tasks:
                var tasks = ReadTasks(file, new WorkspaceRegistry(settings.Projects));
                (read, warnings) = (read with { Tasks = tasks.Tasks }, tasks.Warnings);
                break;
            case SettingsPart.Targets:
                var targets = ReadTargets(file);
                (read, warnings) = (read with { Targets = targets.Targets }, targets.Warnings);
                break;
            case SettingsPart.Scripts:
                var scripts = ReadScripts(file);
                (read, warnings) = (read with { Scripts = scripts.Scripts }, scripts.Warnings);
                break;
            case SettingsPart.Servers:
                var servers = LocalServers.Load(file);
                (read, warnings) = (read with { Servers = servers.Servers.All }, servers.Warnings);
                break;
            default:
                var agents = ReadAgents(file);
                (read, warnings) = (read with { Agents = agents.Agents }, agents.Warnings);
                break;
        }
        if (warnings.Count > 0) return $"Nothing was saved. {warnings[0]}";
        return Json(part, read).AsSpan().SequenceEqual(Json(part, settings)) ? null
            : $"Nothing was saved. {FileName(part)} would not hold these settings.";
    }

    // An entry stays in the window when its file or folder is missing, for example on a drive that is not connected.
    private static WorkspaceConfiguration ReadProjects(string file) => WorkspaceRegistry.Load(file, _ => true);

    private static TaskConfiguration ReadTasks(string file, WorkspaceRegistry projects) =>
        TaskLaunch.Load(file, projects, _ => true);

    private static TargetConfiguration ReadTargets(string file) => TargetLaunch.Load(file,
        path => TargetLaunch.Probe(path) ?? (Path.HasExtension(path) ? TargetKind.File : TargetKind.Folder),
        Environment.GetEnvironmentVariable("PATHEXT"));

    private static ScriptConfiguration ReadScripts(string file) => ScriptLaunch.Load(file, keepChanged: true);

    private static AgentConfiguration ReadAgents(string file) => AgentConfiguration.Load(file, _ => true);

    private static byte[] Json(SettingsPart part, HostSettings settings) => JsonSerializer.SerializeToUtf8Bytes<object>(
        part switch
        {
            SettingsPart.Projects => new
            {
                version = 1, workspaces = settings.Projects.Select(project => new { name = project.Name, path = project.Path })
            },
            SettingsPart.Tasks => new
            {
                version = 1,
                tasks = settings.Tasks.Select(task => new
                {
                    workspace = task.Workspace, name = task.Name, kind = TaskLaunch.Wire(task.Kind),
                    program = task.Program, args = task.Arguments
                })
            },
            SettingsPart.Targets => new
            {
                version = 1,
                targets = settings.Targets.OrderBy(target => target.Slot)
                    .Select(target => new { slot = target.Slot, path = target.Path })
            },
            SettingsPart.Scripts => new
            {
                version = 1,
                scripts = settings.Scripts.OrderBy(script => script.Slot)
                    .Select(script => new { slot = script.Slot, path = script.Path, sha256 = script.Sha256 })
            },
            SettingsPart.Servers => new
            {
                version = 1,
                // The reader refuses a health field without text.
                servers = settings.Servers.Select(server => server.Health is null
                    ? (object)new { name = server.Name, port = server.Port }
                    : new { name = server.Name, port = server.Port, health = server.Health })
            },
            _ => new
            {
                version = 1,
                agents = settings.Agents.Select(agent => new
                {
                    name = agent.Name, kind = AgentConfiguration.Wire(agent.Kind), program = agent.Program,
                    access = AgentConfiguration.Wire(agent.Access)
                })
            }
        }, Format);

    /// <summary>Tells whether a file is still the one that was read.</summary>
    private static string Stamp(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Convert.ToHexString(SHA256.HashData(stream));
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return "";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return "unreadable";
        }
    }
}
