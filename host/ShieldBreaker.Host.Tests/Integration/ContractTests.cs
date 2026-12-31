using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ShieldBreaker.Host.Tests.Integration;

/// <summary>
/// Sends every request example of contracts/v1 to the real Host and compares each acknowledgement example with what
/// the Host serialized: the same names, JSON types and status. An example that no step sends fails the test.
/// </summary>
public sealed class ContractTests
{
    private readonly HashSet<string> covered = new(StringComparer.Ordinal);
    private readonly HashSet<string> sentIds = new(StringComparer.Ordinal);

    [Fact]
    public async Task TheHostAcceptsEveryRequestExampleAndRepliesInTheShapeOfItsAcknowledgement()
    {
        await using var host = new HostFixture();
        using var web = new TcpListener(IPAddress.Loopback, 0);
        using var api = new TcpListener(IPAddress.Loopback, 0);
        using var stop = new CancellationTokenSource();
        web.Start();
        api.Start();
        _ = Fail(api, stop.Token);
        Configure(host, Port(web), Port(api));
        await host.Start();

        // These two travel alone on their connection.
        foreach (string name in new[] { "hello", "identify" })
        {
            using var single = await host.Connect();
            await Match(single, name);
        }
        var tablet = await host.Open();
        await Match(tablet, "heartbeat");
        // Before the grants below, so that the question opens. Allowing its permission ends it.
        await Match(tablet, "grant_ask");
        foreach (string action in new[]
        {
            "counter.increment", "keyboard.selectall", "app.notepad", "open.slot1", "script.slot1", "macro.slot1",
            "media.playpause", "pc.lock"
        })
            Assert.Contains("Allowed", await host.Command($"action.allow {action}"));
        foreach (var permission in host.Services.Requests.Types.Values.Where(value => value is not null).Distinct())
            await host.Command($"dev.allow {permission!.Id}");

        foreach (string name in new[]
        {
            "execute", "execute_feedback", "execute_shortcut", "execute_launch", "execute_open", "execute_script",
            "execute_macro", "execute_media", "execute_pc",
            "audio_state", "audio_set", "state", "state_actions", "state_profile", "projects", "git_status", "git_changes",
            "git_change", "vscode_open", "docker_list", "docker_control", "input_pointer", "input_text", "input_key", "servers_status", "slots_list", "wsl_list", "wsl_open", "agents_list"
        })
            await Match(tablet, name);

        // The first request starts the reading of the Start menu.
        await Match(tablet, "programs_list", ready: reply => reply["status"]!.GetValue<string>() != "loading");
        await Match(tablet, "programs_open");
        await Match(tablet, "screen_get");
        // The example has an ID that no program of the fake PC has, so the one on the screen is sent.
        await Match(tablet, "screen_open", change: request => request["id"] = Mail);
        // The first reading has no processor yet.
        await Match(tablet, "pc_status", ready: reply => reply["data"]!["cpu"] is not null);
        await Tasks(host, tablet);
        await Agents(host, tablet);

        stop.Cancel();
        Assert.Equal(Contracts.Messages(), covered.Order(StringComparer.Ordinal));
    }

    private async Task Tasks(HostFixture host, Tablet tablet)
    {
        await Match(tablet, "tasks_run");
        await Finished(tablet);
        await Match(tablet, "tasks_list");
        // The log example shows a run that still works.
        File.WriteAllText(Path.Combine(host.Project, "hold"), "");
        await Match(tablet, "tasks_run", compare: false);
        await HostFixture.Until(() => host.Services.Requests.IsAllowed("log.read") && File.Exists(
            Path.Combine(host.Project, "waiting")), "the task to print");
        await Match(tablet, "logs_read", ready: reply => reply["data"]!["text"]!.GetValue<string>().Contains("3 done"));
        await host.Command("task.stop");
        await Finished(tablet);
        foreach (string name in new[] { "tests_run", "builds_run" })
        {
            await Match(tablet, name);
            await Finished(tablet);
        }
    }

    private async Task Agents(HostFixture host, Tablet tablet)
    {
        await Match(tablet, "agent_prompt");
        var sink = host.Codex.Opened[0].Sink;
        sink.Ready("conversation-1");
        sink.Event(AgentEventKind.Message, "The parser drops the last line.\nI changed one condition.");
        await Match(tablet, "agent_events");
        sink.Changed(new("src\\Parser.cs", AgentChangeKind.Modified, "@@ -7,1 +7,1 @@\n-old\n+new"));
        sink.Changed(new("src\\ParserTests.cs", AgentChangeKind.Added, "@@ -0,0 +1,1 @@\n+test"));
        await Match(tablet, "agent_changes");
        await Match(tablet, "agent_change");
        sink.RequestApproval(new("request-1", "Run git push", "Command:\n    git push"));
        await Match(tablet, "agent_approval");
        await Match(tablet, "agent_answer");
        await Match(tablet, "agent_cancel");
        sink.TurnEnded(AgentTurn.Completed);
        await Match(tablet, "agent_state");
        await Match(tablet, "agent_notices");
        host.Codex.Saved.Add(new("0199a2b4-7c1e-7d3a-9f10-2b6c8e4a1d55", "Fix the build",
            DateTimeOffset.FromUnixTimeSeconds(1798400000)));
        await Match(tablet, "agent_saved", ready: reply => reply["status"]!.GetValue<string>() != "loading");
        await Match(tablet, "agent_resume");
        await Match(tablet, "agent_sessions");
        await Match(tablet, "agent_close");
    }

    /// <summary>Sends one example and compares the reply with its acknowledgement example.</summary>
    private async Task Match(Tablet tablet, string name, Func<JsonNode, bool>? ready = null, bool compare = true,
        Action<JsonNode>? change = null)
    {
        var request = Contracts.Read(name);
        change?.Invoke(request);
        var expected = Contracts.Read(name + "_ack");
        // The Host runs an action once per request ID, and some examples share one.
        if (!sentIds.Add(request["requestId"]!.GetValue<string>()))
            request["requestId"] = Guid.NewGuid().ToString();
        var reply = await tablet.Send(request);
        var started = DateTime.UtcNow;
        while (ready is not null && !ready(reply))
        {
            Assert.True(DateTime.UtcNow - started < HostFixture.Limit, $"{name} stayed at {reply.ToJsonString()}.");
            await Task.Delay(20);
            request["requestId"] = Guid.NewGuid().ToString();
            reply = await tablet.Send(request);
        }
        if (compare)
        {
            Assert.Equal(expected["status"]?.GetValue<string>(), reply["status"]?.GetValue<string>());
            EmptyWhereTheExampleIs(expected, reply);
            Assert.True(Shape(expected) == Shape(reply),
                $"{name}_ack\nexample: {Shape(expected)}\nHost:    {Shape(reply)}");
        }
        covered.Add(name);
        covered.Add(name + "_ack");
    }

    /// <summary>An empty list in an example names no item shape, so any items are accepted there.</summary>
    private static void EmptyWhereTheExampleIs(JsonNode? example, JsonNode? reply)
    {
        if (example is JsonArray { Count: 0 } && reply is JsonArray items) items.Clear();
        else if (example is JsonObject fields && reply is JsonObject actual)
            foreach (var (name, value) in fields) EmptyWhereTheExampleIs(value, actual[name]);
    }

    /// <summary>Names and JSON types. An array counts as the set of the shapes of its items.</summary>
    private static string Shape(JsonNode? node) => node switch
    {
        null => "null",
        JsonObject fields => "{" + string.Join(",", fields.OrderBy(field => field.Key, StringComparer.Ordinal)
            .Select(field => $"{field.Key}:{Shape(field.Value)}")) + "}",
        JsonArray items => "[" + string.Join("|", items.Select(Shape).Distinct().Order(StringComparer.Ordinal)) + "]",
        _ => node.GetValueKind() switch
        {
            JsonValueKind.String => "string",
            JsonValueKind.Number => node.ToJsonString().IndexOfAny(['.', 'e', 'E']) < 0 ? "integer" : "number",
            _ => "boolean"
        }
    };

    private static async Task Finished(Tablet tablet)
    {
        var started = DateTime.UtcNow;
        while ((await tablet.Request("tasks_list"))["data"]!["last"]!["state"]!.GetValue<string>() == "running")
        {
            Assert.True(DateTime.UtcNow - started < HostFixture.Limit, "The task did not end.");
            await Task.Delay(20);
        }
    }

    private static readonly string Mail = ProgramCatalogue.Id("Example.Mail_8wekyb3d8bbwe!App");

    private static void Configure(HostFixture host, int web, int api)
    {
        // The three shapes of a piece in the example: with a name, plain and locked.
        host.Configure(ScreenDesk.FileName, new
        {
            version = 1,
            pages = new[]
            {
                new
                {
                    name = "Code",
                    pieces = new object[]
                    {
                        new { id = "program:" + Mail, program = "Mail" }, new { id = "tool:changes" },
                        new { id = "action:pc.sleep" }
                    }
                }
            }
        });
        host.RegisterProjects("Notes");
        host.RegisterAgents();
        // Fails at first. With the file "hold", it says so and waits until it is stopped.
        host.RegisterTasks(("Lint", "task",
                "echo Checking\r\necho 3 done\r\nif not exist hold exit /b 1\r\necho.> waiting\r\nping -n 30 127.0.0.1 >nul"),
            ("Unit", "test", "exit /b 0"), ("Release", "build", "exit /b 0"));
        host.Configure(TargetLaunch.FileName, new { version = 1, targets = new[] { new { slot = 1, path = host.Project } } });
        string script = Path.Combine(host.Root, "script.cmd");
        File.WriteAllText(script, "@exit /b 0\r\n");
        host.Configure(ScriptLaunch.FileName, new
        {
            version = 1,
            scripts = new[]
            {
                new { slot = 1, path = script, sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(script))) }
            }
        });
        host.Configure(MacroLaunch.FileName, new
        {
            version = 1,
            macros = new[] { new { slot = 1, steps = new[] { new { action = "counter.increment" } } } }
        });
        host.Configure(ContextualProfiles.FileName,
            new { version = 1, profiles = new[] { new { process = "notepad", profile = "Escrita" } } });
        host.Configure(LocalServers.FileName, new
        {
            version = 1,
            servers = new object[]
            {
                new { name = "Web app", port = web },
                new { name = "API", port = api, health = "/health" },
                new { name = "Database", port = Unused() }
            }
        });
    }

    private static int Port(TcpListener listener) => ((IPEndPoint)listener.LocalEndpoint).Port;

    private static int Unused()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return Port(listener);
    }

    /// <summary>A development server that answers every health check with an error.</summary>
    private static async Task Fail(TcpListener listener, CancellationToken stop)
    {
        try
        {
            while (true)
            {
                using var client = await listener.AcceptTcpClientAsync(stop);
                var stream = client.GetStream();
                _ = await stream.ReadAsync(new byte[1024], stop);
                await stream.WriteAsync(Encoding.ASCII.GetBytes(
                    "HTTP/1.1 500 Error\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"), stop);
            }
        }
        catch (Exception error) when (error is OperationCanceledException or IOException or SocketException
            or ObjectDisposedException)
        {
            // The test is over.
        }
    }
}
