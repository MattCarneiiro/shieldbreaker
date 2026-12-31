using System.Globalization;
using System.Runtime.Versioning;
using ShieldBreaker.Host.Desktop;

namespace ShieldBreaker.Host.Tests.Desktop;

/// <summary>The log, the settings, Start with Windows, the risk notes and the single instance.</summary>
public sealed class ProgramStateTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("sb-desktop-").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    [Fact]
    public void LogKeepsTheLatestThousandLines()
    {
        var log = new LogBuffer(new Clock());
        for (int i = 1; i <= LogBuffer.MaxLines + 5; i++) log.WriteLine(i.ToString(CultureInfo.InvariantCulture));

        var lines = log.Lines();

        Assert.Equal(LogBuffer.MaxLines, lines.Length);
        Assert.Equal("03:04:05  6", lines[0]);
        Assert.Equal("03:04:05  1005", lines[^1]);
        Assert.Equal(1005, log.Version);
    }

    [Fact]
    public void LogShowsOnlyWholeLinesAndCutsVeryLongOnes()
    {
        var log = new LogBuffer(new Clock());
        log.Write("half");
        log.Write(' ');
        Assert.Empty(log.Lines());

        log.Write("done\r\nnext");
        log.WriteLine(new string('x', 5000));

        var lines = log.Lines();
        Assert.Equal("03:04:05  half done", lines[0]);
        Assert.Equal("03:04:05  ".Length + LogBuffer.MaxLineChars, lines[1].Length);
    }

    private string Settings => Path.Combine(folder, "ShieldBreaker", PreferencesStore.FileName);

    [Fact]
    public void SettingsStartWithWifiOffAndSurviveARestart()
    {
        var store = new PreferencesStore(Settings);
        Assert.Equal((new DesktopPreferences(), (string?)null), store.Load());

        Assert.True(store.Save(new(Wifi: true, Adb: @"C:\tools\adb.exe")));

        Assert.Equal((new DesktopPreferences(true, @"C:\tools\adb.exe"), (string?)null), new PreferencesStore(Settings).Load());
        Assert.Equal([Settings], Directory.GetFiles(Path.GetDirectoryName(Settings)!));
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{\"version\":1,\"wifi\":true}")]
    [InlineData("{\"version\":2,\"wifi\":true,\"adb\":null}")]
    [InlineData("{\"version\":1,\"wifi\":\"yes\",\"adb\":null}")]
    [InlineData("{\"version\":1,\"wifi\":true,\"adb\":1}")]
    [InlineData("{\"version\":1,\"wifi\":true,\"adb\":null,\"other\":1}")]
    [InlineData("{\"version\":1,\"wifi\":false,\"wifi\":true,\"adb\":null}")]
    public void InvalidSettingsKeepWifiOff(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Settings)!);
        File.WriteAllText(Settings, content);

        var (preferences, warning) = new PreferencesStore(Settings).Load();

        Assert.Equal(new DesktopPreferences(), preferences);
        Assert.Contains("Wi-Fi is off", warning);
    }

    private sealed class RunKey : IRunKey
    {
        internal string? Value;
        internal int Writes;
        public string? Read() => Value;

        public void Write(string command)
        {
            Value = command;
            Writes++;
        }

        public void Delete() => Value = null;
    }

    [Fact]
    public void StartWithWindowsStartsOffAndAddsOneQuotedEntry()
    {
        var key = new RunKey();
        var startup = new StartupSwitch(key, @"C:\Program Files\ShieldBreaker\host\ShieldBreaker.Desktop.exe");
        Assert.False(startup.Enabled);
        startup.Refresh();
        Assert.Null(key.Value);

        startup.Set(true);

        Assert.True(startup.Enabled);
        Assert.Equal("\"C:\\Program Files\\ShieldBreaker\\host\\ShieldBreaker.Desktop.exe\" --background", key.Value);
        startup.Refresh();
        Assert.Equal(1, key.Writes);

        startup.Set(false);
        Assert.False(startup.Enabled);
    }

    [Fact]
    public void ANewFolderTakesOverTheEntry()
    {
        var key = new RunKey { Value = "\"C:\\old\\ShieldBreaker.Desktop.exe\" --background" };
        var startup = new StartupSwitch(key, @"C:\new\ShieldBreaker.Desktop.exe");

        startup.Refresh();

        Assert.Equal(startup.Command, key.Value);
    }

    [Theory]
    [InlineData("script.slot1")]
    [InlineData("macro.slot4")]
    [InlineData("task.run")]
    [InlineData("test.run")]
    [InlineData("build.run")]
    [InlineData("git.diff")]
    [InlineData("input.mouse")]
    [InlineData("input.keyboard")]
    [InlineData("app.screen")]
    [InlineData("log.read")]
    [InlineData("docker.read")]
    [InlineData("docker.control")]
    [InlineData("agent.read")]
    [InlineData("agent.prompt")]
    [InlineData("agent.approve")]
    [InlineData("agent.cancel")]
    public void WarnsAboutGrantsThatDoDamageOrShowPrivateText(string id) =>
        Assert.StartsWith("Risk: ", GrantRisk.Warning(id));

    [Fact]
    public void AddsNoWarningToAHarmlessGrant() => Assert.Empty(GrantRisk.Warning("counter.increment"));

    [Fact]
    [SupportedOSPlatform("windows")]
    public void ASecondStartShowsTheWindowOfTheFirstOne()
    {
        if (!OperatingSystem.IsWindows()) return;
        string name = @"Local\sb-test-" + Guid.NewGuid().ToString("N");
        using var shown = new SemaphoreSlim(0);
        using var first = SingleInstance.Acquire(name, askToShow: true);
        Assert.NotNull(first);
        first.OnShow(() => shown.Release());

        Assert.Null(SingleInstance.Acquire(name, askToShow: false));
        Assert.False(shown.Wait(TimeSpan.FromMilliseconds(300)));

        bool asked = false;
        Assert.Null(SingleInstance.Acquire(name, askToShow: true, () => asked = true));
        Assert.True(asked);
        Assert.True(shown.Wait(TimeSpan.FromSeconds(10)));
    }
}
