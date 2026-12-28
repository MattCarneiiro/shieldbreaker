namespace ShieldBreaker.Host.Tests.Integration;

/// <summary>
/// Uses real processes. Each writes to its own file through a child of cmd.exe, so the file stays held for as long
/// as any process of that tree lives.
/// </summary>
public sealed class StopTests
{
    private const string Wait = "ping -n 60 127.0.0.1 >";

    [Fact]
    public async Task ExitingWithAnOpenSessionARunningTaskAndAWorkingAgentLeavesNoProcess()
    {
        await using var host = new HostFixture();
        host.RegisterProjects();
        host.RegisterAgents();
        host.RegisterTasks(("Lint", "task", Wait + "task.alive"));
        host.Devices = host.Devices with { Agents = () => [new ProcessAgent()] };
        await host.Start();
        using var tablet = await host.Open();
        await tablet.Request("projects", ("project", HostFixture.ProjectName));
        await host.Command("dev.allow task.run");
        await host.Command("dev.allow agent.prompt");
        await tablet.Request("tasks_run", ("task", "Lint"));
        await tablet.Request("agent_prompt", ("agent", "Codex"), ("session", "0"), ("text", "Work."));
        string[] files = [Path.Combine(host.Project, "task.alive"), Path.Combine(host.Project, "agent.alive")];
        await HostFixture.Until(() => files.All(Held), "both processes to start");

        await host.Stop();

        Assert.Equal(ConnectionState.Off, host.Server.State);
        Assert.Null(await tablet.Exchange("{}"u8.ToArray()));
        await HostFixture.Until(() => !files.Any(Held), "both process trees to end");
        Assert.Contains("The task Lint in ShieldBreaker was stopped", host.Output.ToString());
    }

    private static bool Held(string file)
    {
        if (!File.Exists(file)) return false;
        try
        {
            using var stream = File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (IOException)
        {
            return true;
        }
    }

    /// <summary>The real agent transport around a harmless program that works until it is stopped.</summary>
    private sealed class ProcessAgent : IAgentAdapter
    {
        public AgentKind Kind => AgentKind.Codex;

        public IAgentConnection Open(AgentDefinition agent, string folder, string? savedId, IAgentSink sink) =>
            new Connection(AgentProcess.Start(new(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                ["/d", "/c", Wait + "agent.alive"], folder), _ => { }, _ => sink.Exited(null)));

        private sealed class Connection(IAgentTransport transport) : IAgentConnection
        {
            public void Prompt(string text)
            {
            }

            public void Interrupt()
            {
            }

            public void Answer(string approvalId, bool allow)
            {
            }

            public void Dispose() => transport.Dispose();
        }
    }
}
