using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ShieldBreaker.Host.Tests;

public sealed class TargetLaunchTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "sb-targets-" + Guid.NewGuid().ToString("N"));
    private readonly string folder;
    private readonly string notes;

    public TargetLaunchTests()
    {
        folder = Directory.CreateDirectory(Path.Combine(root, "Projects")).FullName;
        notes = Path.Combine(root, "notes.txt");
        File.WriteAllText(notes, "hello");
    }

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Fact]
    public void AcceptsOnlyCanonicalLocalFilesAndFolders()
    {
        Assert.Equal(TargetKind.Folder, TargetLaunch.Check(folder, TargetLaunch.Probe));
        Assert.Equal(TargetKind.Folder, TargetLaunch.Check(folder + "\\", TargetLaunch.Probe));
        Assert.Equal(TargetKind.File, TargetLaunch.Check(notes, TargetLaunch.Probe));
        foreach (string path in new[]
        {
            "", "C:", "notes.txt", @"Projects\notes.txt", @"\\server\share\notes.txt", @"\\?\C:\notes.txt",
            @"\\.\C:\notes.txt", notes + ":hidden.exe", notes + ".", notes + " ", folder + @"\..\notes.txt",
            notes.Replace('\\', '/'), Path.Combine(root, "missing.txt"), "C:\\" + new string('a', 300)
        })
        {
            Assert.Null(TargetLaunch.Check(path, TargetLaunch.Probe));
        }
    }

    [Theory]
    [InlineData("run.exe")]
    [InlineData("RUN.BAT")]
    [InlineData("setup.msi")]
    [InlineData("tool.ps1")]
    [InlineData("shortcut.lnk")]
    [InlineData("site.url")]
    [InlineData("macro.vbs")]
    [InlineData("tweak.reg")]
    public void RefusesProgramsScriptsAndShortcuts(string name)
    {
        string path = Path.Combine(root, name);
        File.WriteAllText(path, "");
        Assert.Null(TargetLaunch.Check(path, TargetLaunch.Probe));
    }

    [Fact]
    public void AlsoRefusesExtensionsListedInPathExt()
    {
        string path = Path.Combine(root, "custom.tool");
        File.WriteAllText(path, "");
        Assert.Equal(TargetKind.File, TargetLaunch.Check(path, TargetLaunch.Probe, ".COM;.EXE"));
        Assert.Null(TargetLaunch.Check(path, TargetLaunch.Probe, ".COM; .TOOL ;.EXE"));
    }

    [Fact]
    public void LoadsValidSlotsAndExplainsSkippedEntries()
    {
        string config = Write(new
        {
            version = 1,
            targets = new object[]
            {
                new { slot = 1, path = folder },
                new { slot = 2, path = notes },
                new { slot = 2, path = folder },
                new { slot = 5, path = folder },
                new { slot = 3, path = "relative.txt" },
                new { slot = 4, path = notes, extra = true }
            }
        });
        var loaded = TargetLaunch.Load(config, TargetLaunch.Probe);
        Assert.Equal(new[]
        {
            new LaunchTarget(1, folder, TargetKind.Folder),
            new LaunchTarget(2, notes, TargetKind.File)
        }, loaded.Targets);
        Assert.Equal(4, loaded.Warnings.Count);
        Assert.Contains(loaded.Warnings, w => w.Contains("slot 2", StringComparison.Ordinal));
    }

    [Fact]
    public void MissingMalformedOrOversizedFilesLoadNothing()
    {
        Assert.Empty(TargetLaunch.Load(Path.Combine(root, "absent.json"), TargetLaunch.Probe).Warnings);
        foreach (string text in new[]
        {
            "not json", "[]", """{"version":2,"targets":[]}""", """{"version":1}""",
            """{"version":1,"targets":[],"extra":1}""", """{"version":1,"version":1,"targets":[]}""",
            "{\"version\":1,\"targets\":[]," + new string(' ', TargetLaunch.MaxConfigurationBytes) + "}"
        })
        {
            string file = Path.Combine(root, TargetLaunch.FileName);
            File.WriteAllText(file, text);
            var loaded = TargetLaunch.Load(file, TargetLaunch.Probe);
            Assert.Empty(loaded.Targets);
            Assert.Single(loaded.Warnings);
        }
    }

    [Fact]
    public void OpensThroughTheShellWithoutArgumentsAndChecksAgain()
    {
        var target = new LaunchTarget(1, notes, TargetKind.File);
        Assert.True(TargetLaunch.TryOpen(target, TargetLaunch.Probe, info =>
        {
            Assert.Equal(notes, info.FileName);
            Assert.True(info.UseShellExecute);
            Assert.Empty(info.Arguments);
            Assert.Empty(info.ArgumentList);
            Assert.True(string.IsNullOrEmpty(info.Verb));
            return true;
        }));
        Assert.False(TargetLaunch.TryOpen(target, TargetLaunch.Probe, _ => throw new Win32Exception(2)));
        Assert.False(TargetLaunch.TryOpen(target, TargetLaunch.Probe, _ => false));
        Assert.False(TargetLaunch.TryOpen(target with { Kind = TargetKind.Folder }, TargetLaunch.Probe, Unexpected));
        File.Delete(notes);
        Assert.False(TargetLaunch.TryOpen(target, TargetLaunch.Probe, Unexpected));
        Assert.False(TargetLaunch.TryOpen(target, _ => TargetKind.File, Unexpected, ".TXT"));
    }

    [Fact]
    public void SlotsNeedConfigurationAndTheirOwnGrant()
    {
        var opened = new List<int>();
        var targets = new[] { new LaunchTarget(1, folder, TargetKind.Folder), new LaunchTarget(2, notes, TargetKind.File) };
        var registry = ActionRegistry.CreateDemo(targets: targets, openTarget: target =>
        {
            opened.Add(target.Slot);
            return target.Slot == 1;
        });
        Assert.Contains(registry.List(), a => a.Id == "open.slot1" && a.Description == $"Open folder: {folder}" && !a.Allowed);
        Assert.Contains(registry.List(), a => a.Id == "open.slot2" && a.Description == $"Open file: {notes}");
        Assert.DoesNotContain(registry.List(), a => a.Id == "open.slot3");
        Assert.False(registry.SetAllowed("open.slot3", true));

        var protocol = new ProbeProtocol(registry);
        var snapshot = new HostSnapshot(false, 1);
        var first = Fixture("execute_open");
        Check(first, "denied");
        Assert.True(registry.SetAllowed("open.slot1", true));
        Check(Request("open.slot2"), "denied");
        Check(Request("open.slot3"), "denied");
        var reply = Check(Request("open.slot1"), "executed");
        Assert.Equal("Tablet open.slot1: Open requested: slot 1 (folder).", reply.LogMessage);
        Assert.DoesNotContain(folder, reply.LogMessage, StringComparison.OrdinalIgnoreCase);
        Check(first, "duplicate");
        Assert.True(registry.SetAllowed("open.slot2", true));
        Check(Request("open.slot2"), "failed");
        Assert.Equal(new[] { 1, 2 }, opened);

        var fresh = new ProbeProtocol(registry);
        var ack = fresh.Respond(Fixture("execute_open"), authenticated: true, session: snapshot);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Fixture("execute_open_ack")), JsonNode.Parse(ack!.Body)));

        ProbeProtocol.Reply Check(byte[] request, string expected)
        {
            var result = protocol.Respond(request, authenticated: true, session: snapshot);
            Assert.NotNull(result);
            using var body = JsonDocument.Parse(result.Body);
            Assert.Equal(expected, body.RootElement.GetProperty("status").GetString());
            Assert.False(body.RootElement.TryGetProperty("counterValue", out _));
            return result;
        }
    }

    [Fact]
    public void RequestsCannotNameAPathOrAnUnknownSlot()
    {
        var registry = ActionRegistry.CreateDemo(targets: [new LaunchTarget(1, folder, TargetKind.Folder)],
            openTarget: _ => throw new InvalidOperationException("Invalid request opened a target"));
        registry.SetAllowed("open.slot1", true);
        var protocol = new ProbeProtocol(registry);
        foreach (var input in new[]
        {
            Request("open.slot0"), Request("open.slot5"), Request("open.slot10"), Request("open.Slot1"),
            Request("open.slot1", feedback: "counter"), Request("open.slot1", feedback: "shortcut"),
            JsonSerializer.SerializeToUtf8Bytes(new
            {
                version = 1, type = "execute", requestId = Guid.NewGuid(), actionId = "open.slot1",
                feedback = "launch", path = @"C:\Windows\System32\cmd.exe"
            })
        })
        {
            Assert.Null(protocol.Respond(input, authenticated: true, session: new HostSnapshot(false, 1)));
        }
    }

    private static bool Unexpected(System.Diagnostics.ProcessStartInfo _) =>
        throw new InvalidOperationException("Unexpected start");

    private string Write(object value)
    {
        string file = Path.Combine(root, TargetLaunch.FileName);
        // A byte order mark, as Windows PowerShell 5.1 writes it, must not stop the load.
        File.WriteAllText(file, JsonSerializer.Serialize(value), new System.Text.UTF8Encoding(true));
        return file;
    }

    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, name + ".json"));

    private static byte[] Request(string actionId, string feedback = "launch") =>
        JsonSerializer.SerializeToUtf8Bytes(new
        {
            version = 1, type = "execute", requestId = Guid.NewGuid(), actionId, feedback
        });
}
