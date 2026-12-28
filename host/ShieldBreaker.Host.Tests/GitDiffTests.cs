using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;

namespace ShieldBreaker.Host.Tests;

/// <summary>A repository made of records.</summary>
internal sealed class FakeGitChanges : IGitChanges
{
    internal string Status = "ok";
    internal GitChange[] Changes = [new("src/Parser.cs", true, "modified", 1, 1, false)];
    internal bool Skipped;
    internal GitText Text = new("ok", "@@ -1 +1 @@\n-a\n+b");
    internal readonly List<string> Reads = [];

    public GitChangeList List(Workspace workspace) => new(Status, Status == "ok" ? Changes : [], Skipped);

    public GitText Read(Workspace workspace, GitChange change)
    {
        Reads.Add($"{workspace.Name}:{change.Path}");
        return Text;
    }
}

public sealed class GitDiffTests : IDisposable
{
    private static readonly string? Git = GitStatus.FindExecutable(Environment.GetEnvironmentVariable("PATH"));

    private readonly string folder = Directory.CreateTempSubdirectory("shield-git-diff-").FullName;
    private readonly Workspace workspace;
    // A busy PC must not fail these tests.
    private readonly GitDiff diff = new(Git, TimeSpan.FromSeconds(30));

    public GitDiffTests() => workspace = new Workspace("Scratch", folder);

    public void Dispose()
    {
        // Git makes loose objects read-only, which prevents recursive deletion on Windows.
        foreach (string file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(folder, recursive: true);
    }

    private void Run(params string[] command)
    {
        using var process = Process.Start(GitStatus.StartInfo(Git!, folder, command))!;
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var output = process.StandardOutput.ReadToEndAsync(limit.Token);
        string errors = process.StandardError.ReadToEndAsync(limit.Token).GetAwaiter().GetResult();
        output.GetAwaiter().GetResult();
        process.WaitForExit(30_000);
        Assert.True(process.ExitCode == 0, errors);
    }

    private void Commit() =>
        Run("-c", "user.name=ShieldBreaker Test", "-c", "user.email=test@example.invalid", "commit", "-q", "-m", "Test");

    private void Write(string name, string text)
    {
        string path = Path.Combine(folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private GitChange[] List()
    {
        var list = diff.List(workspace);
        Assert.Equal("ok", list.Status);
        return [.. list.Changes];
    }

    private string Read(GitChange change)
    {
        var text = diff.Read(workspace, change);
        Assert.Equal("ok", text.Status);
        return text.Text;
    }

    [Fact]
    public void ReadsStagedAndUnstagedChangesWithoutChangingTheRepository()
    {
        if (Git is null) return; // The parser and protocol tests also run on Hosts without Git installed.
        Assert.Equal("not_repository", diff.List(workspace).Status);
        Run("init", "-q", "-b", "main");
        Assert.Empty(List());
        Write("src/a file ção.txt", "one\ntwo\nthree\n");
        Write("gone.txt", "old\n");
        Run("add", ".");
        // Before the first commit, every staged file is new.
        Assert.Equal([("gone.txt", "added", 1), ("src/a file ção.txt", "added", 3)],
            List().Select(change => (change.Path, change.Kind, change.Added)));
        Commit();
        Assert.Empty(List());

        Write("src/a file ção.txt", "one\n2\nthree\n");
        Run("add", ".");
        Write("src/a file ção.txt", "one\n2\nthree\nfour\n");
        File.Delete(Path.Combine(folder, "gone.txt"));
        Write("untracked.txt", "new\n");
        string index = Path.Combine(folder, ".git", "index");
        var before = File.GetLastWriteTimeUtc(index);

        var changes = List();

        Assert.Equal(
        [
            new GitChange("src/a file ção.txt", true, "modified", 1, 1, false),
            new GitChange("gone.txt", false, "deleted", 0, 1, false),
            new GitChange("src/a file ção.txt", false, "modified", 1, 0, false)
        ], changes);
        Assert.Equal("@@ -1,3 +1,3 @@\n one\n-two\n+2\n three", Read(changes[0]));
        Assert.Equal("@@ -1 +0,0 @@\n-old", Read(changes[1]));
        Assert.Equal("@@ -1,3 +1,4 @@\n one\n 2\n three\n+four", Read(changes[2]));
        Assert.Equal(before, File.GetLastWriteTimeUtc(index));
        // A file that went back to its old content has nothing to show.
        Write("gone.txt", "old\n");
        Assert.Equal("", Read(changes[1]));
    }

    [Fact]
    public void AWindowsLineEndingIsNotAChangeWhenGitConvertsThem()
    {
        if (Git is null) return;
        Run("init", "-q", "-b", "main");
        Run("config", "core.autocrlf", "true");
        Write("a.txt", "one\r\ntwo\r\n");
        Run("add", ".");
        Commit();
        Write("a.txt", "one\r\n2\r\n");

        var change = Assert.Single(List());

        Assert.Equal((1, 1), (change.Added, change.Removed));
        Assert.Equal("@@ -1,2 +1,2 @@\n one\n-two\n+2", Read(change));
    }

    [Fact]
    public void NamesBinaryFilesAndCutsALongDiff()
    {
        if (Git is null) return;
        Run("init", "-q", "-b", "main");
        File.WriteAllBytes(Path.Combine(folder, "a.bin"), [0, 1, 2, 3]);
        Write("long.txt", string.Concat(Enumerable.Repeat("a line of a long file that goes on\n", 40_000)));
        Run("add", ".");

        var changes = List();

        Assert.Equal(new GitChange("a.bin", true, "added", 0, 0, true), changes[0]);
        Assert.Equal("", Read(changes[0]));
        var text = diff.Read(workspace, changes[1]);
        Assert.Equal(("ok", true), (text.Status, text.Truncated));
        Assert.InRange(Encoding.UTF8.GetByteCount(text.Text), 60_000, AgentChanges.MaxDiffBytes);
        Assert.EndsWith("goes on", text.Text);
    }

    [Fact]
    public void ARepositoryCannotStartItsOwnPrograms()
    {
        if (Git is null) return;
        string mark = Path.Combine(folder, "started").Replace('\\', '/');
        Run("init", "-q", "-b", "main");
        Write(".gitattributes", "*.txt diff=own\n");
        Write("a.txt", "one\n");
        Run("add", ".");
        Commit();
        Write("a.txt", "two\n");
        Run("config", "diff.external", $"echo x > '{mark}' #");
        Run("config", "diff.own.command", $"echo x > '{mark}' #");
        Run("config", "diff.own.textconv", $"echo x > '{mark}' #");
        Run("config", "core.pager", $"echo x > '{mark}' #");

        Assert.Equal("@@ -1 +1 @@\n-one\n+two", Read(Assert.Single(List())));
        Assert.False(File.Exists(mark));

        Run("config", "filter.own.clean", $"echo x > '{mark}' #");
        Assert.Equal("failed", diff.List(workspace).Status);
        Assert.Equal("failed", diff.Read(workspace, new("a.txt", false, "modified", 1, 1, false)).Status);
        Assert.False(File.Exists(mark));
    }

    [Fact]
    public void APathIsNeverAPatternOrAnOption()
    {
        if (Git is null) return;
        Run("init", "-q", "-b", "main");
        Write("[ab].txt", "bracket\n");
        Write("a.txt", "plain\n");
        Write("--output=x", "dashes\n");
        Run("add", ".");

        foreach (var change in List())
            Assert.Equal(change.Path switch
            {
                "[ab].txt" => "@@ -0,0 +1 @@\n+bracket",
                "a.txt" => "@@ -0,0 +1 @@\n+plain",
                _ => "@@ -0,0 +1 @@\n+dashes"
            }, Read(change));
        Assert.False(File.Exists(Path.Combine(folder, "x")));
    }

    [Fact]
    public void LeavesOutConflictsLinksAndSubmodules()
    {
        string Raw(string modes, string kind, string path) => $":{modes} a b {kind}\0{path}\0";
        var changes = GitDiff.Parse(
            Raw("100644 100644", "M", "a.txt") + Raw("000000 000000", "U", "conflict.txt") +
            Raw("100644 100644", "M", "conflict.txt") + Raw("000000 120000", "A", "link") +
            Raw("160000 160000", "M", "module") + Raw("100644 120000", "T", "turned") +
            "2\t1\ta.txt\0" + "0\t0\tconflict.txt\0" + "1\t0\tlink\0" + "1\t1\tmodule\0" + "1\t1\tturned\0", false);

        Assert.Equal([new GitChange("a.txt", false, "modified", 2, 1, false)], changes);
        foreach (string broken in new[]
        {
            "1\t1\ta.txt\0", ":100644 100644 a b M\0", ":100644 M\0a\0", "fatal: no\0",
            Raw("100644 100644", "M", "a") + "1\t1\ta", Raw("100644 100644", "M", "a") + "x\t1\ta\0"
        })
            Assert.Null(GitDiff.Parse(broken, false));
    }

    private readonly FakeGitChanges fake = new();
    private readonly StringBuilder log = new();
    private ProjectSelection? projects;
    private DevRequests? dev;

    private JsonNode Ask(string type, string tail = "")
    {
        var reply = Raw(type, tail);
        Assert.NotNull(reply);
        return JsonNode.Parse(reply.Body)!;
    }

    private ProbeProtocol.Reply? Raw(string type, string tail)
    {
        if (dev is null)
        {
            var listed = new GitListed();
            dev = new DevRequests(new GitChangesHandler(fake, listed), new GitChangeHandler(fake, listed));
            dev.SetAllowed("git.diff", true);
            projects = new ProjectSelection(new WorkspaceRegistry(
                [new("Scratch", @"C:\private\scratch"), new("Other", @"C:\private\other")]), _ => true);
            projects.Describe(true, "Scratch");
        }
        var protocol = new ProbeProtocol(dev: dev);
        var reply = protocol.Respond(Encoding.UTF8.GetBytes(
            $"{{\"version\":1,\"type\":\"{type}\",\"requestId\":\"{Guid.NewGuid()}\"{tail}}}"),
            authenticated: true, session: new HostSnapshot(false, 1), projects: projects);
        log.Append(reply?.LogMessage);
        return reply;
    }

    private JsonNode Diff(long id, long position = 0) => Ask("git_change", $",\"change\":\"{id}:{position}\"");
    private static string Status(JsonNode reply) => reply["status"]!.GetValue<string>();
    private static long[] Ids(JsonNode reply) =>
        [.. reply["data"]!["changes"]!.AsArray().Select(change => change!["id"]!.GetValue<long>())];

    [Fact]
    public void OnlyAFileOfTheLatestListOfTheSelectedProjectCanBeRead()
    {
        long first = Assert.Single(Ids(Ask("git_changes")));
        Assert.Equal("ok", Status(Diff(first)));
        Assert.Equal("gone", Status(Diff(first + 1)));
        long second = Assert.Single(Ids(Ask("git_changes")));
        Assert.NotEqual(first, second);
        Assert.Equal("gone", Status(Diff(first)));
        projects!.Describe(true, "Other");
        Assert.Equal("gone", Status(Diff(second)));
        projects.Describe(true, null);
        Assert.Equal("no_project", Status(Diff(second)));
        Assert.Equal("no_project", Status(Ask("git_changes")));
        Assert.Equal(["Scratch:src/Parser.cs"], fake.Reads);

        dev!.SetAllowed("git.diff", false);
        Assert.Equal("blocked", Status(Ask("git_changes")));
        Assert.Equal("blocked", Status(Diff(second)));
        // Neither the console nor the errors name a file or a folder.
        Assert.DoesNotContain("Parser", log.ToString());
        Assert.DoesNotContain("private", log.ToString());
    }

    [Fact]
    public void ALongDiffArrivesInPartsOfOneReading()
    {
        string text = "@@ -0,0 +1,900 @@\n" + string.Join('\n', Enumerable.Range(0, 900).Select(i => $"+line {i} \"é\" 😀 of the file"));
        fake.Text = new("ok", text, true);
        long id = Ids(Ask("git_changes"))[0];
        var whole = new StringBuilder();
        long? position = 0;
        int parts = 0;
        while (position is { } at)
        {
            var reply = Raw("git_change", $",\"change\":\"{id}:{at}\"")!;
            Assert.InRange(reply.Body.Length, 1, GitChangeHandler.ReplyBytes);
            var data = JsonNode.Parse(reply.Body)!["data"]!;
            whole.Append(data["text"]!.GetValue<string>());
            Assert.True(data["truncated"]!.GetValue<bool>());
            position = data["next"]?.GetValue<long>();
            // The file changes between the parts, and the tablet still gets one text.
            fake.Text = new("ok", "other");
            parts++;
        }
        Assert.True(parts > 1);
        Assert.Equal(text, whole.ToString());
        Assert.Single(fake.Reads);
        Assert.Equal("gone", Status(Diff(id, text.Length + 1)));
        Assert.Equal("other", Diff(id)["data"]!["text"]!.GetValue<string>());
    }

    [Fact]
    public void AListThatDoesNotFitSaysSoAndNamesStaySafe()
    {
        fake.Changes = [new("a\nb\u202Ec.txt", false, "added", 1, 0, false),
            .. Enumerable.Range(0, 199).Select(i => new GitChange($"{new string('é', 200)}/{i}.txt", false, "added", 1, 0, false))];
        var reply = Raw("git_changes", "")!;
        Assert.InRange(reply.Body.Length, 1, GitChangesHandler.ReplyBytes);
        var data = JsonNode.Parse(reply.Body)!["data"]!;
        Assert.True(data["skipped"]!.GetValue<bool>());
        var paths = data["changes"]!.AsArray().Select(change => change!["path"]!.GetValue<string>()).ToArray();
        Assert.Equal(@"a?b\u202Ec.txt", paths[0]);
        Assert.InRange(paths.Length, 20, 199);
        Assert.All(paths, path => Assert.InRange(path.Length, 1, 120));
        Assert.EndsWith("/0.txt", paths[1]);

        fake.Changes = fake.Changes[..1];
        Assert.False(Ask("git_changes")["data"]!["skipped"]!.GetValue<bool>());
        fake.Skipped = true;
        Assert.True(Ask("git_changes")["data"]!["skipped"]!.GetValue<bool>());
    }

    [Theory]
    [InlineData("not_repository")]
    [InlineData("git_unavailable")]
    [InlineData("failed")]
    public void ReportsWhatGitCouldNotDo(string status)
    {
        long id = Ids(Ask("git_changes"))[0];
        fake.Text = new(status);
        Assert.Equal(status, Status(Diff(id)));
        fake.Status = status;
        var reply = Ask("git_changes");
        Assert.Equal(status, Status(reply));
        Assert.Null(reply["data"]);
    }

    [Theory]
    [InlineData("git_changes", ",\"path\":\"a.txt\"")]
    [InlineData("git_change", "")]
    [InlineData("git_change", ",\"change\":1")]
    [InlineData("git_change", ",\"change\":\"0:0\"")]
    [InlineData("git_change", ",\"change\":\"1\"")]
    [InlineData("git_change", ",\"change\":\"1:00\"")]
    [InlineData("git_change", ",\"change\":\"1:0\\n\"")]
    [InlineData("git_change", ",\"change\":\"1:0\",\"path\":\"a.txt\"")]
    public void AMalformedRequestClosesTheConnection(string type, string tail) => Assert.Null(Raw(type, tail));
}
