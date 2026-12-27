using System.Text;
using System.Text.Json;

namespace ShieldBreaker.Host.Tests;

public class TaskLaunchTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "sb tasks");
    private static readonly string Program = Path.Combine(Root, "tool.exe");
    private static readonly string Batch = Path.Combine(Root, "run all.cmd");
    private static readonly WorkspaceRegistry Workspaces = new([
        new Workspace("ShieldBreaker", Path.Combine(Root, "one")), new Workspace("Other", Path.Combine(Root, "two"))]);

    private static object Entry(string name = "Lint", string workspace = "ShieldBreaker", string kind = "task",
        string? program = null, object? args = null) =>
        new { workspace, name, kind, program = program ?? Program, args = args ?? Array.Empty<string>() };

    private static TaskConfiguration Load(params object[] entries) =>
        LoadText(JsonSerializer.Serialize(new { version = 1, tasks = entries }));

    private static TaskConfiguration LoadText(string text, bool byteOrderMark = false)
    {
        string file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, text, new UTF8Encoding(byteOrderMark));
            return TaskLaunch.Load(file, Workspaces, path => path == Program || path == Batch ||
                path.EndsWith("missing-nothing.exe", StringComparison.Ordinal) || path.EndsWith(".ps1", StringComparison.Ordinal) ||
                path.Contains('&'));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void LoadsValidEntriesAndUsesTheRegisteredWorkspaceName()
    {
        var loaded = LoadText(JsonSerializer.Serialize(new
        {
            version = 1,
            tasks = new[] { Entry(workspace: "shieldbreaker", args: new[] { "a b", "", "50%" }), Entry(workspace: "Other") }
        }), byteOrderMark: true);
        Assert.Empty(loaded.Warnings);
        Assert.Equal(["ShieldBreaker", "Other"], loaded.Tasks.Select(task => task.Workspace));
        Assert.Equal(TaskKind.Task, loaded.Tasks[0].Kind);
        Assert.Equal(["a b", "", "50%"], loaded.Tasks[0].Arguments);
    }

    [Theory]
    [InlineData("test", "Test")]
    [InlineData("build", "Build")]
    public void LoadsTheOtherKinds(string kind, string expected)
    {
        var loaded = Load(Entry(kind: kind));
        Assert.Empty(loaded.Warnings);
        Assert.Equal(expected, Assert.Single(loaded.Tasks).Kind.ToString());
    }

    [Fact]
    public void AMissingFileIsSilent()
    {
        var loaded = TaskLaunch.Load(Path.Combine(Root, "absent", "none.json"), Workspaces, _ => true);
        Assert.Empty(loaded.Tasks);
        Assert.Empty(loaded.Warnings);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("""{"version":2,"tasks":[]}""")]
    [InlineData("""{"version":1.0,"tasks":[]}""")]
    [InlineData("""{"version":1,"tasks":{}}""")]
    [InlineData("""{"version":1,"tasks":[],"more":1}""")]
    [InlineData("""{"version":1,"version":1,"tasks":[]}""")]
    [InlineData("""{"version":1,"tasks":[{"name":"a","name":"b"}]}""")]
    [InlineData("""{"version":1,"tasks":[{"args":[["deep"]]}]}""")]
    public void ABrokenFileLoadsNothingWithOneWarning(string text)
    {
        var loaded = LoadText(text);
        Assert.Empty(loaded.Tasks);
        Assert.Single(loaded.Warnings);
    }

    [Fact]
    public void ALargeFileIsIgnored()
    {
        var loaded = LoadText("""{"version":1,"tasks":[]}""" + new string(' ', TaskLaunch.MaxConfigurationBytes));
        Assert.Equal("Tasks ignored: the file is larger than 16 KB.", Assert.Single(loaded.Warnings));
    }

    [Fact]
    public void SkipsInvalidEntriesAndKeepsTheRest()
    {
        object[] invalid =
        [
            "text",
            new { workspace = "ShieldBreaker", name = "a", kind = "task", program = Program },
            new { workspace = "ShieldBreaker", name = "a", kind = "task", program = Program, args = new string[0], extra = 1 },
            Entry(args: "-x"),
            Entry("a", workspace: "Unknown"),
            Entry(" a"),
            Entry("a/b"),
            Entry(new string('a', 33)),
            Entry("a", kind: "deploy"),
            Entry("a", kind: "Task"),
            Entry("a", args: new object[] { 1 }),
            Entry("a", args: Enumerable.Repeat("x", 17).ToArray()),
            Entry("a", args: new[] { new string('x', 257) }),
            Entry("a", args: new[] { "line\nbreak" }),
            Entry("a", program: "tool.exe"),
            Entry("a", program: Path.Combine(Root, "absent.exe")),
            Entry("a", program: Path.Combine(Root, "script.ps1")),
            Entry("a", program: Path.Combine(Root, ".", "tool.exe")),
            Entry("a", program: @"\\server\share\missing-nothing.exe"),
            Entry("a", program: Program + " ")
        ];
        var loaded = Load([.. invalid, Entry()]);
        Assert.Equal("Lint", Assert.Single(loaded.Tasks).Name);
        Assert.Equal(invalid.Length, loaded.Warnings.Count);
    }

    [Theory]
    [InlineData("%")]
    [InlineData("^")]
    [InlineData("&")]
    [InlineData("|")]
    [InlineData("<")]
    [InlineData(">")]
    [InlineData("!")]
    [InlineData("\"")]
    public void RefusesBatchSpecialCharactersInBatchArgumentsOnly(string character)
    {
        var args = new[] { "a" + character + "b" };
        var loaded = Load(Entry("batch", program: Batch, args: args), Entry("program", args: args));
        Assert.Equal("program", Assert.Single(loaded.Tasks).Name);
        Assert.Single(loaded.Warnings);
    }

    [Fact]
    public void RefusesBatchSpecialCharactersInABatchPath()
    {
        var loaded = Load(Entry(program: Path.Combine(Root, "a&b.cmd")));
        Assert.Empty(loaded.Tasks);
        Assert.Single(loaded.Warnings);
    }

    [Fact]
    public void NamesAreUniquePerWorkspaceAndTheLimitsApply()
    {
        var duplicate = Load(Entry("Lint"), Entry("LINT"), Entry("Lint", workspace: "Other"));
        Assert.Equal(2, duplicate.Tasks.Count);
        Assert.Single(duplicate.Warnings);

        var perWorkspace = Load(Enumerable.Range(1, 9).Select(n => Entry($"t{n}")).ToArray());
        Assert.Equal(TaskLaunch.MaxTasksPerWorkspace, perWorkspace.Tasks.Count);
        Assert.Single(perWorkspace.Warnings);

        var total = Load([.. Enumerable.Range(1, 8).Select(n => Entry($"t{n}")),
            .. Enumerable.Range(1, 8).Select(n => Entry($"t{n}", workspace: "Other")), Entry("extra", workspace: "Other")]);
        Assert.Equal(TaskLaunch.MaxTasks, total.Tasks.Count);
        Assert.Single(total.Warnings);
    }

    [Fact]
    public void ProgramsGetAnArgumentListAndBatchFilesGetOneQuotedCommandLine()
    {
        string system = Path.Combine(Root, "system");
        string folder = Path.Combine(Root, "one");
        string[] args = ["run", "a b", "k=v", "", "%PATH%"];
        var program = TaskLaunch.StartInfo(new("ShieldBreaker", "p", TaskKind.Task, Program, args), folder, system);
        Assert.Equal(Program, program.FileName);
        Assert.Equal(args, program.ArgumentList);
        Assert.Empty(program.Arguments);

        var batch = TaskLaunch.StartInfo(new("ShieldBreaker", "b", TaskKind.Task, Batch, args[..4]), folder, system);
        Assert.Equal(Path.Combine(system, "cmd.exe"), batch.FileName);
        Assert.Equal($"/d /s /c \"\"{Batch}\" run \"a b\" \"k=v\" \"\"\"", batch.Arguments);
        Assert.Empty(batch.ArgumentList);
        foreach (var info in new[] { program, batch })
        {
            Assert.Equal(folder, info.WorkingDirectory);
            Assert.False(info.UseShellExecute);
            Assert.True(info.CreateNoWindow);
            Assert.True(info.RedirectStandardInput && info.RedirectStandardOutput && info.RedirectStandardError);
        }
    }
}
