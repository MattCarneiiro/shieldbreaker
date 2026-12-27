using System.Text;
using System.Text.Json;
using ShieldBreaker.Host.Commands;

namespace ShieldBreaker.Host.Tests;

public sealed class WorkspaceRegistryTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "sb-workspaces-" + Guid.NewGuid().ToString("N"));
    private readonly string alpha;
    private readonly string beta;
    private readonly string notes;

    public WorkspaceRegistryTests()
    {
        alpha = Directory.CreateDirectory(Path.Combine(root, "alpha")).FullName;
        beta = Directory.CreateDirectory(Path.Combine(root, "beta")).FullName;
        notes = Path.Combine(root, "notes.txt");
        File.WriteAllText(notes, "hello");
    }

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Fact]
    public void AcceptsOnlyCanonicalLocalFoldersBelowADriveRoot()
    {
        Assert.Equal(alpha, WorkspaceRegistry.CheckPath(alpha, Directory.Exists));
        Assert.Equal(alpha, WorkspaceRegistry.CheckPath(alpha + "\\", Directory.Exists));
        foreach (string path in new[]
        {
            "", "C:", @"C:\", Path.GetPathRoot(alpha)!, "alpha", @"\alpha", @"C:alpha", @"\\server\share\alpha",
            @"\\?\" + alpha, @"\\.\" + alpha, alpha + ".", alpha + " ", alpha + ":stream", alpha + @"\..\beta",
            alpha.Replace('\\', '/'), notes, Path.Combine(root, "missing"), "C:\\" + new string('a', 300)
        })
        {
            Assert.Null(WorkspaceRegistry.CheckPath(path, Directory.Exists));
        }
    }

    [Theory]
    [InlineData("a")]
    [InlineData("ShieldBreaker")]
    [InlineData("web-app_2.0 beta")]
    [InlineData("Projeção")]
    [InlineData("12345678901234567890123456789012")]
    public void AcceptsShortDisplayNames(string name) => Assert.True(WorkspaceRegistry.IsName(name));

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(" lead")]
    [InlineData("trail ")]
    [InlineData("two  spaces")]
    [InlineData(".hidden")]
    [InlineData("-flag")]
    [InlineData("a/b")]
    [InlineData("a:b")]
    [InlineData("line\nbreak")]
    [InlineData("tab\there")]
    [InlineData("esc\u001b[31m")]
    [InlineData("right\u202Eleft")]
    [InlineData("123456789012345678901234567890123")]
    public void RefusesOtherNames(string name) => Assert.False(WorkspaceRegistry.IsName(name));

    [Fact]
    public void LoadsValidWorkspacesInOrderAndExplainsSkippedEntries()
    {
        var loaded = Load(new
        {
            version = 1,
            workspaces = new object[]
            {
                new { name = "Beta", path = beta + "\\" },
                new { name = "bad/name", path = alpha },
                new { name = "beta", path = alpha },
                new { name = "Copy", path = beta.ToUpperInvariant() },
                new { name = "Gone", path = Path.Combine(root, "missing") },
                new { name = "Extra", path = alpha, command = "git" },
                new { name = 5, path = alpha },
                new { name = "NoPath" },
                "text",
                new { name = "Alpha", path = alpha }
            }
        });
        Assert.Equal([new Workspace("Beta", beta), new Workspace("Alpha", alpha)], loaded.Registry.All);
        Assert.Equal(8, loaded.Warnings.Count);
        Assert.StartsWith("Skipped workspace 2: use a name", loaded.Warnings[0]);
        Assert.Contains("beta is listed more than once", loaded.Warnings[1]);
        Assert.Contains("Copy: its folder is already registered", loaded.Warnings[2]);
        Assert.Contains("Gone: use an existing local folder", loaded.Warnings[3]);
        Assert.All(loaded.Warnings.Skip(4), warning => Assert.EndsWith("needs only a name and a path.", warning));
        // Refused values are not echoed, because they could contain control characters or private paths.
        Assert.DoesNotContain(loaded.Warnings, warning => warning.Contains("bad/name") || warning.Contains(root));
    }

    [Fact]
    public void KeepsTheFirstEightWorkspaces()
    {
        var entries = Enumerable.Range(1, 10).Select(number => new
        {
            name = $"Project {number}",
            path = Directory.CreateDirectory(Path.Combine(root, $"p{number}")).FullName
        });
        var loaded = Load(new { version = 1, workspaces = entries });
        Assert.Equal(WorkspaceRegistry.MaxWorkspaces, loaded.Registry.All.Count);
        Assert.Equal("Project 8", loaded.Registry.All[^1].Name);
        Assert.Equal(["Skipped workspace 9: at most 8 workspaces are allowed.",
            "Skipped workspace 10: at most 8 workspaces are allowed."], loaded.Warnings);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"version":2,"workspaces":[]}""")]
    [InlineData("""{"version":"1","workspaces":[]}""")]
    [InlineData("""{"version":1,"workspaces":{}}""")]
    [InlineData("""{"version":1,"workspaces":[],"extra":1}""")]
    [InlineData("""{"version":1,"version":1,"workspaces":[]}""")]
    [InlineData("""{"version":1,"workspaces":[{"name":"A","path":{"deep":[]}}]}""")]
    public void IgnoresAnInvalidFileWithOneWarning(string json)
    {
        var loaded = LoadText(json);
        Assert.Empty(loaded.Registry.All);
        Assert.StartsWith("Workspaces ignored:", Assert.Single(loaded.Warnings));
    }

    [Fact]
    public void AMissingFileIsSilentAndAnOversizedFileIsIgnored()
    {
        var missing = WorkspaceRegistry.Load(Path.Combine(root, "none.json"), Directory.Exists);
        Assert.Empty(missing.Registry.All);
        Assert.Empty(missing.Warnings);

        string valid = """{"version":1,"workspaces":[]}""";
        Assert.Empty(LoadText(valid.PadRight(WorkspaceRegistry.MaxConfigurationBytes)).Warnings);
        Assert.Contains("larger than 16 KB",
            Assert.Single(LoadText(valid.PadRight(WorkspaceRegistry.MaxConfigurationBytes + 1)).Warnings));
    }

    [Fact]
    public void ReadsAFileWithAByteOrderMark()
    {
        string file = Path.Combine(root, "bom.json");
        File.WriteAllText(file, Json(new { version = 1, workspaces = new[] { new { name = "Alpha", path = alpha } } }),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        var loaded = WorkspaceRegistry.Load(file, Directory.Exists);
        Assert.Empty(loaded.Warnings);
        Assert.Equal(alpha, Assert.Single(loaded.Registry.All).Path);
    }

    [Fact]
    public void FindsWorkspacesByWholeNameIgnoringCase()
    {
        var workspace = new Workspace("Alpha", alpha);
        var registry = new WorkspaceRegistry([workspace, new Workspace("Beta", beta)]);
        Assert.Same(workspace, registry.Find("ALPHA"));
        Assert.Null(registry.Find("Alph"));
        Assert.Null(registry.Find(alpha));
        Assert.Null(WorkspaceRegistry.Empty.Find("Alpha"));
    }

    [Fact]
    public void ListCommandShowsNamesPathsAndFoldersThatDisappeared()
    {
        var registry = new WorkspaceRegistry([new Workspace("Alpha", alpha), new Workspace("Beta", beta)]);
        var dispatcher = new CommandDispatcher(new WorkspaceCommands(registry, Directory.Exists));
        Assert.Equal("Commands: workspace.list", dispatcher.Help);
        Assert.Equal($"Alpha: {alpha}{Environment.NewLine}Beta: {beta}", dispatcher.Dispatch("workspace.list").Message);

        // A file with the same name is not the registered folder either.
        Directory.Delete(beta);
        File.WriteAllText(beta, "");
        Assert.Equal($"Alpha: {alpha}{Environment.NewLine}Beta: {beta} [missing]",
            dispatcher.Dispatch(" WORKSPACE.List ").Message);
        File.Delete(beta);
        Directory.CreateDirectory(beta);
        Assert.DoesNotContain("[missing]", dispatcher.Dispatch("workspace.list").Message);
    }

    [Fact]
    public void ListCommandExplainsAnEmptyRegistryAndTakesNoArguments()
    {
        var dispatcher = new CommandDispatcher(new WorkspaceCommands(WorkspaceRegistry.Empty, Directory.Exists));
        Assert.StartsWith("No workspaces registered.", dispatcher.Dispatch("workspace.list").Message);
        Assert.StartsWith("Unknown command.", dispatcher.Dispatch("workspace.list Alpha").Message);
    }

    private WorkspaceConfiguration Load(object value) => LoadText(Json(value));

    private WorkspaceConfiguration LoadText(string json)
    {
        string file = Path.Combine(root, WorkspaceRegistry.FileName);
        File.WriteAllText(file, json);
        return WorkspaceRegistry.Load(file, Directory.Exists);
    }

    private static string Json(object value) => JsonSerializer.Serialize(value);
}
