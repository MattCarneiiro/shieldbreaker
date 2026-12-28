namespace ShieldBreaker.Host.Tests.Integration;

public sealed class BrokenConfigurationTests
{
    // Cut in the middle of a private path.
    private const string Broken = "{\"version\":1,\"private-marker\":\"C:\\\\Users\\\\owner\\\\private";

    public static TheoryData<string, string> Files => new()
    {
        { MacroLaunch.FileName, "Macros ignored" },
        { ScriptLaunch.FileName, "Authorized scripts ignored" },
        { TargetLaunch.FileName, "Launch targets ignored" },
        { ContextualProfiles.FileName, "Profiles ignored" },
        { WorkspaceRegistry.FileName, "Workspaces ignored" },
        { TaskLaunch.FileName, "Tasks ignored" },
        { LocalServers.FileName, "Local servers ignored" },
        { AgentConfiguration.FileName, "Agents ignored" }
    };

    [Theory]
    [MemberData(nameof(Files))]
    public async Task TheHostStartsWarnsOnceAndShowsNeitherPathsNorContent(string file, string warning)
    {
        await using var host = new HostFixture();
        File.WriteAllText(Path.Combine(host.Settings, file), Broken);
        await host.Start();
        using var tablet = await host.Open();
        await tablet.Request("heartbeat");

        string output = host.Output.ToString();
        Assert.Equal(1, host.Output.Count(warning));
        Assert.Equal(1, host.Output.Count("ignored"));
        Assert.DoesNotContain("private", output);
        Assert.DoesNotContain(host.Root, output, StringComparison.OrdinalIgnoreCase);
    }
}
