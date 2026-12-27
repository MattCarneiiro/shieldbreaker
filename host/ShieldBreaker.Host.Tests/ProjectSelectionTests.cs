using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ShieldBreaker.Host.Tests;

public class ProjectSelectionTests
{
    private static readonly HostSnapshot Usb = new(false, 42);
    private static Workspace Folder(string name, string label) => new(name, Path.Combine(Path.GetTempPath(), label));
    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, name + ".json"));

    [Fact]
    public void OnlyEstablishedAuthenticatedSessionsReceiveNamesAndSelection()
    {
        var registry = new WorkspaceRegistry([Folder("ShieldBreaker", "private-source"), Folder("Notes", "private-notes")]);
        var selected = new ProjectSelection(registry, _ => true);
        var protocol = new ProbeProtocol();
        byte[] request = Fixture("projects");
        Assert.Null(protocol.Respond(request, projects: selected));
        Assert.Null(protocol.Respond(request, authenticated: true, projects: selected));
        Assert.Null(protocol.Respond(request, session: Usb, projects: selected));

        var ack = protocol.Respond(request, authenticated: true, session: Usb, projects: selected);
        Assert.NotNull(ack);
        Assert.True(ack.KeepOpen);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Fixture("projects_ack")), JsonNode.Parse(ack.Body)));
        Assert.DoesNotContain("private-", Encoding.UTF8.GetString(ack.Body));
        Assert.Equal("ShieldBreaker", selected.Describe(false, null).Selected);
        Assert.Null(new ProjectSelection(registry, _ => true).Describe(false, null).Selected);
    }

    [Fact]
    public void SelectionRechecksAvailabilityAndNeverReplacesItWithAnUnknownName()
    {
        var first = Folder("ShieldBreaker", "private-source");
        var second = Folder("Notes", "private-notes");
        var live = new HashSet<string> { first.Path, second.Path };
        var selection = new ProjectSelection(new WorkspaceRegistry([first, second]), live.Contains);
        Assert.Equal("ShieldBreaker", selection.Describe(true, "shieldbreaker").Selected);
        Assert.Equal("unavailable", selection.Describe(true, "Other").Status);
        Assert.Equal("ShieldBreaker", selection.Describe(false, null).Selected);
        live.Remove(first.Path);
        var remaining = selection.Describe(false, null);
        Assert.Equal(new[] { "Notes" }, remaining.Names);
        Assert.Null(remaining.Selected);
        Assert.Equal("unavailable", selection.Describe(true, "ShieldBreaker").Status);
        Assert.Equal("Notes", selection.Describe(true, "Notes").Selected);
        Assert.Equal("cleared", selection.Describe(true, null).Status);
        Assert.Null(selection.Describe(false, null).Selected);
    }

    [Fact]
    public void MaximumUnicodeListAndSelectionFitOneFrame()
    {
        // All names use three-byte UTF-8 letters at the registry's length limit.
        var entries = Enumerable.Range(0, 8).Select(index =>
            Folder(new string('漢', 31) + (char)('一' + index), $"private-{index}")).ToArray();
        var selection = new ProjectSelection(new WorkspaceRegistry(entries), _ => true);
        selection.Describe(true, entries[0].Name);
        var request = JsonSerializer.SerializeToUtf8Bytes(new
        {
            version = 1, type = "projects", requestId = Guid.NewGuid(), project = "Missing"
        });
        var reply = new ProbeProtocol().Respond(request, authenticated: true, session: Usb, projects: selection);
        Assert.NotNull(reply);
        Assert.InRange(reply.Body.Length, 1, ProbeProtocol.MaxBytes);
    }

    [Fact]
    public void RejectsPathInputsAndUnexpectedFieldsWithoutSelecting()
    {
        var selection = new ProjectSelection(new WorkspaceRegistry([Folder("Notes", "private-notes")]), _ => true);
        var protocol = new ProbeProtocol();
        var request = Encoding.UTF8.GetString(Fixture("projects"));
        foreach (string frame in new[]
        {
            request.Replace("ShieldBreaker", "C:/private"),
            request.Replace("\"ShieldBreaker\"", "1"),
            request.Replace("{", "{\"path\":\"secret\","),
            request.Replace("{", "{\"project\":\"Notes\",")
        })
        {
            Assert.Null(protocol.Respond(Encoding.UTF8.GetBytes(frame), authenticated: true, session: Usb, projects: selection));
        }
        Assert.Null(selection.Describe(false, null).Selected);
    }
}
