using System.Diagnostics;
using System.Net;
using ShieldBreaker.Host.Commands;

namespace ShieldBreaker.Host;

/// <summary>What acts on this PC. Every default is the real one, so only a test replaces a member.</summary>
internal sealed record HostDevices
{
    public Func<KeyboardShortcut, bool> SendShortcut { get; init; } = KeyboardShortcuts.TrySend;
    public Func<MediaKey, bool> SendMediaKey { get; init; } = MediaKeys.TrySend;
    public Func<DesktopApplication, bool> StartApplication { get; init; } = ApplicationLaunch.TryStart;
    public Func<LaunchTarget, bool> OpenTarget { get; init; } = TargetLaunch.TryOpen;
    public Func<ProcessStartInfo, Task<int>?> StartScript { get; init; } = ScriptLaunch.Start;
    public MacroEnvironment MacroConditions { get; init; } = MacroEnvironment.System;
    public Func<string?> Foreground { get; init; } = ForegroundWindow.ProcessName;
    public Func<DockerEngine> Docker { get; init; } = DockerEngine.Local;
    public Func<WslDistributions> Wsl { get; init; } = WslDistributions.ForThisPc;
    public Func<VsCodeOpen> VsCode { get; init; } = VsCodeOpen.CreateForWindows;
    public Func<Func<Workspace, GitResult>> Git { get; init; } = () => GitStatus.FromPath().Read;
    public InputDevice Input { get; init; } = InputDevice.Windows;
    public ProgramDevice Programs { get; init; } = ProgramDevice.Windows;
    public PowerDevice Power { get; init; } = PowerDevice.Windows;
    public Func<int?, bool?, AudioVolume?> Audio { get; init; } = CoreAudio.Apply;
    public Func<PcReading?> PcStatus { get; init; } = PcReading.FromWindows;
    public Func<IGitChanges> GitChanges { get; init; } = GitDiff.FromPath;

    // Add one adapter per line.
    public Func<IAgentAdapter[]> Agents { get; init; } = () =>
    [
        new CodexAdapter(AgentProcess.Start),
        new ClaudeCodeAdapter(AgentProcess.Start, new ClaudeSessionStore(ClaudeSessionStore.DefaultPath())),
    ];
}

/// <summary>
/// Puts the Host together from the owner's configuration folder. Dispose it after the server, so an exit also stops
/// the agents and then a running process tree.
/// </summary>
internal sealed class HostServices : IDisposable
{
    private readonly TextWriter output;
    private readonly HostDevices devices;
    private readonly bool paired;
    private readonly ActionRegistry registry;
    private readonly List<string> macroWarnings;
    private readonly TargetConfiguration? targets;
    private readonly ScriptConfiguration? scripts;
    private readonly ProfileConfiguration? profiles;
    private readonly WorkspaceRegistry workspaces;
    private readonly Func<Workspace, GitResult>? gitStatus;
    private readonly IReadOnlyList<WorkspaceTask> tasks;
    private readonly TaskRunner taskRunner;
    private readonly LocalServers servers;
    private readonly AgentHub agents;
    private readonly RemoteInput input;
    private readonly PcKeys pcKeys;
    private readonly DevRequests dev;
    private readonly GrantAsks asks;
    private readonly ScreenDesk screen;
    // Made with the first paired listener.
    private SharedSession? shared;

    internal HostServices(string folder, TextWriter output, bool paired, HostDevices? devices = null)
    {
        this.output = output;
        this.paired = paired;
        var pc = this.devices = devices ?? new HostDevices();
        string File(string name) => Path.Combine(folder, name);
        bool windows = OperatingSystem.IsWindows();
        var macros = windows ? MacroLaunch.Load(File(MacroLaunch.FileName)) : null;
        macroWarnings = new List<string>(macros?.Warnings ?? []);
        scripts = windows ? ScriptLaunch.Load(File(ScriptLaunch.FileName)) : null;
        var scriptRunner = windows
            ? new ScriptRunner(Environment.SystemDirectory, pc.StartScript, line => output.WriteLine(line))
            : null;
        input = new RemoteInput(pc.Input, TimeProvider.System, () => asks?.Current is not null);
        pcKeys = new PcKeys(pc.Power, input, TimeProvider.System, line => output.WriteLine(line));
        targets = windows ? TargetLaunch.Load(File(TargetLaunch.FileName), TargetLaunch.Probe,
            Environment.GetEnvironmentVariable("PATHEXT")) : null;
        registry = ActionRegistry.CreateDemo(windows ? pc.SendShortcut : null,
            windows ? pc.StartApplication : null, targets?.Targets, windows ? pc.OpenTarget : null,
            scripts?.Scripts, scriptRunner is null ? null : scriptRunner.Run,
            macros?.Macros, macros is null ? null
                : new MacroRunner(span => Task.Delay(span), line => output.WriteLine(line), pc.MacroConditions),
            macroWarnings, sendMediaKey: windows ? pc.SendMediaKey : null, runPcKey: windows ? pcKeys.Run : null);
        profiles = paired ? ContextualProfiles.Load(File(ContextualProfiles.FileName)) : null;
        foreach (var warning in profiles?.Warnings ?? []) output.WriteLine(warning);
        if (profiles is { Profiles.Count: > 0 })
            output.WriteLine($"Profile rules loaded: {profiles.Profiles.Count}.");
        var configured = windows
            ? WorkspaceRegistry.Load(File(WorkspaceRegistry.FileName), Directory.Exists) : null;
        foreach (var warning in configured?.Warnings ?? []) output.WriteLine(warning);
        workspaces = configured?.Registry ?? WorkspaceRegistry.Empty;
        if (workspaces.All.Count > 0)
            output.WriteLine($"Workspaces loaded: {workspaces.All.Count}.");
        gitStatus = paired ? pc.Git() : null;
        var taskConfiguration = windows
            ? TaskLaunch.Load(File(TaskLaunch.FileName), workspaces, System.IO.File.Exists) : null;
        foreach (var warning in taskConfiguration?.Warnings ?? []) output.WriteLine(warning);
        tasks = taskConfiguration?.Tasks ?? [];
        if (tasks.Count > 0) output.WriteLine($"Tasks loaded: {tasks.Count}.");
        taskRunner = new TaskRunner(Environment.SystemDirectory, line => output.WriteLine(line));
        var localServers = windows ? LocalServers.Load(File(LocalServers.FileName)) : null;
        foreach (var warning in localServers?.Warnings ?? []) output.WriteLine(warning);
        servers = localServers?.Servers ?? LocalServers.Empty;
        if (servers.All.Count > 0) output.WriteLine($"Local servers loaded: {servers.All.Count}.");
        var agentConfiguration = windows
            ? AgentConfiguration.Load(File(AgentConfiguration.FileName), System.IO.File.Exists) : null;
        foreach (var warning in agentConfiguration?.Warnings ?? []) output.WriteLine(warning);
        // The hub is created before the grants, so it reads them through this field when an agent asks.
        agents = new AgentHub(agentConfiguration?.Agents ?? [], pc.Agents(), line => output.WriteLine(line),
            mayApprove: () => dev?.IsAllowed(AgentPermissions.Approve.Id) == true);
        if (agents.Agents.Count > 0) output.WriteLine($"Agents loaded: {agents.Agents.Count}.");
        var savedAgents = new AgentSavedSessions(agents);
        // Developer requests from the tablet. Add one handler per line.
        var docker = pc.Docker();
        var listedContainers = new DockerListed();
        var wsl = pc.Wsl();
        var gitChanges = pc.GitChanges();
        var listedChanges = new GitListed();
        var programs = new StartPrograms(pc.Programs, TimeProvider.System, line => output.WriteLine(line),
            Environment.ProcessPath);
        dev = new DevRequests(
            new AudioStateRequest(pc.Audio),
            new AudioSetRequest(pc.Audio),
            new GrantAskRequest(() => asks!),
            new InputPointerHandler(input),
            new InputTextHandler(input),
            new InputKeyHandler(input),
            new ProgramsListHandler(programs),
            new ProgramsOpenHandler(programs, pc.Input.Locked),
            new ScreenGetHandler(() => screen!),
            new ScreenOpenHandler(() => screen!, programs, pc.Input.Locked),
            pc.VsCode(),
            new DockerListRequest(docker, listedContainers),
            new DockerControlRequest(docker, listedContainers, output),
            new TaskListHandler(tasks, taskRunner),
            new TaskRunHandler("tasks_run", new("task.run", "Run a configured task in the selected project."),
                TaskKind.Task, tasks, taskRunner),
            new TaskRunHandler("tests_run", new("test.run", "Run configured tests in the selected project."),
                TaskKind.Test, tasks, taskRunner),
            new TaskRunHandler("builds_run", new("build.run", "Run a configured build in the selected project."),
                TaskKind.Build, tasks, taskRunner),
            new LogReadHandler(taskRunner),
            new GitChangesHandler(gitChanges, listedChanges),
            new GitChangeHandler(gitChanges, listedChanges),
            new WslListRequest(wsl),
            new WslOpenRequest(wsl),
            new PcStatusRequest(pc.PcStatus, TimeProvider.System),
            new ServersStatusRequest(servers),
            new SlotsListRequest(registry, targets?.Targets ?? [], scripts?.Scripts ?? [], macros?.Macros ?? []),
            new AgentListHandler(agents),
            new AgentSavedHandler(savedAgents),
            new AgentResumeHandler(savedAgents),
            new AgentPromptHandler(agents),
            new AgentEventsHandler(agents),
            new AgentChangesHandler(agents),
            new AgentChangeHandler(agents),
            new AgentStateHandler(agents),
            new AgentCancelHandler(agents),
            new AgentSessionsHandler(agents),
            new AgentCloseHandler(agents),
            new AgentNoticesHandler(agents, () => dev?.IsAllowed(AgentPermissions.Read.Id) == true),
            new AgentApprovalHandler(agents),
            new AgentAnswerHandler(agents));
        Grants = new HostGrants(registry, dev);
        asks = new GrantAsks(Grants, dev.Types, pc.Input.Locked, TimeProvider.System, output);
        var slotNames = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var target in targets?.Targets ?? []) slotNames[TargetLaunch.Id(target.Slot)] = SlotNames.Of(target);
        foreach (var script in scripts?.Scripts ?? []) slotNames[ScriptLaunch.Id(script.Slot)] = SlotNames.Of(script);
        foreach (var macro in macros?.Macros ?? []) slotNames[MacroLaunch.Id(macro.Slot)] = SlotNames.Of(macro);
        // Reading the screen changes no grant. The program loads the saved grants after this.
        screen = new ScreenDesk(folder, Grants, registry, dev, programs, slotNames,
            (macros?.Macros ?? []).ToDictionary(macro => MacroLaunch.Id(macro.Slot),
                macro => (IReadOnlyList<string>)[.. macro.Actions.Distinct(StringComparer.Ordinal)]),
            line => output.WriteLine(line));
    }

    internal DevRequests Requests => dev;

    internal HostGrants Grants { get; }

    /// <summary>What the tablet shows.</summary>
    internal IScreenDesk Screen => screen;

    /// <summary>The questions of the tablet that the person at the PC answers.</summary>
    internal GrantAsks Asks => asks;

    /// <summary>Running work that an exit of the Host would end: a task, or an agent in a turn.</summary>
    internal bool HasRunningWork => taskRunner.Latest is { State: RunState.Running } ||
        agents.Sessions().Any(session => session.Snapshot.State is
            AgentState.Starting or AgentState.Working or AgentState.Waiting);

    /// <summary>Paired listeners of one Host share their session, over USB and Wi-Fi.</summary>
    internal ProbeServer CreateServer(HostRuntime runtime, Pairing? pairing, IPAddress? wifi,
        int port = ProbeServer.DefaultPort)
    {
        Func<string?> activeProfile = () => profiles?.Profiles.Resolve(devices.Foreground);
        return new(output, port, pairing: pairing, wifiAddress: wifi, runtime: runtime, actions: registry,
            activeProfile: activeProfile, workspaces: workspaces, gitStatus: gitStatus, dev: dev, sessionClosed: asks.End,
            // The program opens USB and Wi-Fi from two tasks, and both must get the same object.
            session: pairing is null ? null : LazyInitializer.EnsureInitialized(ref shared,
                () => new SharedSession(new ProbeProtocol(registry, activeProfile, gitStatus, dev))));
    }

    /// <summary>Prints what the tablet may be granted, then returns the console commands.</summary>
    internal CommandDispatcher CreateCommands(HostRuntime runtime, Func<ConnectionState> connection)
    {
        var commands = new HostCommands(runtime, connection);
        if (paired)
            output.WriteLine("Actions are available to the paired tablet after explicit grants. All start blocked.");
        ReportConfiguration();
        return new CommandDispatcher(commands, new WindowCommands(devices.Foreground, Thread.Sleep, output.WriteLine),
            new ActionCommands(registry), new WorkspaceCommands(workspaces, Directory.Exists), new DevCommands(dev),
            new TaskCommands(tasks, taskRunner), new ServerCommands(servers), new AgentCommands(agents));
    }

    /// <summary>Prints the configured slots and why an entry was skipped.</summary>
    internal void ReportConfiguration()
    {
        if (targets is not null)
        {
            foreach (var warning in targets.Warnings) output.WriteLine(warning);
            if (targets.Targets.Count > 0) output.WriteLine($"Launch targets loaded: {targets.Targets.Count}.");
        }
        if (scripts is not null)
        {
            foreach (var warning in scripts.Warnings) output.WriteLine(warning);
            if (scripts.Scripts.Count > 0) output.WriteLine($"Authorized scripts loaded: {scripts.Scripts.Count}.");
        }
        foreach (var warning in macroWarnings) output.WriteLine(warning);
        int macroCount = registry.List().Count(action => MacroLaunch.IsId(action.Id));
        if (macroCount > 0) output.WriteLine($"Macros loaded: {macroCount}.");
    }

    public void Dispose()
    {
        pcKeys.Dispose();
        input.Dispose();
        try
        {
            agents.Dispose();
        }
        finally
        {
            taskRunner.Dispose();
        }
    }
}
