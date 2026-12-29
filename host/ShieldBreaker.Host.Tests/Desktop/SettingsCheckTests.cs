using ShieldBreaker.Host.Desktop;

namespace ShieldBreaker.Host.Tests.Desktop;

/// <summary>Each refused value must name its own field.</summary>
public sealed class SettingsCheckTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("sb-check-").FullName;
    private readonly string exe;
    private readonly string batch;

    public SettingsCheckTests()
    {
        exe = Write("tool.exe");
        batch = Write("tool.cmd");
    }

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private string Write(string name)
    {
        string path = Path.Combine(folder, name);
        File.WriteAllText(path, "content");
        return path;
    }

    [Fact]
    public void AProjectNeedsAFreeNameAndAFreeFolder()
    {
        if (!OperatingSystem.IsWindows()) return;
        string other = Directory.CreateDirectory(Path.Combine(folder, "other")).FullName;
        Workspace[] others = [new("Shop", folder)];
        string? Field(string name, string path) => SettingsCheck.CheckProject(name, path, others, out _)?.Field;

        Assert.Null(SettingsCheck.CheckProject(" Blog ", $"\"{other}\\\"", others, out var project));
        Assert.Equal(new Workspace("Blog", other), project);
        Assert.Equal(SettingsCheck.Name, Field("", other));
        Assert.Equal(SettingsCheck.Name, Field("a/b", other));
        Assert.Equal(SettingsCheck.Name, Field("SHOP", other));
        Assert.Equal(SettingsCheck.Folder, Field("Blog", folder.ToUpperInvariant()));
        Assert.Equal(SettingsCheck.Folder, Field("Blog", ""));
        Assert.Equal(SettingsCheck.Folder, Field("Blog", @"C:\"));
        Assert.Equal(SettingsCheck.Folder, Field("Blog", @"\\server\share"));
        Assert.Equal(SettingsCheck.Folder, Field("Blog", exe));
        Workspace[] full = [.. Enumerable.Range(1, 8).Select(i => new Workspace($"P{i}", $@"C:\p{i}"))];
        Assert.Contains("at most 8", SettingsCheck.CheckProject("Blog", other, full, out _)!.Text);
    }

    [Fact]
    public void ATaskNamesTheWrongField()
    {
        if (!OperatingSystem.IsWindows()) return;
        WorkspaceTask[] others = [new("Shop", "Lint", TaskKind.Task, exe, [])];
        FieldProblem? Check(string project, string name, string program, params string[] arguments) =>
            SettingsCheck.CheckTask(project, name, TaskKind.Test, program, arguments, others, out _);

        Assert.Null(SettingsCheck.CheckTask("Shop", "Unit", TaskKind.Test, exe, ["a & b"], others, out var task));
        Assert.Equal(("Shop", "Unit", TaskKind.Test, exe), (task!.Workspace, task.Name, task.Kind, task.Program));
        Assert.Null(Check("Blog", "Lint", batch, "run", "a b"));
        Assert.Equal(SettingsCheck.Project, Check("", "Unit", exe)!.Field);
        Assert.Equal(SettingsCheck.Name, Check("Shop", "lint", exe)!.Field);
        Assert.Equal(SettingsCheck.Program, Check("Shop", "Unit", "npm")!.Field);
        Assert.Equal(SettingsCheck.Program, Check("Shop", "Unit", Write("run.ps1"))!.Field);
        Assert.Equal(SettingsCheck.Program, Check("Shop", "Unit", Write("a&b.cmd"))!.Field);
        Assert.Equal(SettingsCheck.Arguments, Check("Shop", "Unit", batch, "a & b")!.Field);
        Assert.Equal(SettingsCheck.Arguments, Check("Shop", "Unit", exe, "a\tb")!.Field);
        Assert.Equal(SettingsCheck.Arguments, Check("Shop", "Unit", exe, new string('x', 257))!.Field);
        Assert.Equal(SettingsCheck.Arguments, Check("Shop", "Unit", exe, [.. Enumerable.Repeat("x", 17)])!.Field);
    }

    [Fact]
    public void SlotsRefuseWhatTheHostRefuses()
    {
        if (!OperatingSystem.IsWindows()) return;
        Assert.Null(SettingsCheck.CheckTarget(3, folder, out var target));
        Assert.Equal(new LaunchTarget(3, folder, TargetKind.Folder), target);
        Assert.Equal(SettingsCheck.File, SettingsCheck.CheckTarget(3, exe, out _)!.Field);
        Assert.Equal(SettingsCheck.File, SettingsCheck.CheckTarget(3, Path.Combine(folder, "none.txt"), out _)!.Field);

        Assert.Null(SettingsCheck.CheckScript(1, batch, out var script));
        Assert.Equal(ScriptKind.Batch, script!.Kind);
        Assert.Equal("", SettingsCheck.State(script));
        Assert.Equal(SettingsCheck.File, SettingsCheck.CheckScript(1, exe, out _)!.Field);
        Assert.Contains("could not be read", SettingsCheck.CheckScript(1, Path.Combine(folder, "no.ps1"), out _)!.Text);
        string large = Path.Combine(folder, "large.ps1");
        File.WriteAllBytes(large, new byte[ScriptLaunch.MaxScriptBytes + 1]);
        Assert.Contains("larger than 1 MB", SettingsCheck.CheckScript(1, large, out _)!.Text);
    }

    [Fact]
    public void ServersAndAgentsNameTheWrongField()
    {
        if (!OperatingSystem.IsWindows()) return;
        LocalServer[] servers = [new("Web", 80, null)];
        string? Server(string name, string port, string health) =>
            SettingsCheck.CheckServer(name, port, health, servers, out _)?.Field;

        Assert.Null(SettingsCheck.CheckServer("API", " 8080 ", " ", servers, out var server));
        Assert.Equal(new LocalServer("API", 8080, null), server);
        Assert.Equal(SettingsCheck.Name, Server("web", "81", ""));
        foreach (string port in (string[])["", "0", "65536", "-1", "80.0", "x"])
            Assert.Equal(SettingsCheck.Port, Server("API", port, ""));
        Assert.Equal(SettingsCheck.Health, Server("API", "81", "health"));
        Assert.Equal(SettingsCheck.Health, Server("API", "81", "/a#b"));

        AgentDefinition[] agents = [new("Codex", AgentKind.Codex, exe, AgentAccess.Read)];
        string? Agent(string name, string program) =>
            SettingsCheck.CheckAgent(name, AgentKind.Codex, program, AgentAccess.Read, agents, out _)?.Field;
        Assert.Null(Agent("Other", exe));
        Assert.Equal(SettingsCheck.Name, Agent("codex", exe));
        Assert.Equal(SettingsCheck.Program, Agent("Other", batch));
    }
}
