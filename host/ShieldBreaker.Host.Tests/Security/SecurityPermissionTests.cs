using System.Net.Http;

namespace ShieldBreaker.Host.Tests.Security;

/// <summary>The list of everything the tablet can ask for, and what each one needs.</summary>
public sealed class SecurityPermissionTests
{
    // A new request type must be added here with its grant. The ones without one report names from the
    // owner's own files or the screen that the owner made, or only ask. agent_notices checks agent.read itself and then
    // reports nothing.
    private static readonly Dictionary<string, string?> Expected = new()
    {
        ["agent_answer"] = "agent.approve",
        ["agent_approval"] = "agent.read",
        ["agent_cancel"] = "agent.cancel",
        ["agent_change"] = "agent.read",
        ["agent_changes"] = "agent.read",
        ["agent_close"] = "agent.cancel",
        ["agent_events"] = "agent.read",
        ["agent_notices"] = null,
        ["agent_prompt"] = "agent.prompt",
        ["agent_resume"] = "agent.prompt",
        ["agent_saved"] = "agent.read",
        ["agent_sessions"] = "agent.read",
        ["agent_state"] = "agent.read",
        ["agents_list"] = "agent.read",
        ["audio_set"] = "media.level",
        ["audio_state"] = "media.level",
        ["builds_run"] = "build.run",
        ["docker_control"] = "docker.control",
        ["docker_list"] = "docker.read",
        ["git_change"] = "git.diff",
        ["git_changes"] = "git.diff",
        ["grant_ask"] = null,
        ["input_key"] = "input.keyboard",
        ["input_pointer"] = "input.mouse",
        ["input_text"] = "input.keyboard",
        ["logs_read"] = "log.read",
        ["programs_list"] = "app.open",
        ["programs_open"] = "app.open",
        ["pc_status"] = "pc.status",
        ["screen_get"] = null,
        ["screen_open"] = "app.screen",
        ["servers_status"] = null,
        ["slots_list"] = null,
        ["tasks_list"] = null,
        ["tasks_run"] = "task.run",
        ["tests_run"] = "test.run",
        ["vscode_open"] = "vscode.open",
        ["wsl_list"] = "wsl.read",
        ["wsl_open"] = "wsl.open"
    };

    [Fact]
    public void EveryDeveloperRequestIsListedWithTheGrantItNeedsAndStartsBlocked()
    {
        using var agents = new AgentHub([], [], _ => { }, mayApprove: () => false);
        using var runner = new TaskRunner(Environment.SystemDirectory, _ => { });
        var saved = new AgentSavedSessions(agents);
        var docker = new DockerEngine(new HttpClientHandler());
        var listed = new DockerListed();
        var git = new GitDiff(null);
        var changes = new GitListed();
        var input = new RemoteInput(new(_ => 0, _ => false, () => false, () => false, () => false), TimeProvider.System);
        var wsl = new WslDistributions(null, () => throw new InvalidOperationException(),
            (_, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException());
        var programs = new StartPrograms(new(() => throw new InvalidOperationException(),
            _ => throw new InvalidOperationException()), TimeProvider.System, _ => { });
        IDevRequest[] requests =
        [
            new AudioStateRequest((_, _) => throw new InvalidOperationException()),
            new AudioSetRequest((_, _) => throw new InvalidOperationException()),
            new VsCodeOpen([], _ => false, _ => throw new InvalidOperationException()),
            new InputPointerHandler(input),
            new InputTextHandler(input),
            new InputKeyHandler(input),
            new ProgramsListHandler(programs),
            new ProgramsOpenHandler(programs, () => false),
            new GrantAskRequest(() => null!),
            new ScreenGetHandler(() => throw new InvalidOperationException()),
            new ScreenOpenHandler(() => throw new InvalidOperationException(), programs, () => false),
            new SlotsListRequest(new ActionRegistry(), [], [], []),
            new DockerListRequest(docker, listed),
            new DockerControlRequest(docker, listed, TextWriter.Null),
            new TaskListHandler([], runner),
            new TaskRunHandler("tasks_run", new("task.run", "Task."), TaskKind.Task, [], runner),
            new TaskRunHandler("tests_run", new("test.run", "Tests."), TaskKind.Test, [], runner),
            new TaskRunHandler("builds_run", new("build.run", "Build."), TaskKind.Build, [], runner),
            new LogReadHandler(runner),
            new GitChangesHandler(git, changes),
            new GitChangeHandler(git, changes),
            new WslListRequest(wsl),
            new WslOpenRequest(wsl),
            new PcStatusRequest(() => null, TimeProvider.System),
            new ServersStatusRequest(LocalServers.Empty),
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

        var implemented = typeof(IDevRequest).Assembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false } && typeof(IDevRequest).IsAssignableFrom(type));
        Assert.Empty(implemented.Except(requests.Select(request => request.GetType())));
        Assert.Equal(Expected.OrderBy(pair => pair.Key, StringComparer.Ordinal),
            requests.ToDictionary(request => request.Type, request => request.Permission?.Id)
                .OrderBy(pair => pair.Key, StringComparer.Ordinal));

        var dev = new DevRequests(requests);
        Assert.All(dev.Permissions, permission => Assert.False(dev.IsAllowed(permission.Id)));
    }

    [Fact]
    public void EveryActionStartsBlockedAndAGrantDoesNotOutliveTheHost()
    {
        var first = Registry();
        var actions = first.List().ToArray();
        Assert.True(actions.Length > 10);
        Assert.All(actions, action => Assert.False(action.Allowed));
        foreach (var action in actions) Assert.True(first.SetAllowed(action.Id, true));

        // A new run starts from nothing.
        Assert.All(Registry().List(), action => Assert.False(action.Allowed));

        static ActionRegistry Registry() => ActionRegistry.CreateDemo(
            sendShortcut: _ => false, startApplication: _ => false,
            targets: [new LaunchTarget(1, @"C:\Projects", TargetKind.Folder)], openTarget: _ => false,
            scripts: [new AuthorizedScript(1, @"C:\Scripts\x.ps1", new string('A', 64), ScriptKind.PowerShell)],
            runScript: _ => throw new InvalidOperationException(), sendMediaKey: _ => false,
            runPcKey: _ => throw new InvalidOperationException());
    }
}
