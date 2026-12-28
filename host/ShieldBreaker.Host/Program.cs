using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using ShieldBreaker.Host;
using ShieldBreaker.Host.Commands;

IPAddress? wifi = null;
if (args is ["--wifi", var localAddress] && ProbeServer.IsPrivateAddress(localAddress))
{
    wifi = IPAddress.Parse(localAddress);
}
else if (args is not ([] or ["--usb"] or ["--pair"] or ["--auth"] or ["--forget"]))
{
    Console.Error.WriteLine("Usage: ShieldBreaker.Host [--usb | --pair | --auth | --forget | --wifi <private PC IPv4>]");
    return 2;
}

var runtime = new HostRuntime(TimeProvider.System);

try
{
    Pairing? identity = null;
    bool needsStore = wifi is not null || args is ["--pair"] or ["--auth"] or ["--forget"];
    using var pairingLock = needsStore ? AcquirePairingLock() : null;
    if (needsStore)
    {
        if (!OperatingSystem.IsWindows()) return 2;
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ShieldBreaker", "USB");
        var store = new PairingStore(directory);
        if (args is ["--forget"])
        {
            store.Forget();
            Console.WriteLine("Local USB pairing removed.");
            return 0;
        }
        if (args is ["--pair"])
        {
            using var enrolled = store.Enroll(Console.ReadLine());
            Console.WriteLine(enrolled.HostPin);
            return 0;
        }
        identity = store.Load();
    }
    using var pairing = identity;
    bool windows = OperatingSystem.IsWindows();
    var macros = windows ? MacroLaunch.Load(MacroLaunch.DefaultPath()) : null;
    var macroWarnings = new List<string>(macros?.Warnings ?? []);
    var scripts = windows ? ScriptLaunch.Load(ScriptLaunch.DefaultPath()) : null;
    var scriptRunner = ScriptRunner.CreateForWindows(Console.Out);
    var targets = windows ? TargetLaunch.Load(TargetLaunch.DefaultPath(), TargetLaunch.Probe,
        Environment.GetEnvironmentVariable("PATHEXT")) : null;
    var registry = ActionRegistry.CreateDemo(windows ? KeyboardShortcuts.TrySend : null,
        windows ? ApplicationLaunch.TryStart : null, targets?.Targets, windows ? TargetLaunch.TryOpen : null,
        scripts?.Scripts, scriptRunner is null ? null : scriptRunner.Run,
        macros?.Macros, macros is null ? null : MacroRunner.CreateDefault(Console.Out), macroWarnings,
        sendMediaKey: windows ? MediaKeys.TrySend : null);
    var profiles = pairing is null ? null : ContextualProfiles.Load(ContextualProfiles.DefaultPath());
    foreach (var warning in profiles?.Warnings ?? []) Console.WriteLine(warning);
    if (profiles is { Profiles.Count: > 0 })
        Console.WriteLine($"Profile rules loaded: {profiles.Profiles.Count}.");
    var workspaces = windows ? WorkspaceRegistry.Load(WorkspaceRegistry.DefaultPath(), Directory.Exists) : null;
    foreach (var warning in workspaces?.Warnings ?? []) Console.WriteLine(warning);
    var workspaceRegistry = workspaces?.Registry ?? WorkspaceRegistry.Empty;
    if (workspaceRegistry.All.Count > 0)
        Console.WriteLine($"Workspaces loaded: {workspaceRegistry.All.Count}. See workspace.list.");
    var git = pairing is null ? null : GitStatus.FromPath();
    var taskConfiguration = windows ? TaskLaunch.Load(TaskLaunch.DefaultPath(), workspaceRegistry, File.Exists) : null;
    foreach (var warning in taskConfiguration?.Warnings ?? []) Console.WriteLine(warning);
    var tasks = taskConfiguration?.Tasks ?? [];
    if (tasks.Count > 0) Console.WriteLine($"Tasks loaded: {tasks.Count}. See task.list.");
    // Disposed after the server, so an exit also stops a running process tree.
    using var taskRunner = new TaskRunner(Environment.SystemDirectory, line => Console.WriteLine(line));
    var localServers = windows ? LocalServers.Load(LocalServers.DefaultPath()) : null;
    foreach (var warning in localServers?.Warnings ?? []) Console.WriteLine(warning);
    var servers = localServers?.Servers ?? LocalServers.Empty;
    if (servers.All.Count > 0) Console.WriteLine($"Local servers loaded: {servers.All.Count}. See server.list.");
    var agentConfiguration = windows ? AgentConfiguration.Load(AgentConfiguration.DefaultPath(), File.Exists) : null;
    foreach (var warning in agentConfiguration?.Warnings ?? []) Console.WriteLine(warning);
    // Add one adapter per line.
    IAgentAdapter[] agentAdapters =
    [
        new CodexAdapter(AgentProcess.Start),
        new ClaudeCodeAdapter(AgentProcess.Start, new ClaudeSessionStore(ClaudeSessionStore.DefaultPath())),
    ];
    // The hub is created before the grants, so it reads them through this variable when an agent asks.
    DevRequests? dev = null;
    using var agents = new AgentHub(agentConfiguration?.Agents ?? [], agentAdapters, line => Console.WriteLine(line),
        mayApprove: () => dev?.IsAllowed(AgentPermissions.Approve.Id) == true);
    if (agents.Agents.Count > 0) Console.WriteLine($"Agents loaded: {agents.Agents.Count}. See agent.list.");
    var savedAgents = new AgentSavedSessions(agents);
    // Developer requests from the tablet. Add one handler per line.
    var docker = DockerEngine.Local();
    var listedContainers = new DockerListed();
    var wsl = WslDistributions.ForThisPc();
    dev = new DevRequests(
        VsCodeOpen.CreateForWindows(),
        new DockerListRequest(docker, listedContainers),
        new DockerControlRequest(docker, listedContainers, Console.Out),
        new TaskListHandler(tasks, taskRunner),
        new TaskRunHandler("tasks_run", new("task.run", "Run a configured task in the selected project."),
            TaskKind.Task, tasks, taskRunner),
        new TaskRunHandler("tests_run", new("test.run", "Run configured tests in the selected project."),
            TaskKind.Test, tasks, taskRunner),
        new TaskRunHandler("builds_run", new("build.run", "Run a configured build in the selected project."),
            TaskKind.Build, tasks, taskRunner),
        new LogReadHandler(taskRunner),
        new WslListRequest(wsl),
        new WslOpenRequest(wsl),
        new ServersStatusRequest(servers),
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
    await using var server = args.Length == 0 ? null :
        new ProbeServer(Console.Out, pairing: pairing, wifiAddress: wifi, runtime: runtime, actions: registry,
            activeProfile: () => profiles?.Profiles.Resolve(ForegroundWindow.ProcessName), workspaces: workspaceRegistry,
            gitStatus: git is null ? null : git.Read, dev: dev);
    if (server is not null)
    {
        Console.WriteLine(wifi is not null ? $"Authenticated Wi-Fi ready on {wifi}:{server.Port}."
            : pairing is null ? $"USB test ready on 127.0.0.1:{server.Port}."
            : $"Authenticated USB ready on 127.0.0.1:{server.Port}.");
    }
    var commands = new HostCommands(runtime, () => server?.State ?? ConnectionState.Off);
    if (pairing is not null)
        Console.WriteLine("Actions are available to the paired tablet after explicit grants. All start blocked.");
    if (targets is not null)
    {
        foreach (var warning in targets.Warnings) Console.WriteLine(warning);
        if (targets.Targets.Count > 0) Console.WriteLine($"Launch targets loaded: {targets.Targets.Count}. See action.list.");
    }
    if (scripts is not null)
    {
        foreach (var warning in scripts.Warnings) Console.WriteLine(warning);
        if (scripts.Scripts.Count > 0) Console.WriteLine($"Authorized scripts loaded: {scripts.Scripts.Count}. See action.list.");
    }
    foreach (var warning in macroWarnings) Console.WriteLine(warning);
    int macroCount = registry.List().Count(action => MacroLaunch.IsId(action.Id));
    if (macroCount > 0) Console.WriteLine($"Macros loaded: {macroCount}. See action.list.");
    var actions = new ActionCommands(registry);
    var session = new ConsoleSession(new CommandDispatcher(commands, WindowCommands.CreateDefault(Console.Out), actions,
        new WorkspaceCommands(workspaceRegistry, Directory.Exists), new DevCommands(dev),
        new TaskCommands(tasks, taskRunner), new ServerCommands(servers), new AgentCommands(agents)), runtime);
    session.Run(Console.In, Console.Out, showPrompt: !Console.IsInputRedirected && !Console.IsOutputRedirected);
    return 0;
}
catch (SocketException ex)
{
    Console.Error.WriteLine($"Connection test unavailable: {ex.SocketErrorCode}.");
    return 1;
}
catch (IOException)
{
    Console.Error.WriteLine("I/O failed. Check the pairing record and console.");
    return 1;
}
catch (Exception error) when (error is CryptographicException or JsonException or InvalidDataException
    or FormatException or UnauthorizedAccessException or ArgumentException)
{
    Console.Error.WriteLine("Pairing unavailable. Check the local keys and pairing record.");
    return 1;
}

static FileStream AcquirePairingLock()
{
    var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ShieldBreaker", "USB");
    Directory.CreateDirectory(directory);
    return File.Open(Path.Combine(directory, "pairing.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
}
