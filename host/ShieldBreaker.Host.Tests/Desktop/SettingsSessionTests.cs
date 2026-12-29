using ShieldBreaker.Host.Desktop;

namespace ShieldBreaker.Host.Tests.Desktop;

/// <summary>Reads and saves the configuration files in a temporary folder.</summary>
public sealed class SettingsSessionTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("sb-settings-").FullName;
    private readonly string shop;
    private readonly string blog;
    private readonly string program;
    private readonly string script;

    public SettingsSessionTests()
    {
        shop = Directory.CreateDirectory(Path.Combine(folder, "Loja São João")).FullName;
        blog = Directory.CreateDirectory(Path.Combine(folder, "blog")).FullName;
        program = Path.Combine(folder, "tool.exe");
        script = Path.Combine(folder, "backup.ps1");
        File.WriteAllText(program, "");
        File.WriteAllText(script, "exit 0");
    }

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private string PathOf(SettingsPart part) => Path.Combine(folder, SettingsSession.FileName(part));

    private HostSettings Full()
    {
        Assert.Null(SettingsCheck.CheckScript(2, script, out var pinned));
        return new(
            [new("Shop", shop), new("Blog", blog)],
            [
                new("Shop", "Lint", TaskKind.Task, program, ["run", "", "a b"]),
                new("Blog", "Unit", TaskKind.Test, program, [])
            ],
            [new(4, shop, TargetKind.Folder)],
            [pinned!],
            [new("Web app", 5173, null), new("API", 8080, "/health?x=1")],
            [new("Codex", AgentKind.Codex, program, AgentAccess.Read), new("C", AgentKind.ClaudeCode, program, AgentAccess.Write)]);
    }

    private void SaveFull()
    {
        var session = new SettingsSession(folder);
        Assert.Equal("", session.Save(Full()));
    }

    [Fact]
    public void WhatTheWindowSavesIsWhatTheHostReads()
    {
        if (!OperatingSystem.IsWindows()) return;
        SaveFull();

        var projects = WorkspaceRegistry.Load(PathOf(SettingsPart.Projects), Directory.Exists);
        var tasks = TaskLaunch.Load(PathOf(SettingsPart.Tasks), projects.Registry, File.Exists);
        var targets = TargetLaunch.Load(PathOf(SettingsPart.Targets), TargetLaunch.Probe);
        var scripts = ScriptLaunch.Load(PathOf(SettingsPart.Scripts));
        var servers = LocalServers.Load(PathOf(SettingsPart.Servers));
        var agents = AgentConfiguration.Load(PathOf(SettingsPart.Agents), File.Exists);

        Assert.Empty(projects.Warnings.Concat(tasks.Warnings).Concat(targets.Warnings).Concat(scripts.Warnings)
            .Concat(servers.Warnings).Concat(agents.Warnings));
        Assert.Equal(Full().Projects, projects.Registry.All);
        Assert.Equal(["run", "", "a b"], tasks.Tasks[0].Arguments);
        Assert.Equal(Full().Targets, targets.Targets);
        Assert.Equal(Full().Scripts, scripts.Scripts);
        Assert.Equal(Full().Servers, servers.Servers.All);
        Assert.Equal(Full().Agents, agents.Agents);
        Assert.Contains("São João", File.ReadAllText(PathOf(SettingsPart.Projects)));
        Assert.Empty(Directory.GetFiles(folder, "*.tmp"));
        var again = new SettingsSession(folder);
        Assert.False(again.Changed(Full()));
    }

    [Fact]
    public void SavingWritesOnlyTheFilesThatChanged()
    {
        if (!OperatingSystem.IsWindows()) return;
        // Made by hand, with its own layout and a byte order mark.
        const string servers = "\uFEFF{ \"servers\": [ {\"port\": 80, \"name\": \"Web\"} ], \"version\": 1 }";
        byte[] original = System.Text.Encoding.UTF8.GetBytes(servers);
        File.WriteAllBytes(PathOf(SettingsPart.Servers), original);
        var session = new SettingsSession(folder);
        Assert.Equal("Web", Assert.Single(session.Saved.Servers).Name);
        Assert.False(session.Changed(session.Saved));

        Assert.Equal("", session.Save(session.Saved with { Projects = [new("Shop", shop)] }));

        Assert.Equal(original, File.ReadAllBytes(PathOf(SettingsPart.Servers)));
        Assert.True(File.Exists(PathOf(SettingsPart.Projects)));
        Assert.False(File.Exists(PathOf(SettingsPart.Tasks)));
    }

    [Theory]
    [InlineData("{ broken")]
    [InlineData("""{"version":1,"servers":[{"name":"Web","port":0}]}""")]
    [InlineData("""{"version":1,"version":1,"servers":[]}""")]
    [InlineData("""{"version":2,"servers":[]}""")]
    public void AFileWithAnErrorIsNamedAndNeverOverwritten(string content)
    {
        File.WriteAllText(PathOf(SettingsPart.Servers), content);
        var session = new SettingsSession(folder);
        Assert.NotEmpty(session.Problems(SettingsPart.Servers));
        Assert.Empty(session.Problems(SettingsPart.Projects));

        string problem = session.Save(session.Saved with
        {
            Projects = [new("Shop", shop)], Servers = [new("New", 80, null)]
        });

        Assert.Contains("local-servers.json has an error", problem);
        Assert.Equal(content, File.ReadAllText(PathOf(SettingsPart.Servers)));
        Assert.False(File.Exists(PathOf(SettingsPart.Projects)));
    }

    [Fact]
    public void AFileThatChangedMeanwhileIsNotOverwritten()
    {
        if (!OperatingSystem.IsWindows()) return;
        var session = new SettingsSession(folder);
        const string other = """{"version":1,"workspaces":[]}""";
        File.WriteAllText(PathOf(SettingsPart.Projects), other);

        Assert.Contains("changed outside", session.Save(session.Saved with { Projects = [new("Shop", shop)] }));

        Assert.Equal(other, File.ReadAllText(PathOf(SettingsPart.Projects)));
    }

    [Fact]
    public void AFailedWriteLeavesEveryFileAsItWas()
    {
        if (!OperatingSystem.IsWindows()) return;
        SaveFull();
        string projects = File.ReadAllText(PathOf(SettingsPart.Projects));
        var session = new SettingsSession(folder);
        var renamed = session.Saved.WithProject(session.Saved.Projects[0], session.Saved.Projects[0] with { Name = "Store" });
        string problem;

        // The projects are written first. The held file of the tasks then stops the save.
        using (new FileStream(PathOf(SettingsPart.Tasks), FileMode.Open, FileAccess.Read, FileShare.Read))
            problem = session.Save(renamed);

        Assert.Contains("Nothing was saved", problem);
        Assert.Equal(projects, File.ReadAllText(PathOf(SettingsPart.Projects)));
        Assert.Empty(Directory.GetFiles(folder, "*.tmp"));
    }

    [Fact]
    public void ARenamedProjectKeepsItsTasksAndARemovedOneTakesThemAlong()
    {
        if (!OperatingSystem.IsWindows()) return;
        SaveFull();
        var session = new SettingsSession(folder);
        var project = session.Saved.Projects[0];

        Assert.Equal("", session.Save(session.Saved.WithProject(project, project with { Name = "Store" })));

        session = new SettingsSession(folder);
        Assert.Equal(["Store", "Blog"], session.Saved.Projects.Select(entry => entry.Name));
        Assert.Equal(["Store", "Blog"], session.Saved.Tasks.Select(task => task.Workspace));
        Assert.Contains("needs the project Store",
            session.Save(session.Saved with { Projects = [session.Saved.Projects[1]] }));
        Assert.Equal("", session.Save(session.Saved.WithoutProject(session.Saved.Projects[0])));
        session = new SettingsSession(folder);
        Assert.Equal("Blog", Assert.Single(session.Saved.Tasks).Workspace);
        Assert.Empty(session.Problems(SettingsPart.Tasks));
    }

    [Fact]
    public void MissingFilesAndChangedScriptsStayInTheWindow()
    {
        if (!OperatingSystem.IsWindows()) return;
        SaveFull();
        Assert.All(new SettingsSession(folder).Saved.Scripts, entry => Assert.Equal("", SettingsCheck.State(entry)));
        File.WriteAllText(script, "exit 1");
        Directory.Delete(shop);
        File.Delete(program);

        var session = new SettingsSession(folder);

        Assert.All(Enum.GetValues<SettingsPart>(), part => Assert.Empty(session.Problems(part)));
        Assert.Equal("Changed since you added it", SettingsCheck.State(Assert.Single(session.Saved.Scripts)));
        Assert.Equal("Folder not found", SettingsCheck.State(session.Saved.Projects[0]));
        Assert.Equal("", SettingsCheck.State(session.Saved.Projects[1]));
        Assert.Equal("Program not found", SettingsCheck.State(session.Saved.Tasks[0]));
        Assert.Equal("Program not found", SettingsCheck.State(session.Saved.Agents[0]));
        Assert.Equal("Not found", SettingsCheck.State(Assert.Single(session.Saved.Targets)));
        // They don't stop another change.
        Assert.Equal("", session.Save(session.Saved with { Servers = [] }));
    }

    [Fact]
    public void AListThatIsTooLargeForTheHostIsNotSaved()
    {
        if (!OperatingSystem.IsWindows()) return;
        var session = new SettingsSession(folder);
        string[] arguments = [.. Enumerable.Repeat(new string('x', 256), 16)];

        string problem = session.Save(session.Saved with
        {
            Projects = [new("Shop", shop)],
            Tasks = [.. Enumerable.Range(1, 5).Select(i => new WorkspaceTask("Shop", $"T{i}", TaskKind.Task, program, arguments))]
        });

        Assert.Contains("larger than 16 KB", problem);
        Assert.False(File.Exists(PathOf(SettingsPart.Projects)));
        Assert.False(File.Exists(PathOf(SettingsPart.Tasks)));
    }
}
