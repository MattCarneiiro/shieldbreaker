using System.Text.Json;
using System.Text.Json.Nodes;

namespace ShieldBreaker.Host.Tests;

public sealed class SlotNamesTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "sb-slots-" + Guid.NewGuid().ToString("N"));

    public SlotNamesTests() => Directory.CreateDirectory(root);

    public void Dispose() => Directory.Delete(root, recursive: true);

    private static LaunchTarget Target(string path, TargetKind kind = TargetKind.File, int slot = 1) => new(slot, path, kind);
    private static AuthorizedScript Script(string path, int slot = 1) => new(slot, path, new('A', 64), ScriptKind.PowerShell);
    private static Macro Macro(int slot, string? name, string action = "counter.increment") =>
        new(slot, [new MacroStep(action)], name);

    [Theory]
    [InlineData(@"C:\Users\you\Documents\Report 2026.pdf", "Report 2026.pdf")]
    [InlineData(@"C:\Users\you\Reports", "Reports")]
    [InlineData(@"C:\Users\you\Reports\", "Reports")]
    [InlineData(@"D:\", "D:")]
    public void ATargetIsNamedAfterItsFileOrFolderWithoutThePath(string path, string name) =>
        Assert.Equal(name, SlotNames.Of(Target(path)));

    [Fact]
    public void AScriptLosesItsExtensionAndAMacroHasOnlyTheNameItWasGiven()
    {
        Assert.Equal("nightly.backup", SlotNames.Of(Script(@"C:\Scripts\nightly.backup.ps1")));
        Assert.Equal("Start the day", SlotNames.Of(Macro(1, "Start the day")));
        Assert.Null(SlotNames.Of(Macro(1, null)));
    }

    [Fact]
    public void ANameIsShortAndHoldsNothingInvisible()
    {
        Assert.Equal(new string('a', 40), SlotNames.Of(Target($@"C:\{new string('a', 40)}")));
        Assert.Equal(new string('a', 39) + "…", SlotNames.Of(Target($@"C:\{new string('a', 41)}")));
        // A character of two units is never cut in half.
        Assert.Equal(new string('a', 38) + "…", SlotNames.Of(Target($@"C:\{new string('a', 38)}😀.txt")));
        // A right-to-left override would show this file as an image.
        Assert.Equal("photogpj.exe.txt", SlotNames.Of(Target("C:\\photo‮gpj.exe\t.txt")));
        Assert.Null(SlotNames.Of(Macro(1, "‎‏")));
    }

    [Fact]
    public void ListsTheFilledSlotsAndNamesOnlyTheAllowedOnes()
    {
        LaunchTarget[] targets = [Target(@"C:\private\Reports", TargetKind.Folder, 2)];
        AuthorizedScript[] scripts = [Script(@"C:\private\backup.ps1", 3)];
        // The second macro names an action that does not exist, so the Host never registers it.
        Macro[] macros = [Macro(1, "Start the day"), Macro(4, "Broken", "app.missing")];
        var registry = ActionRegistry.CreateDemo(targets: targets, openTarget: _ => true, scripts: scripts,
            runScript: _ => new("ran"), macros: macros, macroRunner: new MacroRunner(_ => Task.CompletedTask, _ => { }));
        var request = new SlotsListRequest(registry, targets, scripts, macros);

        Assert.Equal("""[{"id":"macro.slot1"},{"id":"open.slot2"},{"id":"script.slot3"}]""", Slots(request));

        registry.SetAllowed("open.slot2", true);
        registry.SetAllowed("macro.slot1", true);
        string slots = Slots(request);
        Assert.Equal("""[{"id":"macro.slot1","name":"Start the day"},{"id":"open.slot2","name":"Reports"},{"id":"script.slot3"}]""",
            slots);
        Assert.DoesNotContain("private", slots);

        registry.SetAllowed("open.slot2", false);
        Assert.DoesNotContain("Reports", Slots(request));
    }

    [Fact]
    public void TwelveLongNamesFitInTheReply()
    {
        string wide = string.Concat(Enumerable.Repeat("😀", 32));
        var targets = Enumerable.Range(1, 4).Select(slot => Target($@"C:\{wide}", TargetKind.Folder, slot)).ToArray();
        var scripts = Enumerable.Range(1, 4).Select(slot => Script($@"C:\{wide}.ps1", slot)).ToArray();
        var macros = Enumerable.Range(1, 4).Select(slot => Macro(slot, wide)).ToArray();
        var registry = ActionRegistry.CreateDemo(targets: targets, openTarget: _ => true, scripts: scripts,
            runScript: _ => new("ran"), macros: macros, macroRunner: new MacroRunner(_ => Task.CompletedTask, _ => { }));
        foreach (var action in registry.List()) registry.SetAllowed(action.Id, true);
        var dev = new DevRequests(new SlotsListRequest(registry, targets, scripts, macros));
        using var message = JsonDocument.Parse("""{"version":1,"type":"slots_list","requestId":"x"}""");

        // Respond throws when a reply is larger than the request allows.
        var reply = dev.Respond("slots_list", message.RootElement, 3, Guid.NewGuid(),
            new(new ProjectSelection(WorkspaceRegistry.Empty, _ => true), false));

        Assert.Equal(12, JsonNode.Parse(reply!.Body)!["data"]!["slots"]!.AsArray().Count);
    }

    [Fact]
    public void AMacroMayHaveAName()
    {
        object[] steps = [new { action = "counter.increment" }];
        var loaded = Load(
            new { slot = 1, name = "Start the day", steps },
            new { slot = 2, name = new string('a', 32), steps },
            new { slot = 3, steps },
            new { slot = 4, name = new string('a', 33), steps });

        Assert.Equal(["Start the day", new string('a', 32), null], loaded.Macros.Select(macro => macro.Name));
        Assert.Contains("1 to 32 characters", Assert.Single(loaded.Warnings));
        foreach (object bad in new object[]
        {
            new { slot = 1, name = "", steps }, new { slot = 1, name = "  ", steps }, new { slot = 1, name = "a\nb", steps },
            new { slot = 1, name = 7, steps }, new { slot = 1, name = (string?)null, steps },
            new { slot = 1, title = "Day", steps }, new { slot = 1, name = "Day", steps, extra = true }
        })
        {
            var refused = Load(bad);
            Assert.Empty(refused.Macros);
            Assert.Single(refused.Warnings);
        }
    }

    [Fact]
    public void ANameKeepsTheGrantOfTheMacro() =>
        Assert.Equal(MacroLaunch.Fingerprint(Macro(1, null)), MacroLaunch.Fingerprint(Macro(1, "Start the day")));

    private MacroConfiguration Load(params object[] macros)
    {
        string file = Path.Combine(root, MacroLaunch.FileName);
        File.WriteAllText(file, JsonSerializer.Serialize(new { version = 1, macros }));
        return MacroLaunch.Load(file);
    }

    private static string Slots(SlotsListRequest request) => JsonSerializer.Serialize(
        JsonSerializer.SerializeToNode(request.Respond(default, null!).Data)!["slots"], ProbeProtocol.DisplayReplyOptions);
}
