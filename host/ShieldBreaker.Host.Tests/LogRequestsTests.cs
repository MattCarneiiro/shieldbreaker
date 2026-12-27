using System.Text;
using System.Text.Json.Nodes;
using ShieldBreaker.Host.Commands;

namespace ShieldBreaker.Host.Tests;

/// <summary>Reads the output of short-lived batch files through the paired protocol.</summary>
public sealed class LogRequestsTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("shield logs ").FullName;
    private readonly TaskRunner runner;
    private readonly ProjectSelection projects;
    private readonly DevRequests dev;
    private readonly ProbeProtocol protocol;
    private bool available = true;

    private sealed class Clock : TimeProvider
    {
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => 0;
    }

    public LogRequestsTests()
    {
        projects = new(new WorkspaceRegistry([new("ShieldBreaker", folder), new("Other", Path.Combine(folder, "other"))]),
            _ => available);
        runner = new(Environment.SystemDirectory, _ => { }, clock: new Clock());
        dev = new(new LogReadHandler(runner));
        protocol = new(dev: dev);
    }

    public void Dispose()
    {
        runner.Dispose();
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                Directory.Delete(folder, recursive: true);
                return;
            }
            catch (Exception error) when (attempt < 50 && error is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(100);
            }
        }
    }

    private void Start(string body, string name = "Lint", string workspace = "ShieldBreaker")
    {
        string path = Path.Combine(folder, name + ".cmd");
        File.WriteAllText(path, "@echo off\r\n" + body + "\r\n");
        Assert.Equal(RunStart.Started, runner.Start(new(workspace, name, TaskKind.Task, path, []), folder));
    }

    /// <summary>Prints a file exactly as it is.</summary>
    private void Print(byte[] bytes)
    {
        File.WriteAllBytes(Path.Combine(folder, "output.bin"), bytes);
        Start("type output.bin");
    }

    private async Task Finish() => await runner.Completion.WaitAsync(TimeSpan.FromSeconds(30));

    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, name + ".json"));

    private static byte[] Request(string extra) => Encoding.UTF8.GetBytes(
        $"{{\"version\":1,\"type\":\"logs_read\",\"requestId\":\"3b9d5e27-6c41-4f8a-a2d0-7e5f1c8b4a96\"{extra}}}");

    private ProbeProtocol.Reply? Raw(byte[] request) => protocol.Respond(request, authenticated: true,
        session: new HostSnapshot(false, 1), projects: projects);

    private JsonNode Send(byte[] request)
    {
        var reply = Raw(request);
        Assert.NotNull(reply);
        Assert.True(reply.KeepOpen);
        Assert.InRange(reply.Body.Length, 1, LogReadHandler.ReplyBytes);
        return JsonNode.Parse(reply.Body)!;
    }

    private JsonNode Read(string cursor) => Send(Request($",\"cursor\":\"{cursor}\""));

    private static string Text(JsonNode reply) => reply["data"]!["text"]!.GetValue<string>();
    private static string Next(JsonNode reply) => reply["data"]!["cursor"]!.GetValue<string>();
    private static bool Flag(JsonNode reply, string name) => reply["data"]![name]!.GetValue<bool>();

    private void Allow()
    {
        projects.Describe(true, "ShieldBreaker");
        dev.SetAllowed("log.read", true);
    }

    [Fact]
    public async Task FixturesMatchARunningTaskAndReadingNeedsItsGrant()
    {
        Assert.Equal("blocked", Send(Fixture("logs_read"))["status"]!.GetValue<string>());
        var console = new CommandDispatcher(new DevCommands(dev));
        Assert.Equal("log.read [blocked] Read the output of the latest run in the selected project.",
            console.Dispatch("dev.list").Message);
        console.Dispatch("dev.allow log.read");
        Assert.Equal("no_project", Send(Fixture("logs_read"))["status"]!.GetValue<string>());
        projects.Describe(true, "ShieldBreaker");
        Assert.Equal("no_run", Send(Fixture("logs_read"))["status"]!.GetValue<string>());

        Start("echo Checking\r\necho 3 done\r\nping -n 20 127.0.0.1 >nul");
        for (int attempt = 0; attempt < 100 && !runner.Output().Contains("3 done\r\n"); attempt++) await Task.Delay(50);
        var reply = Send(Fixture("logs_read"));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Fixture("logs_read_ack")), reply), reply.ToJsonString());
        Assert.Equal("", Text(Read(Next(reply))));

        console.Dispatch("dev.revoke log.read");
        Assert.Equal("blocked", Read("1:18")["status"]!.GetValue<string>());
    }

    [Fact]
    public async Task OnlyTheSelectedProjectCanReadItsRun()
    {
        Allow();
        Start("echo private", workspace: "Other");
        await Finish();
        Assert.Equal("no_run", Read("0:0")["status"]!.GetValue<string>());
        projects.Describe(true, "Other");
        Assert.Equal("private\n", Text(Read("0:0")));
        available = false;
        Assert.Equal("no_project", Read("0:0")["status"]!.GetValue<string>());
    }

    [Fact]
    public async Task ANewRunStartsOverAndOnlyTheFirstReadIsLogged()
    {
        Allow();
        Start("echo one");
        await Finish();
        Assert.Equal("Tablet logs_read: reading Lint in ShieldBreaker.", Raw(Request(",\"cursor\":\"0:0\""))!.LogMessage);
        var first = Read("0:0");
        Assert.Equal("1:5", Next(first));
        Assert.Equal("", Raw(Request(",\"cursor\":\"1:5\""))!.LogMessage);
        Assert.Equal("", Text(Read("1:5")));

        Start("echo second run\r\nexit /b 3");
        await Finish();
        var second = Read("1:5");
        Assert.Equal("second run\n", Text(second));
        Assert.StartsWith("2:", Next(second));
        Assert.False(Flag(second, "skipped"));
        Assert.Equal(("failed", 3), (second["data"]!["run"]!["state"]!.GetValue<string>(),
            second["data"]!["run"]!["exitCode"]!.GetValue<int>()));
        // A position that this run never reached starts over too.
        Assert.Equal("second run\n", Text(Read("2:999999999999999999")));
    }

    [Fact]
    public async Task PartsJoinWithoutLosingOrRepeatingText()
    {
        Allow();
        // Odd lengths put the part limits inside characters of two, three and four bytes.
        string expected = string.Concat(Enumerable.Range(0, 700).Select(i => $"{i} \"é漢\\😀\"\n"));
        Assert.InRange(Encoding.UTF8.GetByteCount(expected), 9_000, LogReadHandler.FirstBytes);
        Print(Encoding.UTF8.GetBytes(expected));
        await Finish();
        var text = new StringBuilder();
        string cursor = "0:0";
        int parts = 0;
        JsonNode reply;
        do
        {
            reply = Read(cursor);
            Assert.False(Flag(reply, "skipped"));
            text.Append(Text(reply));
            cursor = Next(reply);
            Assert.InRange(++parts, 1, 50);
        } while (Flag(reply, "more"));
        Assert.True(parts > 1);
        Assert.Equal(expected, text.ToString());
    }

    [Fact]
    public async Task ALongRunStartsNearItsEndAndSaysThatOutputIsMissing()
    {
        Allow();
        Print(Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("漢", 40_000)) + "END"));
        await Finish();
        var reply = Read("0:0");
        Assert.True(Flag(reply, "skipped"));
        Assert.DoesNotContain('\uFFFD', Text(reply));
        int length = Text(reply).Length;
        while (Flag(reply, "more"))
        {
            reply = Read(Next(reply));
            Assert.False(Flag(reply, "skipped"));
            Assert.DoesNotContain('\uFFFD', Text(reply));
            length += Text(reply).Length;
        }
        Assert.EndsWith("END", Text(reply));
        Assert.InRange(length, LogReadHandler.FirstBytes / 3 - 2, LogReadHandler.FirstBytes / 3 + 4);
        // A reader that fell behind the 64 KiB buffer continues at the oldest output that is left.
        Assert.True(Flag(Read("1:3"), "skipped"));
        Assert.DoesNotContain('\uFFFD', Text(Read("1:3")));
    }

    [Fact]
    public async Task ControlCharactersNeverReachTheTabletAndBadBytesStillFit()
    {
        Allow();
        byte[] noise = [.. Enumerable.Range(0, 12_000).Select(i => (byte)(i * 7))];
        Print([.. "a\u001b[31mb\tc\u0007\u0085\r\n"u8, .. noise]);
        await Finish();
        var reply = Read("0:0");
        Assert.StartsWith("a[31mb\tc\n", Text(reply));
        for (int parts = 0; ; parts++)
        {
            Assert.DoesNotContain(Text(reply), c => char.IsControl(c) && c is not ('\n' or '\t'));
            if (!Flag(reply, "more")) break;
            Assert.InRange(parts, 0, 50);
            Assert.NotEqual(Next(reply), Next(reply = Read(Next(reply))));
        }
        Assert.Equal($"1:{noise.Length + 14}", Next(reply));
    }

    [Theory]
    [InlineData("")]
    [InlineData(",\"cursor\":0")]
    [InlineData(",\"cursor\":null")]
    [InlineData(",\"cursor\":\"\"")]
    [InlineData(",\"cursor\":\"1\"")]
    [InlineData(",\"cursor\":\"1:\"")]
    [InlineData(",\"cursor\":\"1:-1\"")]
    [InlineData(",\"cursor\":\"01:1\"")]
    [InlineData(",\"cursor\":\"1:1\\n\"")]
    [InlineData(",\"cursor\":\"1:9999999999999999999\"")]
    [InlineData(",\"cursor\":\"0:0\",\"file\":\"a.log\"")]
    public void MalformedRequestsCloseTheConnection(string extra)
    {
        Allow();
        Assert.Null(Raw(Request(extra)));
    }
}
