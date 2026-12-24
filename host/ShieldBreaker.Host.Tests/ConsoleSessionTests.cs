using ShieldBreaker.Host.Commands;

namespace ShieldBreaker.Host.Tests;

public class ConsoleSessionTests
{
    private readonly ManualClock clock = new();

    [Fact]
    public void RecoversFromUnknownInputAndStopsReadingAfterExit()
    {
        var runtime = new HostRuntime(clock);
        var dispatcher = new CommandDispatcher(new HostCommands(runtime));
        var session = new ConsoleSession(dispatcher, runtime);
        using var input = new StringReader("unknown\n\n HOST.Status \nhost.exit\nunused");
        using var output = new StringWriter { NewLine = "\n" };

        session.Run(input, output, showPrompt: false);

        Assert.Equal("unused", input.ReadLine());
        Assert.Equal(
            "ShieldBreaker Host started.\n" +
            "Commands: host.status, host.connection, host.uptime, host.exit\n" +
            "Unknown command. Commands: host.status, host.connection, host.uptime, host.exit\n" +
            "Host is running.\n" +
            "ShieldBreaker Host stopped after 0s.\n",
            output.ToString());
    }

    [Fact]
    public void ConnectionReadsTheCurrentListenerStateWithoutChangingHostStatus()
    {
        var runtime = new HostRuntime(clock);
        var local = new CommandDispatcher(new HostCommands(runtime));
        Assert.Equal("Connection: off.", local.Dispatch("host.connection").Message);
        var state = ConnectionState.WaitingWifi;
        var dispatcher = new CommandDispatcher(new HostCommands(runtime, () => state));
        Assert.Equal("Connection: waiting on Wi-Fi.", dispatcher.Dispatch("host.connection").Message);
        state = ConnectionState.ConnectedWifi;
        Assert.Equal("Connection: connected via Wi-Fi.", dispatcher.Dispatch(" HOST.CONNECTION ").Message);
        state = ConnectionState.ConnectedUsb;
        Assert.Equal("Connection: connected via USB.", dispatcher.Dispatch("host.connection").Message);
        state = ConnectionState.WaitingUsb;
        Assert.Equal("Connection: waiting on USB.", dispatcher.Dispatch("host.connection").Message);
        state = ConnectionState.UsbDiagnostic;
        Assert.Equal("Connection: USB diagnostics only.", dispatcher.Dispatch("host.connection").Message);
        Assert.Equal("Host is running.", dispatcher.Dispatch("host.status").Message);
    }

    [Fact]
    public void EndOfInputStopsAnInteractiveSession()
    {
        var runtime = new HostRuntime(clock);
        var session = new ConsoleSession(new CommandDispatcher(new HostCommands(runtime)), runtime);
        using var output = new StringWriter();

        session.Run(TextReader.Null, output, showPrompt: true);

        Assert.Contains("> ShieldBreaker Host stopped after 0s.", output.ToString());
    }

    [Fact]
    public void UptimeAndShutdownUseTheSameStartEvenWhenTheHandlerIsCreatedLater()
    {
        clock.Advance(TimeSpan.FromDays(2));
        var runtime = new HostRuntime(clock);
        clock.Advance(TimeSpan.FromSeconds(59));
        var dispatcher = new CommandDispatcher(new HostCommands(runtime));
        Assert.Equal("Uptime: 0d 0h 0m 59s", dispatcher.Dispatch("host.uptime").Message);
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal("Uptime: 0d 0h 1m 0s", dispatcher.Dispatch("host.uptime").Message);

        clock.Advance(TimeSpan.FromDays(1));
        using var input = new StringReader("host.uptime\nhost.exit");
        using var output = new StringWriter();
        new ConsoleSession(dispatcher, runtime).Run(input, output, showPrompt: false);

        Assert.Contains("Uptime: 1d 0h 1m 0s", output.ToString());
        Assert.Contains("stopped after 86460s.", output.ToString());
        Assert.Equal(TimeSpan.Zero, new HostRuntime(clock).Uptime);
    }

    private sealed class ManualClock : TimeProvider
    {
        private long ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => ticks;
        public void Advance(TimeSpan delta) => ticks += delta.Ticks;
    }
}
