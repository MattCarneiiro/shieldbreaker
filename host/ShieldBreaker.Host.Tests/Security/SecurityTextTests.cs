using System.Text;
using System.Text.Json;

namespace ShieldBreaker.Host.Tests.Security;

/// <summary>Text from agents, tasks, logs and Git must not rewrite what the owner reads.</summary>
public sealed class SecurityTextTests
{
    // Every mark that changes the direction of the text around it.
    private const string Marks =
        "\u061C\u200E\u200F\u202A\u202B\u202C\u202D\u202E\u2066\u2067\u2068\u2069";

    [Fact]
    public void MarksThatReorderTextAreShownAsEscapes()
    {
        foreach (char mark in Marks)
        {
            Assert.Equal($"a\\u{(int)mark:X4}b", LogReadHandler.Clean($"a{mark}b"));
        }
        // Right-to-left letters and joined emoji stay as they are.
        const string text = "שלום مرحبا \uD83D\uDC69\u200D\uD83D\uDCBB\n\tok";
        Assert.Equal(text, LogReadHandler.Clean(text));
        Assert.Equal("[2Jred", LogReadHandler.Clean("\u001b[2J\u009bred\u0007\r"));
    }

    [Fact]
    public void AChangedFileCannotDisguiseItsNameOrItsDiff()
    {
        var changes = new AgentChanges();
        changes.Add(new AgentChange("src/\u202Etxt.exe\n", AgentChangeKind.Modified, "+if (admin\u2066) {"));

        var change = Assert.Single(changes.List().NewestFirst);

        Assert.Equal(@"src/\u202Etxt.exe", change.Path);
        Assert.Equal(@"+if (admin\u2066) {", change.Text);
    }

    [Fact]
    public void ABranchNameCannotReorderTheTabletOrExceedItsLimit()
    {
        var status = GitStatus.Parse("# branch.oid c0ffee\0# branch.head fix/\u202Egnp.exe\0");
        Assert.Equal(@"fix/\u202Egnp.exe", status!.Branch);

        var longest = GitStatus.Parse($"# branch.oid c0ffee\0# branch.head {new string('\u202E', 128)}\0");
        Assert.InRange(longest!.Branch!.Length, 1, 128);
    }

    [Fact]
    public void AGitStatusThatDoesNotFitTheFrameReportsFailureInsteadOfClosingTheSession()
    {
        // A name of 128 UTF-16 units outside the basic plane is written as 768 bytes of escapes.
        var branch = string.Concat(Enumerable.Repeat("\uD83D\uDE00", 64));
        var workspace = new Workspace(new string('\u4E2D', WorkspaceRegistry.MaxNameLength),
            Path.Combine(Path.GetTempPath(), "sb-security"));
        var projects = new ProjectSelection(new WorkspaceRegistry([workspace]), _ => true);
        Assert.Equal("selected", projects.Describe(change: true, workspace.Name).Status);
        var protocol = new ProbeProtocol(gitStatus: _ => new GitResult("ok",
            new(branch, false, int.MaxValue, int.MaxValue, int.MaxValue, int.MaxValue)));
        var request = Encoding.UTF8.GetBytes(
            $$"""{"version":1,"type":"git_status","requestId":"{{Guid.NewGuid()}}"}""");

        var reply = protocol.Respond(request, authenticated: true, session: new HostSnapshot(false, 1),
            projects: projects);

        Assert.InRange(reply!.Body.Length, 1, ProbeProtocol.MaxBytes);
        using var body = JsonDocument.Parse(reply.Body);
        Assert.Equal("failed", body.RootElement.GetProperty("status").GetString());
    }
}
