using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ShieldBreaker.Host.Tests;

public sealed class ScriptLaunchTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "sb-scripts-" + Guid.NewGuid().ToString("N"));
    private readonly string backup;
    private readonly string cleanup;
    private readonly string system = Path.GetFullPath("test-system-directory");

    public ScriptLaunchTests()
    {
        Directory.CreateDirectory(root);
        backup = Path.Combine(root, "backup job.ps1");
        cleanup = Path.Combine(root, "cleanup.cmd");
        File.WriteAllText(backup, "Write-Output 'backup'");
        File.WriteAllText(cleanup, "@echo cleanup");
    }

    public void Dispose() => Directory.Delete(root, recursive: true);

    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    private AuthorizedScript Pinned(string path, int slot = 1) =>
        new(slot, path, Hash(path), path.EndsWith(".ps1", StringComparison.Ordinal) ? ScriptKind.PowerShell : ScriptKind.Batch);

    [Fact]
    public void AcceptsOnlyLocalPowerShellAndBatchScripts()
    {
        Assert.Equal(ScriptKind.PowerShell, ScriptLaunch.Check(backup));
        Assert.Equal(ScriptKind.Batch, ScriptLaunch.Check(cleanup));
        Assert.Equal(ScriptKind.Batch, ScriptLaunch.Check(Path.Combine(root, "x.BAT")));
        Assert.Equal(ScriptKind.PowerShell, ScriptLaunch.Check(Path.Combine(root, "a&b.ps1")));
        foreach (string path in new[]
        {
            Path.Combine(root, "run.exe"), Path.Combine(root, "macro.vbs"), Path.Combine(root, "notes.txt"),
            Path.Combine(root, "tool.psm1"), Path.Combine(root, "100%.cmd"), Path.Combine(root, "a&b.bat"),
            Path.Combine(root, "a^b.cmd"), Path.Combine(root, "a!b.bat"), "cleanup.cmd", @"\\server\share\x.ps1",
            backup + ":hidden.ps1", backup + ".", backup.Replace('\\', '/')
        })
        {
            Assert.Null(ScriptLaunch.Check(path));
        }
    }

    [Fact]
    public void LoadsOnlyScriptsThatMatchTheirPinnedHash()
    {
        string changed = Path.Combine(root, "changed.bat");
        File.WriteAllText(changed, "@echo one");
        string staleHash = Hash(changed);
        File.WriteAllText(changed, "@echo two");
        string config = Write(new
        {
            version = 1,
            scripts = new object[]
            {
                new { slot = 1, path = backup, sha256 = Hash(backup).ToLowerInvariant() },
                new { slot = 2, path = cleanup, sha256 = Hash(cleanup) },
                new { slot = 2, path = backup, sha256 = Hash(backup) },
                new { slot = 3, path = changed, sha256 = staleHash },
                new { slot = 4, path = Path.Combine(root, "missing.ps1"), sha256 = staleHash },
                new { slot = 4, path = cleanup, sha256 = "abc" },
                new { slot = 5, path = cleanup, sha256 = Hash(cleanup) },
                new { slot = 4, path = cleanup, sha256 = Hash(cleanup), arguments = "-Force" }
            }
        });
        var loaded = ScriptLaunch.Load(config);
        Assert.Equal(new[]
        {
            new AuthorizedScript(1, backup, Hash(backup), ScriptKind.PowerShell),
            new AuthorizedScript(2, cleanup, Hash(cleanup), ScriptKind.Batch)
        }, loaded.Scripts);
        Assert.Equal(6, loaded.Warnings.Count);
        Assert.Contains(loaded.Warnings, w => w.Contains("slot 3", StringComparison.Ordinal) && w.Contains("SHA-256", StringComparison.Ordinal));
    }

    [Fact]
    public void MissingMalformedOrOversizedFilesLoadNothing()
    {
        Assert.Empty(ScriptLaunch.Load(Path.Combine(root, "absent.json")).Warnings);
        foreach (string text in new[]
        {
            "not json", "[]", """{"version":2,"scripts":[]}""", """{"version":1}""",
            """{"version":1,"scripts":[],"targets":[]}""", """{"version":1,"version":1,"scripts":[]}""",
            "{\"version\":1,\"scripts\":[]," + new string(' ', ScriptLaunch.MaxConfigurationBytes) + "}"
        })
        {
            string file = Path.Combine(root, ScriptLaunch.FileName);
            File.WriteAllText(file, text);
            var loaded = ScriptLaunch.Load(file);
            Assert.Empty(loaded.Scripts);
            Assert.Single(loaded.Warnings);
        }
    }

    [Fact]
    public void UsesFixedInterpretersHiddenAndOnlyThePinnedPath()
    {
        var powershell = ScriptLaunch.StartInfo(Pinned(backup), system);
        Assert.Equal(Path.Combine(system, "WindowsPowerShell", "v1.0", "powershell.exe"), powershell.FileName);
        Assert.Equal(new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-File", backup }, powershell.ArgumentList);
        Assert.DoesNotContain(powershell.ArgumentList, a => a.Contains("ExecutionPolicy", StringComparison.OrdinalIgnoreCase));
        var batch = ScriptLaunch.StartInfo(Pinned(cleanup), system);
        Assert.Equal(Path.Combine(system, "cmd.exe"), batch.FileName);
        Assert.Empty(batch.ArgumentList);
        Assert.Equal($"/d /s /c \"\"{cleanup}\"\"", batch.Arguments);
        Assert.Empty(powershell.Arguments);
        foreach (var info in new[] { powershell, batch })
        {
            Assert.False(info.UseShellExecute);
            Assert.True(info.CreateNoWindow);
            Assert.Equal(root, info.WorkingDirectory);
        }
    }

    [Fact]
    public void LocksTheScriptWhileItRunsAndAllowsOneRunPerSlot()
    {
        var exit = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var logs = new List<string>();
        using var finished = new ManualResetEventSlim();
        var starts = new List<ProcessStartInfo>();
        var runner = new ScriptRunner(system, info =>
        {
            starts.Add(info);
            return exit.Task;
        }, line =>
        {
            lock (logs) logs.Add(line);
            finished.Set();
        });
        var script = Pinned(cleanup);

        var first = runner.Run(script);
        Assert.True(first.Succeeded);
        Assert.Equal("Script started: slot 1 (batch).", first.Message);
        Assert.True(runner.IsRunning(1));
        Assert.Throws<IOException>(() => File.WriteAllText(cleanup, "@echo replaced"));
        Assert.Throws<IOException>(() => File.Move(cleanup, cleanup + ".old"));
        var second = runner.Run(script);
        Assert.False(second.Succeeded);
        Assert.Equal("Script slot 1 is still running.", second.Message);
        Assert.True(runner.Run(Pinned(backup, slot: 2)).Succeeded);
        Assert.Equal(2, starts.Count);

        exit.SetResult(3);
        Assert.True(finished.Wait(TimeSpan.FromSeconds(5)));
        SpinWait.SpinUntil(() => !runner.IsRunning(1) && !runner.IsRunning(2), TimeSpan.FromSeconds(5));
        lock (logs) Assert.Contains("Script slot 1 finished with exit code 3.", logs);
        File.WriteAllText(cleanup, "@echo replaced");
        var changed = runner.Run(script);
        Assert.False(changed.Succeeded);
        Assert.Equal("Could not start script slot 1: the file no longer matches its SHA-256.", changed.Message);
        Assert.Equal(2, starts.Count);
    }

    [Fact]
    public void StartFailuresReleaseTheSlotAndTheFile()
    {
        var script = Pinned(backup);
        foreach (Func<ProcessStartInfo, Task<int>?> start in new Func<ProcessStartInfo, Task<int>?>[]
        {
            _ => null,
            _ => throw new Win32Exception(2),
            _ => throw new InvalidOperationException("No file")
        })
        {
            var runner = new ScriptRunner(system, start, _ => { });
            Assert.False(runner.Run(script).Succeeded);
            Assert.False(runner.IsRunning(1));
            File.AppendAllText(backup, "");
        }
        File.Delete(backup);
        Assert.False(new ScriptRunner(system, _ => throw new InvalidOperationException("Unexpected"), _ => { })
            .Run(script).Succeeded);
        Assert.False(new ScriptRunner("relative", _ => throw new InvalidOperationException("Unexpected"), _ => { })
            .Run(Pinned(cleanup)).Succeeded);
    }

    [Fact]
    public void SlotsNeedPinningAndTheirOwnGrant()
    {
        var ran = new List<int>();
        var registry = ActionRegistry.CreateDemo(scripts: [Pinned(backup), Pinned(cleanup, slot: 2)], runScript: script =>
        {
            ran.Add(script.Slot);
            return script.Slot == 1 ? new ActionOutcome("Script started: slot 1 (PowerShell).")
                : new ActionOutcome("Script slot 2 is still running.", Succeeded: false);
        });
        Assert.Contains(registry.List(), a => a.Id == "script.slot1" && a.Description == $"Run PowerShell script: {backup}" && !a.Allowed);
        Assert.Contains(registry.List(), a => a.Id == "script.slot2" && a.Description == $"Run batch script: {cleanup}");
        Assert.DoesNotContain(registry.List(), a => a.Id == "script.slot3");
        Assert.False(registry.SetAllowed("script.slot3", true));

        var protocol = new ProbeProtocol(registry);
        var snapshot = new HostSnapshot(false, 1);
        var fixture = Fixture("execute_script");
        Check(fixture, "denied");
        Assert.True(registry.SetAllowed("script.slot1", true));
        Check(Request("script.slot2"), "denied");
        Check(Request("script.slot3"), "denied");
        var reply = Check(Request("script.slot1"), "executed");
        Assert.Equal("Tablet script.slot1: Script started: slot 1 (PowerShell).", reply.LogMessage);
        Assert.DoesNotContain(backup, reply.LogMessage, StringComparison.OrdinalIgnoreCase);
        Check(fixture, "duplicate");
        Assert.True(registry.SetAllowed("script.slot2", true));
        Check(Request("script.slot2"), "failed");
        Assert.Equal(new[] { 1, 2 }, ran);

        var ack = new ProbeProtocol(registry).Respond(Fixture("execute_script"), authenticated: true, session: snapshot);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Fixture("execute_script_ack")), JsonNode.Parse(ack!.Body)));

        ProbeProtocol.Reply Check(byte[] request, string expected)
        {
            var result = protocol.Respond(request, authenticated: true, session: snapshot);
            Assert.NotNull(result);
            Assert.True(result.KeepOpen);
            using var body = JsonDocument.Parse(result.Body);
            Assert.Equal(expected, body.RootElement.GetProperty("status").GetString());
            Assert.False(body.RootElement.TryGetProperty("counterValue", out _));
            return result;
        }
    }

    [Fact]
    public void RequestsCannotCarryScriptsArgumentsOrOtherFeedback()
    {
        var registry = ActionRegistry.CreateDemo(scripts: [Pinned(backup)],
            runScript: _ => throw new InvalidOperationException("Invalid request ran a script"));
        registry.SetAllowed("script.slot1", true);
        var protocol = new ProbeProtocol(registry);
        foreach (var input in new[]
        {
            Request("script.slot0"), Request("script.slot5"), Request("script.slot1", feedback: "launch"),
            Request("script.slot1", feedback: "counter"), Request("open.slot1", feedback: "script"),
            JsonSerializer.SerializeToUtf8Bytes(new
            {
                version = 1, type = "execute", requestId = Guid.NewGuid(), actionId = "script.slot1"
            }),
            JsonSerializer.SerializeToUtf8Bytes(new
            {
                version = 1, type = "execute", requestId = Guid.NewGuid(), actionId = "script.slot1",
                feedback = "script", arguments = "-Force"
            }),
            JsonSerializer.SerializeToUtf8Bytes(new
            {
                version = 1, type = "execute", requestId = Guid.NewGuid(), actionId = "script.slot1",
                feedback = "script", script = "Remove-Item C:\\ -Recurse"
            })
        })
        {
            Assert.Null(protocol.Respond(input, authenticated: true, session: new HostSnapshot(false, 1)));
        }
    }

    private string Write(object value)
    {
        string file = Path.Combine(root, ScriptLaunch.FileName);
        File.WriteAllText(file, JsonSerializer.Serialize(value), Encoding.UTF8);
        return file;
    }

    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, name + ".json"));

    private static byte[] Request(string actionId, string feedback = "script") =>
        JsonSerializer.SerializeToUtf8Bytes(new
        {
            version = 1, type = "execute", requestId = Guid.NewGuid(), actionId, feedback
        });
}
