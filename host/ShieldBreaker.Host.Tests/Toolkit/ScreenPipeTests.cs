using System.Diagnostics;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json.Nodes;
using ShieldBreaker.Host.Toolkit;

namespace ShieldBreaker.Host.Tests.Toolkit;

public sealed class ScreenPipeTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);
    private readonly string name = $"ShieldBreaker.Test.{Guid.NewGuid():N}";
    private readonly List<string> log = [];

    [Fact]
    public async Task EachConnectionCarriesOneRequestAndOneAnswer()
    {
        using var pipe = Echo();

        for (int number = 0; number < 20; number++)
        {
            Assert.Equal($"got {number}", await Ask($"{number}"));
        }
        var together = await Task.WhenAll(Enumerable.Range(0, 30).Select(number => Ask($"{number}")));

        Assert.Equal(Enumerable.Range(0, 30).Select(number => $"got {number}"), together);
        Assert.Empty(log);
    }

    [Fact]
    public async Task OnlyThisUserOnThisPcMayOpenIt()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var pipe = Echo();
        await using var client = await Connect();
        var security = client.GetAccessControl();
        var user = WindowsIdentity.GetCurrent().User!;

        Assert.Equal(user, security.GetOwner(typeof(SecurityIdentifier)));
        // NU is every logon over the network, the same account from another PC too.
        Assert.Equal($"D:P(D;;0x1f019f;;;NU)(A;;0x1f019f;;;{user.Value})",
            security.GetSecurityDescriptorSddlForm(AccessControlSections.Access));
    }

    [Fact]
    public async Task ALargeRequestAndAnswerArriveWhole()
    {
        using var pipe = Echo();
        string text = new('x', ScreenPipe.MostBytes - 4);

        Assert.Equal($"got {text}", await Ask(text));
    }

    [Fact]
    public async Task MuteClientsLeaveTheOthersServedAndAreDropped()
    {
        using var pipe = Echo(TimeSpan.FromSeconds(1));
        var mute = new List<NamedPipeClientStream>();
        for (int number = 0; number < 4; number++) mute.Add(await Connect());
        await mute[0].WriteAsync("half a request"u8.ToArray());

        var time = Stopwatch.StartNew();
        Assert.Equal("got now", await Ask("now"));
        Assert.True(time.Elapsed < TimeSpan.FromSeconds(1), "A mute client held up another one.");

        foreach (var client in mute)
        {
            Assert.Equal(0, await client.ReadAsync(new byte[1]).AsTask().WaitAsync(Limit));
            await client.DisposeAsync();
        }
    }

    [Fact]
    public async Task ASlotFreesAfterMoreSlowClientsThanSlots()
    {
        using var pipe = Echo(TimeSpan.FromMilliseconds(300));
        var mute = new List<Task<NamedPipeClientStream>>();
        for (int number = 0; number < 12; number++) mute.Add(Connect());

        Assert.Equal("got late", await Ask("late"));

        foreach (var client in await Task.WhenAll(mute)) await client.DisposeAsync();
    }

    [Fact]
    public async Task JunkAndAClientThatLeavesOrNeverReadsDoNoHarm()
    {
        using var pipe = new ScreenPipe(name, request => request.Span.SequenceEqual("big"u8)
            ? new byte[ScreenPipe.MostBytes] : request.Span.SequenceEqual("throw"u8)
            ? throw new InvalidOperationException("secret") : request.Span.SequenceEqual("junk"u8)
            ? null : "fine"u8.ToArray(), log.Add, TimeSpan.FromMilliseconds(500));

        // Nothing at all, then gone.
        await (await Connect()).DisposeAsync();
        // Far more than 64 KB without an end of line.
        await using (var flood = await Connect())
        {
            await Assert.ThrowsAnyAsync<IOException>(async () =>
            {
                for (int number = 0; number < 100; number++)
                {
                    await flood.WriteAsync(new byte[16 * 1024]).AsTask().WaitAsync(Limit);
                }
            });
        }
        await using var deaf = await Connect();
        await deaf.WriteAsync("big\n"u8.ToArray()).AsTask().WaitAsync(Limit);
        await Assert.ThrowsAsync<IOException>(() => Ask("junk"));
        await Assert.ThrowsAsync<IOException>(() => Ask("throw"));

        Assert.Equal("fine", await Ask("hello"));
        Assert.Equal("A request of the toolkit failed: InvalidOperationException.", Assert.Single(log));
    }

    [Fact]
    public async Task AClosedPipeAnswersNobodyAndTheNextOneTakesTheName()
    {
        Echo().Dispose();
        // The listening end closes right after the call.
        await Task.Delay(200);
        await Assert.ThrowsAsync<TimeoutException>(() =>
            ScreenPipe.Ask(name, "x"u8.ToArray(), TimeSpan.FromMilliseconds(200), Limit));

        using var pipe = Echo();
        Assert.Equal("got again", await Ask("again"));
    }

    [Fact]
    public void TheNameBelongsToTheUser() =>
        Assert.StartsWith(OperatingSystem.IsWindows() ? "ShieldBreaker.Screen.S-1-" : "ShieldBreaker.Screen.",
            ScreenPipe.UserName);

    [Fact]
    public async Task AToolCallGoesThroughTheRealPipeToTheScreen()
    {
        var desk = new FakeScreenDesk();
        var toolkit = new ScreenToolkit(() => desk, log.Add);
        using var pipe = new ScreenPipe(name, toolkit.Answer, log.Add);
        var output = new StringWriter();

        await ToolkitProcess.Serve(name).Run(new StringReader(
            """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"screen_write","arguments":{"pages":[{"name":"Só código","pieces":[{"id":"program:a1"}]}]}}}"""),
            output);

        var result = JsonNode.Parse(output.ToString())!["result"]!;
        Assert.False((bool)result["isError"]!);
        Assert.Equal("Só código", desk.Current.Pages[0].Name);
        Assert.Equal("app.screen", (string)result["structuredContent"]!["permissionsAllowed"]![0]!);
    }

    [Fact]
    public async Task TheRealProcessPassesACallOnAndSaysWhenTheProgramIsClosed()
    {
        var toolkit = new ScreenToolkit(() => new FakeScreenDesk(), log.Add);
        var info = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, UseShellExecute = false, CreateNoWindow = true
        };
        foreach (var argument in new[]
        {
            Path.Combine(AppContext.BaseDirectory, "ShieldBreaker.Host.dll"), "--toolkit", "--pipe", name
        })
        {
            info.ArgumentList.Add(argument);
        }
        using var process = Process.Start(info)!;
        try
        {
            async Task<JsonNode> Call(string request)
            {
                await process.StandardInput.WriteAsync(request + "\n");
                await process.StandardInput.FlushAsync();
                string? line = await process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(30));
                return JsonNode.Parse(line!)!["result"]!;
            }
            const string Read = """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"screen_read"}}""";

            await Call("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-11-25"}}""");
            var closed = await Call(Read);
            Assert.True((bool)closed["isError"]!);
            Assert.Equal(ToolkitProcess.Closed, (string)closed["structuredContent"]!["error"]!);

            using var pipe = new ScreenPipe(name, toolkit.Answer, log.Add);
            var open = await Call(Read);
            Assert.False((bool)open["isError"]!);
            Assert.Empty(open["structuredContent"]!["pages"]!.AsArray());

            process.StandardInput.Close();
            await process.WaitForExitAsync().WaitAsync(Limit);
            Assert.Equal(0, process.ExitCode);
        }
        finally
        {
            // Only the process that this test started.
            if (!process.HasExited) process.Kill();
        }
    }

    private ScreenPipe Echo(TimeSpan? patience = null) =>
        new(name, request => [.. "got "u8, .. request.Span], log.Add, patience);

    private async Task<string> Ask(string request) => Encoding.UTF8.GetString(
        await ScreenPipe.Ask(name, Encoding.UTF8.GetBytes(request), Limit, Limit));

    private async Task<NamedPipeClientStream> Connect()
    {
        var client = new NamedPipeClientStream(".", name, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await client.ConnectAsync((int)Limit.TotalMilliseconds);
        return client;
    }
}
