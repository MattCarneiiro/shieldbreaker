using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ShieldBreaker.Host.Tests;

/// <summary>
/// The acceptance table of U-002, on a temporary configuration folder. A restart is a new Host on the same folder.
/// Everything that would act on this PC is replaced.
/// </summary>
public sealed class GrantStoreTests : IDisposable
{
    private static readonly string Tablet = new('A', 64);
    private static readonly string OtherTablet = new('B', 64);
    private static readonly string[] Slots = ["open.slot1", "open.slot2", "script.slot1", "script.slot2", "macro.slot1"];

    private readonly string folder = Directory.CreateTempSubdirectory("sb-grants-").FullName;
    private readonly List<string> warnings = [];
    private readonly List<string> done = [];
    private readonly List<HostServices> hosts = [];

    public GrantStoreTests()
    {
        File.WriteAllText(In("notes.txt"), "notes");
        File.WriteAllText(In("other.txt"), "other");
        File.WriteAllText(In("first.cmd"), "@echo first");
        File.WriteAllText(In("second.cmd"), "@echo second");
        Targets("notes.txt", "other.txt");
        Scripts("first.cmd", "second.cmd");
        Macros(new { action = "open.slot1" });
    }

    private string Grants => In(GrantStore.FileName);

    [Fact]
    public void AnAllowedGrantIsStillAllowedAfterARestart()
    {
        string[] allowed = [.. Slots, "counter.increment", "task.run"];
        var first = Start();
        foreach (var id in allowed) Assert.True(first.Grants.SetAllowed(id, true), id);

        Assert.Equal(allowed.Order(StringComparer.Ordinal), Allowed(Start()));
        Assert.Empty(warnings);
    }

    [Fact]
    public void ARemovedGrantIsBlockedAfterARestart()
    {
        var first = Start();
        first.Grants.SetAllowed("task.run", true);
        first.Grants.SetAllowed("script.slot1", true);
        first.Grants.SetAllowed("task.run", false);
        Assert.Equal(["script.slot1"], Allowed(Start()));

        Start().Grants.BlockAll();
        Assert.Empty(Allowed(Start()));
        Assert.Empty(warnings);
    }

    [Theory]
    [InlineData("""{"version":1,"clientPin":"PIN","grants":[{"id":"task.run"},{"id":"te""")]
    [InlineData("""{"version":1,"version":1,"clientPin":"PIN","grants":[{"id":"task.run"}]}""")]
    [InlineData("""{"version":1,"clientPin":"PIN","grants":[{"id":"task.run","id":"task.run"}]}""")]
    [InlineData("""{"version":1,"clientPin":"PIN","grants":[{"id":"task.run"},{"id":"task.run"}]}""")]
    [InlineData("""{"version":1,"clientPin":"PIN","grants":[{"id":"task.run","until":"later"}]}""")]
    [InlineData("""{"version":1,"clientPin":"PIN","grants":[{"id":"task.run"},"test.run"]}""")]
    [InlineData("""{"version":1,"clientPin":"PIN","grants":[{"id":"task.run"}],"all":true}""")]
    [InlineData("""{"version":2,"clientPin":"PIN","grants":[{"id":"task.run"}]}""")]
    [InlineData("""{"version":1,"clientPin":"short","grants":[{"id":"task.run"}]}""")]
    [InlineData("""{"version":1,"grants":[{"id":"task.run"}]}""")]
    [InlineData("")]
    public void ADamagedOrUnknownFileBlocksEverythingAndIsKept(string content)
    {
        content = content.Replace("PIN", Tablet, StringComparison.Ordinal);
        File.WriteAllText(Grants, content);

        Assert.Empty(Allowed(Start()));
        Assert.Contains("could not be read", Assert.Single(warnings));
        Assert.Equal(content, File.ReadAllText(Grants));
    }

    [Fact]
    public void AFileThatIsTooLargeOrLockedBlocksEverything()
    {
        string valid = $$"""{"version":1,"clientPin":"{{Tablet}}","grants":[{"id":"task.run"}]}""";
        File.WriteAllText(Grants, valid + new string(' ', GrantStore.MaxBytes));
        Assert.Empty(Allowed(Start()));

        File.WriteAllText(Grants, valid);
        using (new FileStream(Grants, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Empty(Allowed(Start()));

        Assert.Equal(2, warnings.Count);
        Assert.Equal(["task.run"], Allowed(Start()));
    }

    [Fact]
    public void AnotherTabletGetsNothingAndItsFirstChangeDropsTheOldGrants()
    {
        var first = Start();
        first.Grants.SetAllowed("task.run", true);
        first.Grants.SetAllowed("script.slot1", true);
        byte[] saved = File.ReadAllBytes(Grants);

        var other = Start(OtherTablet);
        Assert.Empty(Allowed(other));
        Assert.Contains("another tablet", Assert.Single(warnings));
        Assert.Equal(saved, File.ReadAllBytes(Grants));

        other.Grants.SetAllowed("test.run", true);
        Assert.Equal(["test.run"], Allowed(Start(OtherTablet)));
        Assert.Empty(Allowed(Start(Tablet)));
    }

    [Theory]
    [InlineData("script file", "script.slot1")]
    [InlineData("script path", "script.slot1")]
    [InlineData("target path", "open.slot1")]
    [InlineData("target kind", "open.slot2")]
    [InlineData("macro steps", "macro.slot1")]
    public void AChangedSlotLosesOnlyItsOwnGrant(string change, string ended)
    {
        var first = Start();
        foreach (var id in Slots) first.Grants.SetAllowed(id, true);
        switch (change)
        {
            case "script file":
                File.WriteAllText(In("first.cmd"), "@echo changed");
                Scripts("first.cmd", "second.cmd");
                break;
            case "script path":
                File.Copy(In("first.cmd"), In("third.cmd"));
                Scripts("third.cmd", "second.cmd");
                break;
            case "target path":
                Targets("other.txt", "other.txt");
                break;
            case "target kind":
                File.Delete(In("other.txt"));
                Directory.CreateDirectory(In("other.txt"));
                break;
            default:
                Macros(new { action = "open.slot1" }, new { delayMs = 50 });
                break;
        }

        Assert.Equal(Slots.Where(id => id != ended).Order(StringComparer.Ordinal), Allowed(Start()));
        Assert.Contains(ended, Assert.Single(warnings));
    }

    [Fact]
    public void ASlotThatIsChangedBackStaysBlocked()
    {
        var first = Start();
        first.Grants.SetAllowed("open.slot1", true);
        first.Grants.SetAllowed("task.run", true);

        Targets("other.txt", "other.txt");
        Assert.Equal(["task.run"], Allowed(Start()));
        Targets("notes.txt", "other.txt");

        Assert.Equal(["task.run"], Allowed(Start()));
    }

    [Fact]
    public void AnIdThatNoLongerExistsIsIgnoredAndLeavesTheFileAtTheNextChange()
    {
        File.WriteAllText(Grants,
            $$"""{"version":1,"clientPin":"{{Tablet}}","grants":[{"id":"old.grant"},{"id":"task.run"}]}""");

        var host = Start();
        Assert.Equal(["task.run"], Allowed(host));
        Assert.Contains("old.grant", File.ReadAllText(Grants));

        host.Grants.SetAllowed("test.run", true);
        Assert.DoesNotContain("old.grant", File.ReadAllText(Grants));
        Assert.Empty(warnings);
    }

    [Fact]
    public void ASlotThatDisappearsAndReturnsDifferentIsBlocked()
    {
        Start().Grants.SetAllowed("script.slot1", true);
        File.WriteAllText(In("first.cmd"), "@echo changed");
        // The pinned hash no longer matches, so the Host has no such slot.
        Assert.DoesNotContain(Start().Grants.List(), grant => grant.Id == "script.slot1");

        Scripts("first.cmd", "second.cmd");

        Assert.Empty(Allowed(Start()));
    }

    [Fact]
    public void ASavedMacroGrantStillNeedsTheGrantOfEveryStep()
    {
        HostGrants Load(string target, out ActionRegistry actions)
        {
            actions = ActionRegistry.CreateDemo(targets: [new(1, target, TargetKind.File)],
                openTarget: _ => Did("open"), macros: [new(1, [new("open.slot1")])],
                macroRunner: new MacroRunner(_ => Task.CompletedTask, _ => { }));
            var grants = new HostGrants(actions, new DevRequests());
            GrantStore.Attach(grants, folder, Tablet, warnings.Add);
            return grants;
        }
        var first = Load(In("notes.txt"), out _);
        first.SetAllowed("open.slot1", true);
        first.SetAllowed("macro.slot1", true);

        // The steps are the same, but the grant of the target that the step opens has ended.
        Load(In("other.txt"), out var actions);
        Assert.Equal(["macro.slot1"], actions.AllowedIds());
        var refused = actions.TryRun("macro.slot1")!;

        Assert.False(refused.Succeeded);
        Assert.Contains("needs grants: open.slot1", refused.Message);
        Assert.Empty(done);
    }

    [Fact]
    public void TheHashOfAMacroCoversEveryPartOfItsSteps()
    {
        static string Hash(params MacroStep[] steps) => MacroLaunch.Fingerprint(new Macro(1, steps));
        MacroStep[] then = [new("counter.increment")], other = [new("counter.reset")];
        MacroStep If(MacroCondition condition, MacroStep[]? yes = null, MacroStep[]? no = null) =>
            new(null, If: condition, Then: yes ?? then, Else: no);
        var running = new ProcessRunning("code");

        string[] hashes =
        [
            Hash(new MacroStep("counter.increment")),
            Hash(new MacroStep("counter.reset")),
            Hash(new MacroStep("counter.increment"), new MacroStep("counter.reset")),
            Hash(new MacroStep("counter.reset"), new MacroStep("counter.increment")),
            Hash(new MacroStep(null, 50), new MacroStep("counter.increment")),
            Hash(new MacroStep(null, 60), new MacroStep("counter.increment")),
            Hash(If(running)),
            Hash(If(new ProcessRunning("paint"))),
            Hash(If(new ProcessInForeground("code"))),
            Hash(If(new PathExists(@"C:\one"))),
            Hash(If(new PathExists(@"C:\two"))),
            Hash(If(new TimeBetween(new(8, 0), new(9, 0)))),
            Hash(If(new TimeBetween(new(8, 0), new(10, 0)))),
            Hash(If(running, yes: other)),
            Hash(If(running, no: other))
        ];

        Assert.Equal(hashes.Length, hashes.Distinct().Count());
        Assert.Equal(Hash(If(running)), Hash(If(new ProcessRunning("code"), no: [])));
    }

    [Fact]
    public void AStopDuringAWriteLeavesTheOldState()
    {
        Start().Grants.SetAllowed("task.run", true);
        File.WriteAllText(Grants + ".tmp", """{"version":1,"clientPin":""");

        var host = Start();
        Assert.Equal(["task.run"], Allowed(host));
        Assert.Empty(warnings);

        host.Grants.SetAllowed("test.run", true);
        Assert.Equal(["task.run", "test.run"], Allowed(Start()));
        Assert.False(File.Exists(Grants + ".tmp"));
    }

    [Fact]
    public void ANewGrantThatCannotBeSavedLastsUntilTheHostExits()
    {
        var host = Start();
        host.Grants.SetAllowed("task.run", true);
        byte[] saved = File.ReadAllBytes(Grants);
        // A folder where the temporary file goes makes every write fail.
        Directory.CreateDirectory(Grants + ".tmp");

        Assert.True(host.Grants.SetAllowed("test.run", true));

        Assert.Equal(["task.run", "test.run"], Allowed(host));
        Assert.Contains("ends when the Host exits", Assert.Single(warnings));
        Assert.Equal(saved, File.ReadAllBytes(Grants));
        Assert.Equal(["task.run"], Allowed(Start()));
    }

    [Fact]
    public void ARemovalThatCannotBeSavedRemovesTheFile()
    {
        var host = Start();
        host.Grants.SetAllowed("task.run", true);
        host.Grants.SetAllowed("test.run", true);
        Directory.CreateDirectory(Grants + ".tmp");

        host.Grants.SetAllowed("task.run", false);

        Assert.Equal(["test.run"], Allowed(host));
        Assert.Contains("was removed", Assert.Single(warnings));
        Assert.False(File.Exists(Grants));
        Assert.Empty(Allowed(Start()));
    }

    [Fact]
    public void AFileWithoutWritePermissionIsReported()
    {
        var host = Start();
        host.Grants.SetAllowed("task.run", true);
        File.SetAttributes(Grants, FileAttributes.ReadOnly);

        host.Grants.BlockAll();

        Assert.Empty(Allowed(host));
        Assert.Contains("can come back", Assert.Single(warnings));
        Assert.Equal(["task.run"], Allowed(Start()));
    }

    [Fact]
    public void ApplyingTheSavedGrantsBlocksTheOthersAndWritesNothing()
    {
        string content = $$"""{"version":1,"clientPin":"{{Tablet}}","grants":[{"id":"task.run"},{"id":"test.run"}]}""";
        File.WriteAllText(Grants, content);
        var host = Start(tablet: null);
        host.Grants.SetAllowed("build.run", true);
        var seen = new List<string[]>();
        host.Grants.Changed += () => seen.Add(Allowed(host));

        GrantStore.Attach(host.Grants, folder, Tablet, warnings.Add);

        Assert.Equal(["task.run", "test.run"], Assert.Single(seen));
        Assert.Equal(content, File.ReadAllText(Grants));
        Assert.Empty(warnings);
    }

    [Fact]
    public void ChangesOnManyThreadsEndWithTheLastState()
    {
        var host = Start();
        string[] ids = [.. host.Grants.List().Select(grant => grant.Id)];

        Parallel.For(0, 200, new ParallelOptions { MaxDegreeOfParallelism = 8 },
            step => host.Grants.SetAllowed(ids[step % ids.Length], step % 3 != 0));

        Assert.Equal(Allowed(host), Allowed(Start()));
        Assert.Empty(warnings);
    }

    [Fact]
    public void AHostThatDoesNotAttachNeitherReadsNorWritesTheFile()
    {
        Start().Grants.SetAllowed("task.run", true);
        byte[] saved = File.ReadAllBytes(Grants);

        var console = Start(tablet: null);
        Assert.Empty(Allowed(console));
        console.Grants.SetAllowed("test.run", true);

        Assert.Equal(saved, File.ReadAllBytes(Grants));
    }

    [Fact]
    public void RefusesAHostWithoutAPairedTablet() => Assert.Throws<ArgumentException>(() =>
        GrantStore.Attach(Start(tablet: null).Grants, folder, "", warnings.Add));

    private static string[] Allowed(HostServices host) =>
        [.. host.Grants.List().Where(grant => grant.Allowed).Select(grant => grant.Id).Order(StringComparer.Ordinal)];

    private HostServices Start() => Start(Tablet);

    /// <summary>A Host as the Windows program puts it together. Without a tablet it does not attach the store.</summary>
    private HostServices Start(string? tablet)
    {
        var host = new HostServices(folder, TextWriter.Null, paired: true, FakeDevices());
        hosts.Add(host);
        if (tablet is not null) GrantStore.Attach(host.Grants, folder, tablet, warnings.Add);
        return host;
    }

    private string In(string name) => Path.Combine(folder, name);

    private void Configure(string file, object content) =>
        File.WriteAllText(In(file), JsonSerializer.Serialize(content));

    private void Targets(params string[] names) => Configure(TargetLaunch.FileName,
        new { version = 1, targets = names.Select((name, index) => new { slot = index + 1, path = In(name) }) });

    private void Scripts(params string[] names) => Configure(ScriptLaunch.FileName, new
    {
        version = 1,
        scripts = names.Select((name, index) => new
        {
            slot = index + 1,
            path = In(name),
            sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(In(name))))
        })
    });

    private void Macros(params object[] steps) =>
        Configure(MacroLaunch.FileName, new { version = 1, macros = new[] { new { slot = 1, steps } } });

    private HostDevices FakeDevices() => new()
    {
        SendShortcut = _ => Did("shortcut"),
        SendMediaKey = _ => Did("media"),
        Input = new(inputs => (uint)inputs.Length, _ => false, () => false, () => false, () => false),
        Power = new(() => Did("lock"), () => Did("screen off"), () => Did("sleep")),
        Audio = (_, _) => null,
        StartApplication = _ => Did("start"),
        OpenTarget = _ => Did("open"),
        StartScript = _ => null,
        MacroConditions = new MacroEnvironment(_ => false, _ => false, () => new TimeOnly(12, 0), () => null),
        Foreground = () => null,
        Programs = new(() => [], _ => Did("program")),
        Docker = () => new DockerEngine(new FakeDocker()),
        Wsl = () => new WslDistributions(In("wsl.exe"), () => new("", []), (_, _) => new(0, ""u8.ToArray()), _ => Did("wsl")),
        VsCode = () => new VsCodeOpen([], _ => false, _ => Did("vscode")),
        Git = () => _ => new GitResult("unavailable"),
        GitChanges = () => new FakeGitChanges(),
        Agents = () => []
    };

    private bool Did(string what)
    {
        done.Add(what);
        return true;
    }

    public void Dispose()
    {
        foreach (var host in hosts) host.Dispose();
        foreach (var file in Directory.EnumerateFiles(folder)) File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(folder, recursive: true);
    }
}
