using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using ShieldBreaker.Host.Commands;

namespace ShieldBreaker.Host.Tests;

/// <summary>Keeps the user documentation in docs/ in step with what the Host reads and registers.</summary>
public sealed partial class DocumentationTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("shieldbreaker-docs-").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public void EveryConfigurationExampleIsTested() =>
        Assert.Equal(
            [
                "agents.json", "authorized-scripts.json", "launch-targets.json", "local-servers.json",
                "macros.json", "profiles.json", "workspace-tasks.json", "workspaces.json"
            ],
            Examples().Keys.Order(StringComparer.Ordinal));

    [Fact]
    public void LaunchTargetExampleLoadsWithoutWarnings()
    {
        var loaded = TargetLaunch.Load(Example("launch-targets.json"),
            path => Path.HasExtension(path) ? TargetKind.File : TargetKind.Folder, ".COM;.EXE;.BAT;.CMD");

        Assert.Empty(loaded.Warnings);
        Assert.Equal(2, loaded.Targets.Count);
    }

    [Fact]
    public void ScriptExampleLoadsWithoutWarningsOnceItNamesARealFile()
    {
        // The Host checks the file and its hash, so the two placeholders are replaced by a real script.
        const string examplePath = """
            "C:\\Users\\you\\Scripts\\backup.ps1"
            """;
        string exampleHash = new('0', 64);
        string script = Path.Combine(folder, "backup.ps1");
        File.WriteAllText(script, "exit 0");
        string json = Examples()["authorized-scripts.json"];
        Assert.Contains(examplePath, json);
        Assert.Contains(exampleHash, json);

        var loaded = ScriptLaunch.Load(Write("authorized-scripts.json", json
            .Replace(examplePath, JsonSerializer.Serialize(script))
            .Replace(exampleHash, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(script))))));

        Assert.Empty(loaded.Warnings);
        Assert.Single(loaded.Scripts);
    }

    [Fact]
    public void MacroExampleLoadsAndUsesOnlyRegisteredActions()
    {
        var loaded = MacroLaunch.Load(Example("macros.json"));
        var warnings = new List<string>();

        var registry = Registry(loaded.Macros, warnings);

        Assert.Empty(loaded.Warnings);
        Assert.Empty(warnings);
        Assert.Single(loaded.Macros);
        Assert.Contains(registry.List(), action => action.Id == MacroLaunch.Id(1));
    }

    [Fact]
    public void WorkspaceAndTaskExamplesLoadTogetherWithoutWarnings()
    {
        var workspaces = WorkspaceRegistry.Load(Example("workspaces.json"), _ => true);
        var tasks = TaskLaunch.Load(Example("workspace-tasks.json"), workspaces.Registry, _ => true);

        Assert.Empty(workspaces.Warnings);
        Assert.Single(workspaces.Registry.All);
        Assert.Empty(tasks.Warnings);
        Assert.Equal(3, tasks.Tasks.Count);
    }

    [Fact]
    public void LocalServerExampleLoadsWithoutWarnings()
    {
        var loaded = LocalServers.Load(Example("local-servers.json"));

        Assert.Empty(loaded.Warnings);
        Assert.Equal(2, loaded.Servers.All.Count);
    }

    [Fact]
    public void AgentExampleLoadsWithoutWarnings()
    {
        var loaded = AgentConfiguration.Load(Example("agents.json"), _ => true);

        Assert.Empty(loaded.Warnings);
        Assert.Equal(2, loaded.Agents.Count);
    }

    [Fact]
    public void ProfileExampleLoadsWithoutWarnings()
    {
        var loaded = ContextualProfiles.Load(Example("profiles.json"));

        Assert.Empty(loaded.Warnings);
        Assert.Equal(1, loaded.Profiles.Count);
    }

    [Fact]
    public void ConsoleReferenceListsExactlyTheRegisteredCommandsAndPermissions()
    {
        // Every optional slot is filled, so that the registry holds each action the Host can register.
        var macros = Enumerable.Range(1, 4)
            .Select(slot => $$"""{"slot":{{slot}},"steps":[{"action":"counter.increment"}]}""");
        var registry = Registry(
            MacroLaunch.Load(Write("macros.json", $$"""{"version":1,"macros":[{{string.Join(',', macros)}}]}""")).Macros,
            []);
        using var runner = new TaskRunner(Environment.SystemDirectory, _ => { });
        using var agents = new AgentHub([], [], _ => { }, mayApprove: () => false);
        var dev = Requests(runner, agents);
        ICommandHandler[] handlers =
        [
            new HostCommands(new HostRuntime(TimeProvider.System), () => ConnectionState.Off),
            WindowCommands.CreateDefault(TextWriter.Null),
            new ActionCommands(registry),
            new WorkspaceCommands(WorkspaceRegistry.Empty, _ => true),
            new DevCommands(dev),
            new TaskCommands([], runner),
            new ServerCommands(LocalServers.Empty),
            new AgentCommands(agents)
        ];
        // A new command handler must be added above, or its commands would go unchecked.
        AssertCoversEvery<ICommandHandler>(handlers);
        var commands = handlers
            .SelectMany(handler => handler.Actions.Keys.Select(name => $"{handler.Domain}.{name.Split(' ')[0]}"))
            .Distinct();
        string console = Document("console.md");

        AssertSameRows(commands, Section(console, "Commands"));
        AssertSameRows(registry.List().Select(action => action.Id), Section(console, "Action grants"));
        AssertSameRows(dev.Permissions.Select(permission => permission.Id), Section(console, "Developer grants"));
    }

    /// <summary>The same request types that Program registers.</summary>
    private static DevRequests Requests(TaskRunner runner, AgentHub agents)
    {
        var docker = DockerEngine.Local();
        var listed = new DockerListed();
        var wsl = WslDistributions.ForThisPc();
        var saved = new AgentSavedSessions(agents);
        var git = new GitDiff(null);
        var changes = new GitListed();
        var input = new RemoteInput(new(_ => 0, _ => false, () => false, () => false, () => false), TimeProvider.System);
        var programs = new StartPrograms(new(() => [], _ => false), TimeProvider.System, _ => { });
        IDevRequest[] requests =
        [
            new AudioStateRequest((_, _) => null),
            new AudioSetRequest((_, _) => null),
            VsCodeOpen.CreateForWindows(),
            new InputPointerHandler(input),
            new InputTextHandler(input),
            new InputKeyHandler(input),
            new ProgramsListHandler(programs),
            new ProgramsOpenHandler(programs, () => false),
            new ScreenGetHandler(() => null!),
            new ScreenOpenHandler(() => null!, programs, () => false),
            new GrantAskRequest(() => null!),
            new DockerListRequest(docker, listed),
            new DockerControlRequest(docker, listed, TextWriter.Null),
            new TaskListHandler([], runner),
            new TaskRunHandler("tasks_run", new("task.run", "Run a configured task in the selected project."),
                TaskKind.Task, [], runner),
            new TaskRunHandler("tests_run", new("test.run", "Run configured tests in the selected project."),
                TaskKind.Test, [], runner),
            new TaskRunHandler("builds_run", new("build.run", "Run a configured build in the selected project."),
                TaskKind.Build, [], runner),
            new LogReadHandler(runner),
            new GitChangesHandler(git, changes),
            new GitChangeHandler(git, changes),
            new WslListRequest(wsl),
            new WslOpenRequest(wsl),
            new PcStatusRequest(() => null, TimeProvider.System),
            new ServersStatusRequest(LocalServers.Empty),
            new SlotsListRequest(new ActionRegistry(), [], [], []),
            new AgentListHandler(agents),
            new AgentSavedHandler(saved),
            new AgentResumeHandler(saved),
            new AgentPromptHandler(agents),
            new AgentEventsHandler(agents),
            new AgentChangesHandler(agents),
            new AgentChangeHandler(agents),
            new AgentStateHandler(agents),
            new AgentCancelHandler(agents),
            new AgentSessionsHandler(agents),
            new AgentCloseHandler(agents),
            new AgentNoticesHandler(agents, () => false),
            new AgentApprovalHandler(agents),
            new AgentAnswerHandler(agents)
        ];
        // A new request type must be added above, or its permission would go unchecked.
        AssertCoversEvery<IDevRequest>(requests);
        return new DevRequests(requests);
    }

    private static ActionRegistry Registry(IReadOnlyList<Macro> macros, ICollection<string> warnings) =>
        ActionRegistry.CreateDemo(
            sendShortcut: _ => true,
            startApplication: _ => true,
            targets: Enumerable.Range(1, 4)
                .Select(slot => new LaunchTarget(slot, $@"C:\target{slot}", TargetKind.Folder)).ToArray(),
            openTarget: _ => true,
            scripts: Enumerable.Range(1, 4).Select(slot =>
                new AuthorizedScript(slot, $@"C:\script{slot}.ps1", new string('0', 64), ScriptKind.PowerShell)).ToArray(),
            runScript: _ => new ActionOutcome("Not run."),
            macros: macros,
            macroRunner: new MacroRunner(_ => Task.CompletedTask, _ => { }),
            warnings: warnings,
            sendMediaKey: _ => true,
            runPcKey: _ => new ActionOutcome("Not run."));

    private static void AssertCoversEvery<T>(IEnumerable<T> instances) where T : class =>
        Assert.Empty(typeof(DevRequests).Assembly.GetTypes()
            .Where(type => type is { IsAbstract: false, IsInterface: false } && typeof(T).IsAssignableFrom(type))
            .Except(instances.Select(instance => instance.GetType())));

    /// <summary>The first column of the section's table must name each registered ID once, and nothing else.</summary>
    private static void AssertSameRows(IEnumerable<string> registered, string section) =>
        Assert.Equal(registered.Order(StringComparer.Ordinal),
            TableRow().Matches(section).Select(match => match.Groups[1].Value).Order(StringComparer.Ordinal));

    private static string Section(string document, string heading)
    {
        int start = document.IndexOf($"\n## {heading}\n", StringComparison.Ordinal);
        Assert.True(start >= 0, $"Missing section: {heading}");
        int end = document.IndexOf("\n## ", start + 1, StringComparison.Ordinal);
        return end < 0 ? document[start..] : document[start..end];
    }

    /// <summary>The first JSON block of each "## name.json" section of the configuration reference.</summary>
    private static Dictionary<string, string> Examples() =>
        ExampleBlock().Matches(Document("configuration.md"))
            .ToDictionary(match => match.Groups[1].Value, match => match.Groups[2].Value, StringComparer.Ordinal);

    private string Example(string name) => Write(name, Examples()[name]);

    private string Write(string name, string json)
    {
        string path = Path.Combine(folder, name);
        File.WriteAllText(path, json);
        return path;
    }

    private static string Document(string name)
    {
        for (var parent = new DirectoryInfo(AppContext.BaseDirectory); parent is not null; parent = parent.Parent)
        {
            string path = Path.Combine(parent.FullName, "docs", name);
            if (File.Exists(path)) return File.ReadAllText(path).ReplaceLineEndings("\n");
        }
        throw new FileNotFoundException($"docs/{name} was not found above the test folder.");
    }

    [GeneratedRegex(@"^\| `([a-z]+\.[a-z0-9]+)(?: <id>)?` \|", RegexOptions.Multiline)]
    private static partial Regex TableRow();

    // The lookahead keeps a section without an example from taking the next section's block.
    [GeneratedRegex(@"^## ([a-z-]+\.json)\n(?:(?!^## ).*\n)*?```json\n((?:(?!```).*\n)*)```", RegexOptions.Multiline)]
    private static partial Regex ExampleBlock();
}
