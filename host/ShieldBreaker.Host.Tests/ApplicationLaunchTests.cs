using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ShieldBreaker.Host.Tests;

public class ApplicationLaunchTests
{
    [Theory]
    [InlineData(0, "notepad.exe")]
    [InlineData(1, "calc.exe")]
    public void LaunchesOnlyTheFixedExecutableDirectly(int application, string executable)
    {
        string system = Path.GetFullPath("test-system-directory");
        Assert.True(ApplicationLaunch.TryStart((DesktopApplication)application, system, info =>
        {
            Assert.Equal(Path.Combine(system, executable), info.FileName);
            Assert.Equal(system, info.WorkingDirectory);
            Assert.False(info.UseShellExecute);
            Assert.Empty(info.ArgumentList);
            Assert.Empty(info.Arguments);
            return true;
        }));
    }

    [Fact]
    public void InvalidTargetOrOperatingSystemFailureDoesNotReportSuccess()
    {
        string system = Path.GetFullPath("test-system-directory");
        Assert.False(ApplicationLaunch.TryStart((DesktopApplication)99, system, _ =>
            throw new InvalidOperationException("Unexpected start")));
        Assert.False(ApplicationLaunch.TryStart(DesktopApplication.Notepad, "relative", _ =>
            throw new InvalidOperationException("Unexpected start")));
        Assert.False(ApplicationLaunch.TryStart(DesktopApplication.Notepad, system, _ => false));
        Assert.False(ApplicationLaunch.TryStart(DesktopApplication.Calculator, system, _ => throw new Win32Exception(2)));
    }

    [Fact]
    public void LaunchGrantsAreIndependentAndEachRequestIsConsumedOnce()
    {
        var launches = new List<DesktopApplication>();
        var registry = ActionRegistry.CreateDemo(startApplication: application =>
        {
            launches.Add(application);
            return application == DesktopApplication.Notepad;
        });
        var protocol = new ProbeProtocol(registry);
        var snapshot = new HostSnapshot(false, 1);
        var notepad = Fixture("execute_launch");
        Assert.Null(protocol.Respond(notepad, authenticated: true));
        Assert.Null(protocol.Respond(notepad, session: snapshot));

        Assert.True(registry.SetAllowed("app.notepad", true));
        Check(Request("app.calculator"), "denied");
        var reply = Check(notepad, "executed");
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Fixture("execute_launch_ack")), JsonNode.Parse(reply.Body)));
        Check(notepad, "duplicate");
        Assert.Equal(new[] { DesktopApplication.Notepad }, launches);
        Assert.True(registry.SetAllowed("app.calculator", true));
        var calculator = Request("app.calculator");
        Check(calculator, "failed");
        Check(calculator, "duplicate");
        Assert.True(registry.SetAllowed("app.notepad", false));
        Check(Request("app.notepad"), "denied");
        Assert.Equal(new[] { DesktopApplication.Notepad, DesktopApplication.Calculator }, launches);

        ProbeProtocol.Reply Check(byte[] request, string expected)
        {
            var result = protocol.Respond(request, authenticated: true, session: snapshot);
            Assert.NotNull(result);
            Assert.True(result.KeepOpen);
            using var body = JsonDocument.Parse(result.Body);
            Assert.Equal(expected, body.RootElement.GetProperty("status").GetString());
            Assert.False(body.RootElement.TryGetProperty("counterValue", out _));
            return result;
        }
    }

    [Fact]
    public void RequestCannotSupplyAnExecutablePathArgumentsOrOtherFeedback()
    {
        var registry = ActionRegistry.CreateDemo(startApplication: _ =>
            throw new InvalidOperationException("Invalid request executed"));
        registry.SetAllowed("app.notepad", true);
        var protocol = new ProbeProtocol(registry);
        foreach (var input in new[]
        {
            Request("app.custom"),
            Request("app.notepad", feedback: "shortcut"),
            Request("app.notepad", feedback: "counter"),
            JsonSerializer.SerializeToUtf8Bytes(new
            {
                version = 1, type = "execute", requestId = Guid.NewGuid(), actionId = "app.notepad"
            }),
            JsonSerializer.SerializeToUtf8Bytes(new
            {
                version = 1, type = "execute", requestId = Guid.NewGuid(), actionId = "app.notepad",
                feedback = "launch", path = "calc.exe"
            }),
            JsonSerializer.SerializeToUtf8Bytes(new
            {
                version = 1, type = "execute", requestId = Guid.NewGuid(), actionId = "app.notepad",
                feedback = "launch", arguments = "other.txt"
            })
        })
        {
            Assert.Null(protocol.Respond(input, authenticated: true, session: new HostSnapshot(false, 1)));
        }
    }

    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, name + ".json"));

    private static byte[] Request(string actionId, string feedback = "launch") =>
        JsonSerializer.SerializeToUtf8Bytes(new
        {
            version = 1, type = "execute", requestId = Guid.NewGuid(), actionId, feedback
        });
}
