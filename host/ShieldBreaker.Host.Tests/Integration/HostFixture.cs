using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ShieldBreaker.Host.Tests.Integration;

/// <summary>
/// The Host as Program.cs puts it together, on a temporary configuration folder, a free port and a pairing made in
/// memory. Everything that would act on this PC is replaced, and the console is the real one.
/// </summary>
internal sealed class HostFixture : IAsyncDisposable
{
    internal const string ProjectName = "ShieldBreaker";
    internal static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    private readonly string root = Directory.CreateTempSubdirectory("sb-int-").FullName;
    private readonly X509Certificate2 peer = NewCertificate();
    private readonly Pairing pairing;
    private readonly ConsoleInput input = new();
    private readonly List<string> actions = [];
    private ProbeServer? server;
    private HostServices? services;
    private Task console = Task.CompletedTask;
    private int sessions;
    private long looks;
    private bool stopped;

    internal HostFixture()
    {
        Settings = Directory.CreateDirectory(Path.Combine(root, "config")).FullName;
        Project = Directory.CreateDirectory(Path.Combine(root, "project")).FullName;
        pairing = new Pairing(NewCertificate(), peer.GetCertHashString(HashAlgorithmName.SHA256));
        Devices = FakeDevices();
    }

    internal string Root => root;
    internal string Settings { get; }
    internal string Project { get; }
    internal HostDevices Devices { get; set; }
    internal HostLog Output { get; } = new();
    internal FakeAgent Codex { get; } = new(AgentKind.Codex);
    internal FakeAgent Claude { get; } = new(AgentKind.ClaudeCode);
    internal ProbeServer Server => server!;
    internal HostServices Services => services!;

    /// <summary>What the Host asked the fake PC to do.</summary>
    internal string[] Actions
    {
        get { lock (actions) return [.. actions]; }
    }

    internal void Configure(string file, object content) =>
        File.WriteAllText(Path.Combine(Settings, file), JsonSerializer.Serialize(content));

    internal void RegisterProjects(params string[] others)
    {
        var workspaces = new List<object> { new { name = ProjectName, path = Project } };
        workspaces.AddRange(others.Select(name =>
            new { name, path = Directory.CreateDirectory(Path.Combine(root, name)).FullName }));
        Configure(WorkspaceRegistry.FileName, new { version = 1, workspaces });
    }

    /// <summary>One agent of each kind. The program only has to exist, because the adapters are fake.</summary>
    internal void RegisterAgents()
    {
        string program = Path.Combine(root, "agent.exe");
        File.WriteAllText(program, "");
        Configure(AgentConfiguration.FileName, new
        {
            version = 1,
            agents = new[]
            {
                new { name = "Codex", kind = "codex", program, access = "read" },
                new { name = "Claude", kind = "claude_code", program, access = "write" }
            }
        });
    }

    /// <summary>Writes a batch file in the project and registers it as a command of one kind.</summary>
    internal void RegisterTasks(params (string Name, string Kind, string Body)[] tasks)
    {
        var entries = tasks.Select(task =>
        {
            string program = Path.Combine(Project, task.Name + ".cmd");
            File.WriteAllText(program, "@echo off\r\n" + task.Body.ReplaceLineEndings("\r\n") + "\r\n");
            return new { workspace = ProjectName, name = task.Name, kind = task.Kind, program, args = Array.Empty<string>() };
        }).ToArray();
        Configure(TaskLaunch.FileName, new { version = 1, tasks = entries });
    }

    internal async Task Start()
    {
        var runtime = new HostRuntime(TimeProvider.System);
        services = new HostServices(Settings, Output, paired: true, Devices);
        server = services.CreateServer(runtime, pairing, wifi: null, port: 0);
        var session = new ConsoleSession(services.CreateCommands(runtime, () => server.State), runtime);
        console = Task.Factory.StartNew(() => session.Run(input, Output, showPrompt: false),
            TaskCreationOptions.LongRunning);
        await input.Ready();
    }

    /// <summary>Types a line in the console and returns what was printed until the console asked for the next one.</summary>
    internal async Task<string> Command(string line)
    {
        int from = Output.ToString().Length;
        input.Enter(line);
        await input.Ready();
        return Output.ToString()[from..];
    }

    /// <summary>A paired connection that has sent nothing yet.</summary>
    internal Task<Tablet> Connect() => Tablet.Connect(Server.Port, peer, pairing.HostPin);

    /// <summary>A session opened by a heartbeat, after the Host has ended the earlier ones.</summary>
    internal async Task<Tablet> Open()
    {
        await Ended();
        var tablet = await Connect();
        await tablet.Request("heartbeat");
        sessions++;
        return tablet;
    }

    internal async Task Close(Tablet tablet)
    {
        tablet.Dispose();
        await Ended();
    }

    private Task Ended() => Until(() => Output.Count("Paired session closed.") >= sessions, "the session to close");

    /// <summary>Exits as Program.cs does: the console ends, then the server, then the services.</summary>
    internal async Task Stop()
    {
        if (stopped || server is null) return;
        stopped = true;
        input.Enter("host.exit");
        await console.WaitAsync(Limit);
        await server.DisposeAsync();
        services!.Dispose();
    }

    internal static async Task Until(Func<bool> condition, string what)
    {
        var started = DateTime.UtcNow;
        while (!condition())
        {
            Assert.True(DateTime.UtcNow - started < Limit, $"Timed out waiting for {what}.");
            await Task.Delay(20);
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await Stop();
        }
        finally
        {
            pairing.Dispose();
            peer.Dispose();
            // A killed process can hold its working folder for a moment.
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    Directory.Delete(root, recursive: true);
                    break;
                }
                catch (Exception error) when (attempt < 100 && error is IOException or UnauthorizedAccessException)
                {
                    await Task.Delay(50);
                }
            }
        }
    }

    private HostDevices FakeDevices()
    {
        var docker = new FakeDocker();
        docker.Answer = (request, _) => request.Method == HttpMethod.Post
            ? FakeDocker.Json("", System.Net.HttpStatusCode.NoContent)
            : FakeDocker.Json(FakeDocker.List(
                FakeDocker.Container(0x3f2a9c1b7d4e, "web", "running", "nginx:alpine"),
                FakeDocker.Container(0xa1b2c3d4e5f6, "database", "exited", "postgres:17")));
        return new HostDevices
        {
            SendShortcut = shortcut => Did($"shortcut {shortcut}"),
            SendMediaKey = key => Did($"media {key}"),
            Power = new(() => Did("lock"), () => Did("screen off"), () => Did("sleep")),
            Audio = (level, muted) => Did($"audio {level} {muted}") ? new(level ?? 42, muted ?? false) : null,
            StartApplication = application => Did($"start {application}"),
            OpenTarget = target => Did($"open slot {target.Slot}"),
            StartScript = _ =>
            {
                Did("script");
                return Task.FromResult(0);
            },
            MacroConditions = new MacroEnvironment(_ => false, _ => false, () => new TimeOnly(12, 0), () => "notepad"),
            Foreground = () => "notepad",
            Input = new(inputs =>
            {
                Did($"input {inputs.Length}");
                return (uint)inputs.Length;
            }, _ => false, () => false, () => false, () => false),
            Programs = new(() =>
            [
                new("{6D809377-6AF0-444B-8957-A3773F02200E}\\Example\\editor.exe", "Example editor", null),
                new("Example.Mail_8wekyb3d8bbwe!App", "Mail", null)
            ], _ => Did("program")),
            PcStatus = () =>
            {
                // The processor was busy a quarter of the time since the reading before.
                long look = Interlocked.Increment(ref looks);
                return new(look * 300, look * 400, 6L << 30, 16L << 30, 200L << 30, 931L << 30, 93784, 76, true);
            },
            Docker = () => new DockerEngine(docker),
            Wsl = () => new WslDistributions(Path.Combine(root, "wsl.exe"),
                () => new("{a}", [new("{a}", "Ubuntu", 1, 0x8), new("{b}", "Debian", 1, 0)]),
                (_, _) => new(0, "Ubuntu\r\n"u8.ToArray()), _ => Did("wsl")),
            VsCode = () => new VsCodeOpen([Path.Combine(root, "Code.exe")], _ => true, _ => Did("vscode")),
            Git = () => _ => new GitResult("ok", new GitSummary("feature/example", false, 1, 2, 3, 0)),
            GitChanges = () => new FakeGitChanges
            {
                Changes = [new("src/Parser.cs", true, "modified", 1, 1, false), new("docs/logo.png", false, "modified", 0, 0, true)]
            },
            Agents = () => [Codex, Claude]
        };
    }

    private bool Did(string what)
    {
        lock (actions) actions.Add(what);
        return true;
    }

    private static X509Certificate2 NewCertificate()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=Integration fixture", rsa, HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        var now = DateTimeOffset.UtcNow;
        using var generated = request.CreateSelfSigned(now.AddDays(-1), now.AddDays(1));
        // Schannel needs credentials backed by a Windows key container.
        return X509CertificateLoader.LoadPkcs12(generated.Export(X509ContentType.Pfx), (string?)null);
    }

    /// <summary>Feeds the console one line at a time and tells when it waits for the next one.</summary>
    private sealed class ConsoleInput : TextReader
    {
        private readonly BlockingCollection<string> lines = [];
        private readonly SemaphoreSlim reading = new(0);

        public override string? ReadLine()
        {
            reading.Release();
            return lines.Take();
        }

        internal void Enter(string line) => lines.Add(line);

        internal async Task Ready() => Assert.True(await reading.WaitAsync(Limit), "The console did not answer.");
    }
}

/// <summary>What the Host printed. Any thread may write.</summary>
internal sealed class HostLog : TextWriter
{
    private readonly StringBuilder text = new();

    public override Encoding Encoding => Encoding.UTF8;

    public override void Write(char value)
    {
        lock (text) text.Append(value);
    }

    public override void Write(string? value)
    {
        lock (text) text.Append(value);
    }

    public override void WriteLine(string? value)
    {
        lock (text) text.Append(value).Append(NewLine);
    }

    public override string ToString()
    {
        lock (text) return text.ToString();
    }

    internal int Count(string part) => ToString().Split(part).Length - 1;
}
