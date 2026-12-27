using System.Text;
using System.Text.Json.Nodes;
using ShieldBreaker.Host.Commands;

namespace ShieldBreaker.Host.Tests;

public sealed class TaskRequestsTests : IDisposable
{
    private sealed class Clock : TimeProvider
    {
        internal long Seconds;
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => Seconds;
    }

    private readonly string folder = Directory.CreateTempSubdirectory("shield task requests ").FullName;
    private readonly Clock clock = new();
    private readonly TaskRunner runner;
    private readonly Workspace project;
    private readonly Workspace other;
    private readonly List<WorkspaceTask> tasks = [];
    private bool available = true;
    private readonly ProjectSelection projects;
    private readonly DevRequests dev;
    private readonly ProbeProtocol protocol;

    public TaskRequestsTests()
    {
        project = new("ShieldBreaker", folder);
        other = new("Other", Path.Combine(folder, "other"));
        projects = new(new WorkspaceRegistry([project, other]), _ => available);
        runner = new(Environment.SystemDirectory, _ => { }, clock: clock);
        dev = new(new TaskListHandler(tasks, runner), new TaskRunHandler("tasks_run",
            new("task.run", "Run a configured task in the selected project."), TaskKind.Task, tasks, runner),
            new TaskRunHandler("tests_run", new("test.run", "Run configured tests in the selected project."), TaskKind.Test, tasks, runner),
            new TaskRunHandler("builds_run", new("build.run", "Run a configured build in the selected project."), TaskKind.Build, tasks, runner));
        protocol = new(dev: dev);
    }

    public void Dispose()
    {
        runner.Dispose();
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                Directory.Delete(folder, recursive: true);
                return;
            }
            catch (Exception error) when (attempt < 50 && error is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(100);
            }
        }
    }

    private WorkspaceTask Add(string name, string body, string? workspace = null, TaskKind kind = TaskKind.Task)
    {
        string path = Path.Combine(folder, $"script{tasks.Count}.cmd");
        File.WriteAllText(path, "@echo off\r\n" + body + "\r\n");
        var task = new WorkspaceTask(workspace ?? project.Name, name, kind, path, []);
        tasks.Add(task);
        return task;
    }

    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, name + ".json"));

    private static byte[] Request(string type, string extra = "") => Encoding.UTF8.GetBytes(
        $"{{\"version\":1,\"type\":\"{type}\",\"requestId\":\"6d2f8b14-9c3a-4e57-b0d8-1a4c7e92f563\"{extra}}}");

    private ProbeProtocol.Reply? Raw(byte[] request) => protocol.Respond(request, authenticated: true,
        session: new HostSnapshot(false, 1), projects: projects);

    private JsonNode Send(byte[] request)
    {
        var reply = Raw(request);
        Assert.NotNull(reply);
        Assert.True(reply.KeepOpen);
        Assert.DoesNotContain("script0", Encoding.UTF8.GetString(reply.Body));
        Assert.DoesNotContain("shield task requests", Encoding.UTF8.GetString(reply.Body));
        return JsonNode.Parse(reply.Body)!;
    }

    private string Status(byte[] request) => Send(request)["status"]!.GetValue<string>();

    private string Run(string name) => Status(Request("tasks_run", $",\"task\":\"{name}\""));

    private async Task Finish() => await runner.Completion.WaitAsync(TimeSpan.FromSeconds(30));

    [Fact]
    public async Task FixturesMatchTheRepliesAndRunNeedsItsGrant()
    {
        Add("Lint", "exit /b 1");
        Assert.Equal("blocked", Status(Fixture("tasks_run")));
        Assert.Equal("no_project", Status(Fixture("tasks_list")));
        projects.Describe(true, project.Name);
        Assert.Null(runner.Latest);
        Assert.Null(Send(Fixture("tasks_list"))["data"]!["last"]);

        var console = new CommandDispatcher(new DevCommands(dev));
        Assert.Contains("task.run [blocked] Run a configured task in the selected project.", console.Dispatch("dev.list").Message);
        console.Dispatch("dev.allow task.run");
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Fixture("tasks_run_ack")), Send(Fixture("tasks_run"))));
        clock.Seconds = 12;
        await Finish();
        clock.Seconds = 100;
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Fixture("tasks_list_ack")), Send(Fixture("tasks_list"))));

        console.Dispatch("dev.revoke task.run");
        Assert.Equal("blocked", Run("Lint"));
    }

    [Fact]
    public async Task OnlyTasksOfTheSelectedProjectRunOrAppear()
    {
        dev.SetAllowed("task.run", true);
        Add("Mine", "ping -n 20 127.0.0.1 >nul");
        Add("Theirs", "exit /b 0", other.Name);
        Assert.Equal("no_project", Run("Mine"));
        projects.Describe(true, project.Name);
        Assert.Equal("not_found", Run("Theirs"));
        Assert.Equal("not_found", Run("Absent"));
        var listed = Send(Request("tasks_list"))["data"]!;
        Assert.Equal("Mine", Assert.Single(listed["tasks"]!.AsArray())!["name"]!.GetValue<string>());

        Assert.Equal("started", Run("mine"));
        Assert.Equal("busy", Run("Mine"));
        clock.Seconds = 5;
        var running = Send(Request("tasks_list"))["data"]!["last"]!;
        Assert.Equal(("running", 5), (running["state"]!.GetValue<string>(), running["seconds"]!.GetValue<int>()));
        Assert.Null(running["exitCode"]);

        projects.Describe(true, other.Name);
        Assert.Null(Send(Request("tasks_list"))["data"]!["last"]);
        Assert.Equal("busy", Run("Theirs"));
        runner.Stop();
        await Finish();
        projects.Describe(true, project.Name);
        Assert.Equal("stopped", Send(Request("tasks_list"))["data"]!["last"]!["state"]!.GetValue<string>());

        available = false;
        Assert.Equal("no_project", Run("Mine"));
        Assert.Equal("no_project", Status(Request("tasks_list")));
    }

    [Theory]
    [InlineData("tests_run", "test.run", "test", "Unit")]
    [InlineData("builds_run", "build.run", "build", "Release")]
    public async Task EachKindHasItsOwnRequestAndGrant(string type, string grant, string kind, string name)
    {
        Add(name, "exit /b 0", kind: Enum.Parse<TaskKind>(kind, ignoreCase: true));
        Add("Plain", "exit /b 0");
        projects.Describe(true, project.Name);
        dev.SetAllowed("task.run", true);
        Assert.Equal("blocked", Status(Fixture(type)));
        Assert.Equal("not_found", Run(name));
        dev.SetAllowed("task.run", false);
        dev.SetAllowed(grant, true);
        Assert.Equal("blocked", Run("Plain"));
        Assert.Equal("not_found", Status(Request(type, ",\"task\":\"Plain\"")));
        Assert.Null(runner.Latest);

        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Fixture(type + "_ack")), Send(Fixture(type))));
        await Finish();
        var data = Send(Request("tasks_list"))["data"]!;
        Assert.Equal([kind, "task"], data["tasks"]!.AsArray().Select(task => task!["kind"]!.GetValue<string>()));
        Assert.Equal(kind, data["last"]!["kind"]!.GetValue<string>());
        Assert.Equal("succeeded", data["last"]!["state"]!.GetValue<string>());
    }

    [Fact]
    public void AProgramThatDisappearedReportsFailed()
    {
        dev.SetAllowed("task.run", true);
        File.Delete(Add("Gone", "exit /b 0").Program);
        projects.Describe(true, project.Name);
        var reply = Raw(Request("tasks_run", ",\"task\":\"Gone\""))!;
        Assert.Equal("Tablet tasks_run: could not start Gone in ShieldBreaker.", reply.LogMessage);
        Assert.Contains("\"status\":\"failed\"", Encoding.UTF8.GetString(reply.Body));
        Assert.Null(runner.Latest);
    }

    [Theory]
    [InlineData("tasks_run", "")]
    [InlineData("tasks_run", ",\"task\":1")]
    [InlineData("tasks_run", ",\"task\":null")]
    [InlineData("tasks_run", ",\"task\":\"\"")]
    [InlineData("tasks_run", ",\"task\":\"a|b\"")]
    [InlineData("tasks_run", ",\"task\":\"Lint\",\"args\":\"-x\"")]
    [InlineData("tasks_run", ",\"program\":\"cmd.exe\"")]
    [InlineData("tasks_run", ",\"task\":\"Lint\",\"task\":\"Lint\"")]
    [InlineData("tasks_list", ",\"task\":\"Lint\"")]
    public void MalformedRequestsCloseTheConnection(string type, string extra)
    {
        dev.SetAllowed("task.run", true);
        Add("Lint", "exit /b 0");
        projects.Describe(true, project.Name);
        Assert.Null(Raw(Request(type, extra)));
        Assert.Null(runner.Latest);
    }

    [Fact]
    public async Task TheLargestListFitsItsFrame()
    {
        string name = new('漢', WorkspaceRegistry.MaxNameLength - 1);
        var wide = new Workspace(name + "語", folder);
        var selection = new ProjectSelection(new WorkspaceRegistry([wide]), _ => true);
        selection.Describe(true, wide.Name);
        for (int i = 0; i < TaskLaunch.MaxTasksPerWorkspace; i++)
            Add(name + (char)('一' + i), "exit /b -2147483648", wide.Name);
        Assert.Equal(RunStart.Started, runner.Start(tasks[0], folder));
        await Finish();
        clock.Seconds = 0;
        var reply = protocol.Respond(Request("tasks_list"), authenticated: true, session: new HostSnapshot(false, 1),
            projects: selection)!;
        Assert.Equal(TaskLaunch.MaxTasksPerWorkspace,
            JsonNode.Parse(reply.Body)!["data"]!["tasks"]!.AsArray().Count);
        Assert.InRange(reply.Body.Length, ProbeProtocol.MaxBytes + 1, TaskListHandler.ReplyBytes);
    }
}
