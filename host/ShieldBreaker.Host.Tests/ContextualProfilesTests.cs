using System.Text.Json.Nodes;

namespace ShieldBreaker.Host.Tests;

public sealed class ContextualProfilesTests : IDisposable
{
    private readonly string file = Path.Combine(Path.GetTempPath(), $"sb-profiles-{Guid.NewGuid():N}.json");

    public void Dispose() => File.Delete(file);

    [Fact]
    public void OwnerRulesMatchWholeProcessesAndOnlySharePageNames()
    {
        File.WriteAllText(file, """
            {"version":1,"profiles":[
              {"process":"notepad","profile":"Escrita"},
              {"process":"NOTEPAD","profile":"Duplicate"},
              {"process":"bad.exe","profile":"Invalid"},
              {"process":"editor","profile":"Edição"},
              {"process":"untrusted","profile":"C:\\private"}
            ]}
            """);
        var configuration = ContextualProfiles.Load(file);
        Assert.Equal(3, configuration.Warnings.Count);
        Assert.Equal(2, configuration.Profiles.Count);
        Assert.Equal("Escrita", configuration.Profiles.Resolve(() => "NOTEPAD"));
        Assert.Equal("Edição", configuration.Profiles.Resolve(() => "editor"));
        Assert.Null(configuration.Profiles.Resolve(() => "notepad2"));
        Assert.Null(configuration.Profiles.Resolve(() => null));
    }

    [Fact]
    public void MissingOrMalformedConfigurationDoesNotReadTheForeground()
    {
        string Foreground() => throw new InvalidOperationException("Read foreground");
        var absent = ContextualProfiles.Load(file);
        Assert.Empty(absent.Warnings);
        Assert.Null(absent.Profiles.Resolve(Foreground));
        File.WriteAllText(file, """{"version":2,"profiles":[]}""");
        var unsupported = ContextualProfiles.Load(file);
        Assert.Single(unsupported.Warnings);
        Assert.Null(unsupported.Profiles.Resolve(Foreground));
        File.WriteAllText(file, new string(' ', 8193));
        Assert.Single(ContextualProfiles.Load(file).Warnings);
    }

    [Fact]
    public void OnlyExplicitEstablishedPairedStateRequestsGetProfileLabels()
    {
        int samples = 0;
        string? active = "Escrita";
        var protocol = new ProbeProtocol(ActionRegistry.CreateDemo(), () =>
        {
            samples++;
            return active;
        });
        byte[] request = Fixture("state_profile");
        var usb = new HostSnapshot(false, 42);
        Assert.Null(protocol.Respond(request, authenticated: true));
        Assert.Null(protocol.Respond(request, session: usb));
        foreach (string legacy in new[] { "state", "state_actions" })
        {
            var result = protocol.Respond(Fixture(legacy), authenticated: true, session: usb);
            Assert.NotNull(result);
            Assert.False(JsonNode.Parse(result.Body)!.AsObject().ContainsKey("profile"));
        }
        Assert.Equal(0, samples);
        var resultWithProfile = protocol.Respond(request, authenticated: true, session: usb);
        Assert.NotNull(resultWithProfile);
        Assert.True(resultWithProfile.KeepOpen);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Fixture("state_profile_ack")), JsonNode.Parse(resultWithProfile.Body)));
        active = null;
        var withoutProfile = protocol.Respond(request, authenticated: true, session: usb);
        Assert.NotNull(withoutProfile);
        var body = JsonNode.Parse(withoutProfile.Body)!.AsObject();
        Assert.True(body.ContainsKey("profile"));
        Assert.Null(body["profile"]);
        Assert.Equal(2, samples);
    }

    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, name + ".json"));
}
