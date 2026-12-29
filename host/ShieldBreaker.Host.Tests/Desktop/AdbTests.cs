using System.Diagnostics;
using ShieldBreaker.Host.Desktop;

namespace ShieldBreaker.Host.Tests.Desktop;

public class AdbTests
{
    private static readonly string Tools = Path.Combine(Path.GetTempPath(), "sb-tools");
    private static readonly string OnPath = Path.Combine(Tools, "adb.exe");
    private static readonly string Chosen = Path.Combine(Tools, "chosen", "adb.exe");

    [Fact]
    public void PrefersTheOwnersChoiceAndOtherwiseSearchesAbsoluteFoldersOfPath()
    {
        if (!OperatingSystem.IsWindows()) return;
        bool Exists(string path) => path == OnPath || path == Chosen;
        string path = string.Join(Path.PathSeparator, ".", "relative", @"\\server\share", $"\"{Tools}\"");

        Assert.Equal(Chosen, AdbLocation.Find(Chosen, path, Exists));
        Assert.Equal(OnPath, AdbLocation.Find(null, path, Exists));
        Assert.Equal(OnPath, AdbLocation.Find(Path.Combine(Tools, "gone", "adb.exe"), path, Exists));
        Assert.Null(AdbLocation.Find(null, ".;relative", _ => true));
        Assert.Null(AdbLocation.Find(null, null, _ => true));
    }

    [Theory]
    [InlineData(@"adb.exe")]
    [InlineData(@"tools\adb.exe")]
    [InlineData(@"\\server\share\adb.exe")]
    [InlineData(@"C:\tools\other.exe")]
    public void AcceptsOnlyAnAbsoluteLocalAdb(string path) => Assert.False(AdbLocation.IsUsable(path, _ => true));

    [Fact]
    public void RunsWithoutAWindowWithSeparateArgumentsAndTheSameEnvironment()
    {
        var info = new AdbProcess(OnPath).StartInfo(["-s", "A B", "reverse", "--list"]);

        Assert.False(info.UseShellExecute);
        Assert.True(info.CreateNoWindow);
        Assert.Empty(info.Arguments);
        Assert.Equal(["-s", "A B", "reverse", "--list"], info.ArgumentList);
        Assert.Equal(Environment.GetEnvironmentVariable("ANDROID_ADB_SERVER_PORT"),
            info.Environment.TryGetValue("ANDROID_ADB_SERVER_PORT", out var port) ? port : null);
    }

    [Fact]
    public async Task ReturnsTheExitCodeAndBothOutputs()
    {
        if (!OperatingSystem.IsWindows()) return;

        var result = await Shell().Run(CancellationToken.None, "/d", "/c", "echo out&echo err>&2&exit /b 3");

        Assert.Equal(3, result.ExitCode);
        Assert.Contains("out", result.Output);
        Assert.Contains("err", result.Error);
    }

    [Fact]
    public async Task StopsACommandThatDoesNotAnswerInTime()
    {
        if (!OperatingSystem.IsWindows()) return;
        var adb = Shell(TimeSpan.FromMilliseconds(500));

        var result = await adb.Run(CancellationToken.None, "/d", "/c", "ping", "-n", "6", "127.0.0.1");

        Assert.Equal(AdbResult.NoAnswer, result.ExitCode);
    }

    [Fact]
    public async Task DoesNotWaitForAProgramThatKeepsTheOutputOpen()
    {
        if (!OperatingSystem.IsWindows()) return;
        var clock = Stopwatch.StartNew();

        // As the adb server does, the child outlives the command and holds its pipes.
        var result = await Shell().Run(CancellationToken.None, "/d", "/c", "start", "/b", "ping", "-n", "9",
            "127.0.0.1");

        Assert.Equal(0, result.ExitCode);
        Assert.InRange(clock.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(6));
    }

    [Fact]
    public async Task ReportsAProgramThatDoesNotStart()
    {
        var result = await new AdbProcess(OnPath + ".missing").Run(CancellationToken.None, "version");

        Assert.Equal(AdbResult.NotStarted, result.ExitCode);
    }

    private static AdbProcess Shell(TimeSpan? limit = null) =>
        new(Path.Combine(Environment.SystemDirectory, "cmd.exe"), limit);
}
