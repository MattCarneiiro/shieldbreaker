using System.Text;
using System.Text.Json.Nodes;
using System.Diagnostics;

namespace ShieldBreaker.Host.Tests;

public class GitStatusTests
{
    [Fact]
    public void ParsesNullDelimitedStatusWithoutExposingNames()
    {
        var status = GitStatus.Parse("# branch.oid c0ffee\0# branch.head feature/example\0" +
            "1 MM N... 100644 100644 100644 a b modified.txt\0" +
            "2 R. N... 100644 100644 100644 a b R100 renamed.txt\0? old-name\0" +
            "? new folder/\0u UU N... 100644 100644 100644 100644 a b c conflict\0");
        Assert.Equal(new GitSummary("feature/example", false, 2, 1, 1, 1), status);
        Assert.Equal(new GitSummary("main", true, 0, 0, 0, 0),
            GitStatus.Parse("# branch.oid (initial)\0# branch.head main\0"));
        Assert.Equal(new GitSummary(null, false, 0, 0, 0, 0),
            GitStatus.Parse("# branch.oid c0ffee\0# branch.head (detached)\0"));
        Assert.Null(GitStatus.Parse("# branch.head main\0"));
        Assert.Null(GitStatus.Parse("# branch.oid a\0# branch.head main\02 R. truncated\0"));
    }

    [Fact]
    public void ProcessUsesFixedArgumentsAndDisablesOptionalLocksAndFetches()
    {
        string directory = Path.Combine(Path.GetTempPath(), "Git installation");
        string git = Path.Combine(directory, "git.exe");
        string project = Path.Combine(Path.GetTempPath(), "Project Folder");
        var info = GitStatus.StartInfo(git, project, ["status", "--porcelain=v2", "-z"]);
        Assert.Equal(git, info.FileName);
        Assert.Equal(directory, info.WorkingDirectory);
        Assert.False(info.UseShellExecute);
        Assert.Equal("0", info.Environment["GIT_OPTIONAL_LOCKS"]);
        Assert.Equal("1", info.Environment["GIT_NO_LAZY_FETCH"]);
        Assert.Contains($"--git-dir={Path.Combine(project, ".git")}", info.ArgumentList);
        Assert.Contains($"--work-tree={project}", info.ArgumentList);
        Assert.Contains("core.fsmonitor=false", info.ArgumentList);
        Assert.Empty(info.Arguments);
    }

    [Fact]
    public void ReadsAnIsolatedGitRepositoryWithoutRefreshingItsIndex()
    {
        string? git = GitStatus.FindExecutable(Environment.GetEnvironmentVariable("PATH"));
        if (git is null) return; // The parser and protocol tests also run on Hosts without Git installed.
        string folder = Directory.CreateTempSubdirectory("shield-git-status-").FullName;
        try
        {
            // A busy PC must not fail this test.
            var status = new GitStatus(git, TimeSpan.FromSeconds(30));
            var workspace = new Workspace("Scratch", folder);
            Assert.Equal("not_repository", status.Read(workspace).Status);
            Setup("init", "-b", "test-status");
            Assert.Equal(new GitSummary("test-status", true, 0, 0, 0, 0), status.Read(workspace).Summary);
            File.WriteAllText(Path.Combine(folder, "tracked.txt"), "before");
            Setup("add", "tracked.txt");
            Setup("-c", "user.name=ShieldBreaker Test", "-c", "user.email=test@example.invalid",
                "commit", "-m", "Test");
            Assert.Equal(new GitSummary("test-status", false, 0, 0, 0, 0), status.Read(workspace).Summary);
            Setup("switch", "--detach");
            Assert.Equal(new GitSummary(null, false, 0, 0, 0, 0), status.Read(workspace).Summary);
            Setup("switch", "test-status");
            File.WriteAllText(Path.Combine(folder, "tracked.txt"), "after");
            File.WriteAllText(Path.Combine(folder, "untracked.txt"), "new");
            string index = Path.Combine(folder, ".git", "index");
            var before = File.GetLastWriteTimeUtc(index);
            Assert.Equal(new GitSummary("test-status", false, 0, 1, 1, 0), status.Read(workspace).Summary);
            Assert.Equal(before, File.GetLastWriteTimeUtc(index));
            Setup("config", "filter.example.clean", "external-test-command");
            Assert.Equal("failed", status.Read(workspace).Status);
        }
        finally
        {
            // Git makes loose objects read-only, which prevents recursive deletion on Windows.
            foreach (string file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            {
                var attributes = File.GetAttributes(file);
                if (attributes.HasFlag(FileAttributes.ReadOnly))
                    File.SetAttributes(file, attributes & ~FileAttributes.ReadOnly);
            }
            Directory.Delete(folder, recursive: true);
        }

        void Setup(params string[] command)
        {
            using var process = Process.Start(GitStatus.StartInfo(git, folder, command))!;
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var stdout = process.StandardOutput.ReadToEndAsync(limit.Token);
            var stderr = process.StandardError.ReadToEndAsync(limit.Token);
            try
            {
                Task.WhenAll(stdout, stderr, process.WaitForExitAsync(limit.Token)).WaitAsync(limit.Token).GetAwaiter().GetResult();
                Assert.True(process.ExitCode == 0, stderr.Result);
            }
            finally
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
            }
        }
    }

    [Fact]
    public void GitStatusUsesOnlyTheCurrentAuthenticatedProject()
    {
        var first = new Workspace("ShieldBreaker", Path.Combine(Path.GetTempPath(), "private-root"));
        bool available = true;
        var projects = new ProjectSelection(new WorkspaceRegistry([first]), _ => available);
        int queries = 0;
        var protocol = new ProbeProtocol(gitStatus: project =>
        {
            queries++;
            Assert.Equal(first, project);
            return new GitResult("ok", new("feature/example", false, 1, 2, 3, 0));
        });
        var snapshot = new HostSnapshot(false, 42);
        byte[] request = Fixture("git_status");
        Assert.Null(protocol.Respond(request, authenticated: true, projects: projects));
        Assert.Null(protocol.Respond(request, session: snapshot, projects: projects));
        Assert.Equal("no_project", Send(request)["status"]!.GetValue<string>());
        projects.Describe(true, first.Name);
        var injected = Encoding.UTF8.GetString(request).Replace("{", "{\"path\":\"private-root\",");
        Assert.Null(protocol.Respond(Encoding.UTF8.GetBytes(injected), authenticated: true, session: snapshot, projects: projects));
        var result = Send(request);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Fixture("git_status_ack")), result));
        Assert.DoesNotContain("private-root", result.ToJsonString());
        available = false;
        Assert.Equal("no_project", Send(request)["status"]!.GetValue<string>());
        Assert.Equal(1, queries);

        JsonNode Send(byte[] message)
        {
            var reply = protocol.Respond(message, authenticated: true, session: snapshot, projects: projects);
            Assert.NotNull(reply);
            Assert.True(reply.KeepOpen);
            return JsonNode.Parse(reply.Body)!;
        }
    }

    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, name + ".json"));
}
