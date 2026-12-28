using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ShieldBreaker.Host.Tests;

/// <summary>No test reads the real WSL registry or starts wsl.exe.</summary>
public sealed class WslDistributionsTests : IDisposable
{
    private const string Executable = @"C:\Windows\System32\wsl.exe";
    private const string Id = "2bf9f0aa-6f3e-4d1c-9a55-0c6a8b0a4a11";
    private readonly string root = Directory.CreateTempSubdirectory("sb-wsl-").FullName;
    private readonly List<WslEntry> entries = [];
    private readonly List<string> queries = [];
    private readonly List<ProcessStartInfo> started = [];
    private string? defaultId;
    private Func<bool, WslOutput> answer = _ => new(0, []);
    private int reads;

    public void Dispose() => Directory.Delete(root, recursive: true);

    private WslDistributions Wsl(string? executable = Executable, Action<ProcessStartInfo>? start = null) => new(executable,
        () =>
        {
            reads++;
            return new(defaultId, entries);
        },
        (info, _) =>
        {
            queries.Add(string.Join(' ', info.ArgumentList));
            return answer(info.ArgumentList.Contains("--running"));
        },
        start ?? started.Add);

    private void Register(string? name, int flags = 0xF, int state = 1, bool isDefault = false)
    {
        string id = $"{{00000000-0000-0000-0000-{entries.Count:D12}}}";
        if (isDefault) defaultId = id.ToUpperInvariant();
        entries.Add(new(id, name, state, flags));
    }

    private static WslOutput Output(string text, int exit = 0, Encoding? encoding = null) =>
        new(exit, (encoding ?? Encoding.UTF8).GetBytes(text));

    private static JsonNode Data(DevReply reply) => JsonSerializer.SerializeToNode(reply.Data, ProbeProtocol.DisplayReplyOptions)!;

    private static string[] Names(DevReply reply) =>
        Data(reply)["distributions"]!.AsArray().Select(item => item!["name"]!.GetValue<string>()).ToArray();

    private static ProjectSelection Projects(Workspace? selected = null)
    {
        var projects = new ProjectSelection(new WorkspaceRegistry(selected is null ? [] : [selected]), _ => true);
        if (selected is not null) projects.Describe(change: true, selected.Name);
        return projects;
    }

    [Fact]
    public void ListsInstalledDistributionsWithTheirWslVersionAndTheDefaultFirst()
    {
        Register("Ubuntu 24.04", flags: 0x7);
        Register("Debian", isDefault: true);
        Register("alpine");
        Register("Installing", state: 3);
        Register("Removing", state: 4);
        Register("docker-desktop");
        Register("Docker-Desktop-Data");
        entries.Add(new("{no-state}", "Partial", null, 0xF));
        entries.Add(new("{no-flags}", "Zulu", 1, null));
        answer = _ => Output("alpine\r\n");

        var reply = Wsl().List();

        Assert.Equal("ok", reply.Status);
        Assert.Equal("", reply.Log);
        Assert.True(JsonNode.DeepEquals(Data(reply), JsonNode.Parse("""
            {"distributions":[
            {"name":"Debian","version":2,"running":false,"default":true},
            {"name":"alpine","version":2,"running":true,"default":false},
            {"name":"Ubuntu 24.04","version":1,"running":false,"default":false},
            {"name":"Zulu","version":1,"running":false,"default":false}],"truncated":false}
            """)));
        Assert.Equal(["--list --running --quiet"], queries);
    }

    [Fact]
    public void SkipsUnsupportedNamesWithOneConsoleNote()
    {
        foreach (string? name in new[] { null, "", "-d", "tab\tname", "line\nname", new string('x', 65), "\ud800" })
            Register(name);
        entries.Add(new("{number}", 7, 1, 0xF));
        Register(new string('y', 64));
        var wsl = Wsl();

        var first = wsl.List();

        Assert.Equal([new string('y', 64)], Names(first));
        Assert.Equal("WSL: skipped 8 installed distribution(s) with an unsupported name.", first.Log);
        Assert.Equal("", wsl.List().Log);
    }

    [Theory]
    [InlineData("utf-8")]
    [InlineData("utf-8-bom")]
    [InlineData("utf-16")]
    [InlineData("utf-16-bom")]
    public void ReadsRunningNamesInEitherEncoding(string kind)
    {
        Register("Ubuntu");
        Register("Debian");
        Register("Distro ü");
        Encoding encoding = kind.StartsWith("utf-8", StringComparison.Ordinal) ? new UTF8Encoding() : new UnicodeEncoding();
        byte[] bytes = encoding.GetBytes("UBUNTU\r\r\nDistro ü\r\n");
        if (kind.EndsWith("bom", StringComparison.Ordinal))
            bytes = [.. kind == "utf-8-bom" ? Encoding.UTF8.GetPreamble() : Encoding.Unicode.GetPreamble(), .. bytes];
        answer = _ => new(0, bytes);

        var running = Data(Wsl().List())["distributions"]!.AsArray()
            .Where(item => item!["running"]!.GetValue<bool>()).Select(item => item!["name"]!.GetValue<string>());

        Assert.Equal(["Distro ü", "Ubuntu"], running);
    }

    [Fact]
    public void AMessageInsteadOfNamesCountsAsNothingRunningOnlyWhenAPlainListStillWorks()
    {
        Register("Ubuntu");
        answer = runningOnly => runningOnly
            ? Output("Não há distribuições em execução.\r\n", -1, Encoding.Unicode)
            : Output("Ubuntu\r\n");

        var reply = Wsl().List();

        Assert.Equal("ok", reply.Status);
        Assert.False(Data(reply)["distributions"]![0]!["running"]!.GetValue<bool>());
        Assert.Equal(["--list --running --quiet", "--list --quiet"], queries);
    }

    [Fact]
    public void AFailedRunningCheckIsNotGuessed()
    {
        Register("Ubuntu");
        foreach (Func<bool, WslOutput> broken in new Func<bool, WslOutput>[]
        {
            _ => Output("Error code: Wsl/0x80070422\r\n", -1),
            runningOnly => runningOnly ? Output("", -1) : Output("", 0),
            runningOnly => runningOnly ? Output("", -1) : Output("Ubuntu\r\n", -1),
            _ => throw new OperationCanceledException(),
            _ => throw new Win32Exception(),
            _ => throw new IOException()
        })
        {
            answer = broken;
            var reply = Wsl().List();
            Assert.Equal("failed", reply.Status);
            Assert.Null(reply.Data);
            Assert.Equal("WSL: could not check which distributions are running.", reply.Log);
        }
    }

    [Fact]
    public void ReportsNoWslAnUnreadableRegistryAndAnEmptyListWithoutRunningAnything()
    {
        Register("Ubuntu");
        Assert.Equal("wsl_unavailable", Wsl(executable: null).List().Status);
        Assert.Equal("wsl_unavailable", Wsl(executable: null).Open("Ubuntu", Projects()).Status);
        Assert.Equal(0, reads);

        foreach (Exception error in new Exception[] { new IOException(), new UnauthorizedAccessException(), new System.Security.SecurityException() })
        {
            var unreadable = new WslDistributions(Executable, () => throw error, (_, _) => throw error, started.Add);
            Assert.Equal("failed", unreadable.List().Status);
            Assert.Equal("failed", unreadable.Open("Ubuntu", Projects()).Status);
        }

        entries.Clear();
        Register("docker-desktop");
        var empty = Wsl().List();
        Assert.Equal("ok", empty.Status);
        Assert.Empty(Names(empty));
        Assert.Empty(queries);
        Assert.Empty(started);
    }

    [Fact]
    public void KeepsAtMostSixteenEntriesWithinTheReplyFrame()
    {
        for (int i = 0; i < 20; i++) Register($"distro-{i:D2}", isDefault: i == 19);
        var reply = Wsl().List();
        Assert.Equal(16, Names(reply).Length);
        Assert.Equal("distro-19", Names(reply)[0]);
        Assert.True(Data(reply)["truncated"]!.GetValue<bool>());

        entries.Clear();
        for (int i = 0; i < 16; i++) Register($"{i:D2}" + new string('漢', 62));
        var wide = Wsl().List();
        Assert.InRange(Names(wide).Length, 1, 15);
        Assert.True(Data(wide)["truncated"]!.GetValue<bool>());
        var protocol = Protocol(Wsl(), allow: true);
        Assert.InRange(Send(protocol, Request("wsl_list"))!.Body.Length, ProbeProtocol.MaxBytes + 1, 2048);
    }

    [Fact]
    public void OpensTheExactDistributionInTheSelectedProjectOrTheHomeFolder()
    {
        Register("Ubuntu 24.04");
        var workspace = new Workspace("My project", Path.Combine(root, "My project"));

        var home = Wsl().Open("Ubuntu 24.04", Projects());
        var project = Wsl().Open("Ubuntu 24.04", Projects(workspace));

        Assert.Equal("opened", home.Status);
        Assert.True(JsonNode.DeepEquals(Data(home), JsonNode.Parse("""{"distribution":"Ubuntu 24.04","project":null}""")));
        Assert.True(JsonNode.DeepEquals(Data(project), JsonNode.Parse("""{"distribution":"Ubuntu 24.04","project":"My project"}""")));
        Assert.DoesNotContain(root, project.Log);
        Assert.All(started, info =>
        {
            Assert.Equal(Executable, info.FileName);
            Assert.True(info.UseShellExecute);
            Assert.False(info.CreateNoWindow);
            Assert.Equal(ProcessWindowStyle.Normal, info.WindowStyle);
        });
        Assert.Equal(["--distribution", "Ubuntu 24.04", "--cd", "~"], started[0].ArgumentList);
        Assert.Equal(["--distribution", "Ubuntu 24.04", "--cd", workspace.Path], started[1].ArgumentList);
        Assert.Empty(queries);
    }

    [Fact]
    public void OpensOnlyNamesThatTheRegistryStillOffers()
    {
        Register("Ubuntu");
        Register("Installing", state: 3);
        Register("docker-desktop");
        var wsl = Wsl();
        foreach (string name in new[] { "Debian", "ubuntu", "Ubuntu ", "Installing", "docker-desktop" })
            Assert.Equal("not_found", wsl.Open(name, Projects()).Status);
        entries.Clear();
        Assert.Equal("not_found", wsl.Open("Ubuntu", Projects()).Status);
        Assert.Empty(started);

        Register("Ubuntu");
        var refused = Wsl(start: _ => throw new Win32Exception()).Open("Ubuntu", Projects());
        Assert.Equal("failed", refused.Status);
        Assert.Null(refused.Data);
    }

    private static ProbeProtocol Protocol(WslDistributions wsl, bool allow)
    {
        var dev = new DevRequests(new WslListRequest(wsl), new WslOpenRequest(wsl));
        if (allow) Assert.All(dev.Permissions, permission => Assert.True(dev.SetAllowed(permission.Id, true)));
        return new(dev: dev);
    }

    private static byte[] Request(string type, string extra = "") =>
        Encoding.UTF8.GetBytes($$"""{"version":1,"type":"{{type}}","requestId":"{{Id}}"{{extra}}}""");

    private static ProbeProtocol.Reply? Send(ProbeProtocol protocol, byte[] request, ProjectSelection? projects = null) =>
        protocol.Respond(request, authenticated: true, session: new HostSnapshot(false, 1), projects: projects ?? Projects());

    private static JsonNode Fixture(string name) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, name + ".json")))!;

    [Fact]
    public void MatchesTheContractFixtures()
    {
        Register("Ubuntu", isDefault: true);
        Register("Debian", flags: 0x7);
        answer = _ => Output("Ubuntu\r\n");
        var protocol = Protocol(Wsl(), allow: true);
        var projects = Projects(new Workspace("ShieldBreaker", root));

        foreach (string type in new[] { "wsl_list", "wsl_open" })
        {
            var reply = Send(protocol, Encoding.UTF8.GetBytes(Fixture(type).ToJsonString()), projects);
            Assert.NotNull(reply);
            Assert.True(reply.KeepOpen);
            Assert.True(JsonNode.DeepEquals(Fixture(type + "_ack"), JsonNode.Parse(reply.Body)), Encoding.UTF8.GetString(reply.Body));
        }
    }

    [Fact]
    public void BothRequestsNeedTheirOwnGrant()
    {
        Register("Ubuntu");
        var wsl = Wsl();
        var dev = new DevRequests(new WslListRequest(wsl), new WslOpenRequest(wsl));
        var protocol = new ProbeProtocol(dev: dev);
        Assert.Equal(["wsl.open", "wsl.read"], dev.Permissions.Select(permission => permission.Id));

        Assert.Contains("\"blocked\"", Status("wsl_list"));
        Assert.Contains("\"blocked\"", Status("wsl_open", ",\"distribution\":\"Ubuntu\""));
        Assert.Equal(0, reads);
        dev.SetAllowed("wsl.read", true);
        Assert.Contains("\"ok\"", Status("wsl_list"));
        Assert.Contains("\"blocked\"", Status("wsl_open", ",\"distribution\":\"Ubuntu\""));
        Assert.Empty(started);

        string Status(string type, string extra = "") => Encoding.UTF8.GetString(Send(protocol, Request(type, extra))!.Body);
    }

    [Fact]
    public void MalformedRequestsCloseTheConnectionWithoutActing()
    {
        Register("Ubuntu");
        var protocol = Protocol(Wsl(), allow: true);
        foreach (string extra in new[] { ",\"distribution\":\"Ubuntu\"", ",\"more\":1" })
            Assert.Null(Send(protocol, Request("wsl_list", extra)));
        foreach (string extra in new[]
        {
            "", ",\"distribution\":1", ",\"distribution\":null", ",\"distribution\":[\"Ubuntu\"]", ",\"distribution\":\"\"",
            ",\"distribution\":\"--system\"", ",\"distribution\":\"a\\u0000b\"", ",\"distribution\":\"a\\r\\nb\"",
            ",\"distribution\":\"\\ud800\"", $",\"distribution\":\"{new string('x', 65)}\"", ",\"name\":\"Ubuntu\"",
            ",\"distribution\":\"Ubuntu\",\"folder\":\"C:\\\\\"", ",\"distribution\":\"Ubuntu\",\"distribution\":\"Ubuntu\""
        })
        {
            Assert.Null(Send(protocol, Request("wsl_open", extra)));
        }
        Assert.Equal(0, reads);
        Assert.Empty(started);
    }

    [Fact]
    public void TheRunningQueryIsHiddenAndAsksForUtf8()
    {
        var info = WslDistributions.ListStartInfo(Executable, runningOnly: true);
        Assert.Equal(Executable, info.FileName);
        Assert.Equal(["--list", "--running", "--quiet"], info.ArgumentList);
        Assert.False(info.UseShellExecute);
        Assert.True(info.CreateNoWindow);
        Assert.True(info.RedirectStandardInput && info.RedirectStandardOutput && info.RedirectStandardError);
        Assert.Equal("1", info.Environment["WSL_UTF8"]);
        Assert.Equal(["--list", "--quiet"], WslDistributions.ListStartInfo(Executable, runningOnly: false).ArgumentList);
    }

    private static ProcessStartInfo PowerShell(string command)
    {
        var info = WslDistributions.ListStartInfo(
            Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"), runningOnly: false);
        info.ArgumentList.Clear();
        foreach (string argument in new[] { "-NoProfile", "-NonInteractive", "-Command", command })
            info.ArgumentList.Add(argument);
        return info;
    }

    [Fact]
    public void AQueryReturnsItsBytesAndExitCodeAndIsStoppedAtItsLimits()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var generous = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var output = WslDistributions.RunBounded(PowerShell("[Console]::Out.Write('Ubuntu'); exit 3"), generous.Token);
        Assert.Equal(3, output.Exit);
        Assert.Equal("Ubuntu", WslDistributions.Decode(output.Bytes));

        Assert.Throws<IOException>(() =>
            WslDistributions.RunBounded(PowerShell("[Console]::Out.Write('x' * 200000)"), generous.Token));

        var watch = Stopwatch.StartNew();
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        Assert.ThrowsAny<OperationCanceledException>(() =>
            WslDistributions.RunBounded(PowerShell("Start-Sleep 60"), budget.Token));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30));
    }

    [Fact]
    public void ArgumentsWithSpacesSurviveTheShellStart()
    {
        if (!OperatingSystem.IsWindows()) return;
        string folder = Path.Combine(root, "Folder with spaces & (more)");
        string report = Path.Combine(root, "arguments.txt");
        var info = WslDistributions.OpenStartInfo(
            Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
            "Name with \"quotes\"", folder);
        // The helper reports the arguments Windows gave it. The trailing # keeps the rest out of its command.
        string[] helper = ["-NoProfile", "-NonInteractive", "-Command",
            $"[IO.File]::WriteAllLines('{report.Replace("'", "''")}', [Environment]::GetCommandLineArgs()); exit #"];
        for (int i = 0; i < helper.Length; i++) info.ArgumentList.Insert(i, helper[i]);
        info.WindowStyle = ProcessWindowStyle.Hidden;

        using (var process = Process.Start(info)!)
            Assert.True(process.WaitForExit(30_000));

        Assert.Equal(["--distribution", "Name with \"quotes\"", "--cd", folder], File.ReadAllLines(report)[^4..]);
    }
}
