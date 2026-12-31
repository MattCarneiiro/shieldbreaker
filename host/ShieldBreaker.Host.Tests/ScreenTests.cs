using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ShieldBreaker.Host.Tests;

/// <summary>
/// The acceptance table of U-012, on a temporary configuration folder. A restart is a new Host on the same folder.
/// Everything that would act on this PC is replaced.
/// </summary>
public sealed class ScreenTests : IDisposable
{
    private static readonly string Tablet = new('A', 64);
    private static readonly string Editor = "program:" + ProgramCatalogue.Id("Example.Editor");
    private static readonly string Paint = "program:" + ProgramCatalogue.Id("Example.Paint");

    private readonly string folder = Directory.CreateTempSubdirectory("sb-screen-").FullName;
    private readonly StringWriter output = new();
    private readonly List<HostServices> hosts = [];
    private readonly List<string> opened = [];
    private readonly ManualResetEventSlim menuMayRead = new(true);
    private List<StartEntry> menu = [new("Example.Editor", "Editor", null), new("Example.Paint", "Paint", null)];
    private bool locked;

    private string ScreenFile => Path.Combine(folder, ScreenDesk.FileName);

    public void Dispose()
    {
        menuMayRead.Set();
        foreach (var host in hosts) host.Dispose();
        Directory.Delete(folder, recursive: true);
    }

    private HostServices Start(bool saveGrants = true)
    {
        var services = new HostServices(folder, TextWriter.Synchronized(output), paired: true, new HostDevices
        {
            Programs = new(() =>
            {
                menuMayRead.Wait(TimeSpan.FromSeconds(20));
                return [.. menu];
            }, identifier =>
            {
                lock (opened) opened.Add(identifier);
                return true;
            }),
            Input = new(_ => 0, _ => false, () => false, () => false, () => locked),
            Power = new(() => false, () => false),
            SendMediaKey = _ => false,
            SendShortcut = _ => false,
            StartApplication = _ => false,
            OpenTarget = _ => false,
            Audio = (_, _) => null,
            PcStatus = () => null,
            VsCode = () => new VsCodeOpen([], _ => false, _ => { }),
            Git = () => _ => new GitResult("failed", null),
            GitChanges = () => new FakeGitChanges(),
            Agents = () => []
        });
        hosts.Add(services);
        if (saveGrants) GrantStore.Attach(services.Grants, folder, Tablet, _ => { });
        return services;
    }

    /// <summary>A Host whose Start menu is read.</summary>
    private HostServices Ready(bool saveGrants = true)
    {
        var services = Start(saveGrants);
        Assert.True(SpinWait.SpinUntil(() => services.Screen.Options().ProgramsReady, TimeSpan.FromSeconds(10)));
        return services;
    }

    private static ScreenLayout Screen(params string[] pieces) =>
        new([new("Main", pieces.Select(id => new ScreenPiece(id)).ToArray())]);

    private static string[] Allowed(HostServices services) =>
        [.. services.Grants.List().Where(grant => grant.Allowed).Select(grant => grant.Id).Order(StringComparer.Ordinal)];

    private static string[] Pieces(IScreenDesk desk) =>
        [.. desk.Current.Pages.SelectMany(page => page.Pieces).Select(piece => piece.Id)];

    private static JsonNode? Send(HostServices services, string type, object fields)
    {
        var request = JsonSerializer.SerializeToNode(fields)!.AsObject();
        request["version"] = 1;
        request["type"] = type;
        request["requestId"] = Guid.NewGuid().ToString();
        var reply = services.Requests.Respond(type, JsonSerializer.SerializeToElement(request), request.Count,
            Guid.NewGuid(), null!);
        return reply is null ? null : JsonNode.Parse(reply.Body);
    }

    private static JsonNode Get(HostServices services, string known = "") => Send(services, "screen_get", new { known })!;

    private static string Open(HostServices services, string piece) =>
        Send(services, "screen_open", new { id = piece["program:".Length..] })!["status"]!.GetValue<string>();

    [Fact]
    public void AllowsWhatAProgramAndSleepNeed()
    {
        var host = Ready();

        Assert.Null(host.Screen.Save(Screen(Editor, "action:pc.sleep"), "the editor"));

        Assert.Equal(["app.screen", "pc.sleep"], Allowed(host));
        Assert.Empty(host.Screen.Blocked(Editor));
        Assert.Contains("Screen changed by the editor. Allowed: app.screen, pc.sleep.", output.ToString());
    }

    [Fact]
    public void BlocksAPermissionWithTheLastPieceThatNeedsIt()
    {
        var host = Ready();
        host.Screen.Save(Screen(Editor, Paint), "the editor");

        host.Screen.Save(Screen(Editor), "the editor");
        Assert.Equal(["app.screen"], Allowed(host));

        host.Screen.Save(Screen("live:clock"), "the editor");
        Assert.Empty(Allowed(host));
    }

    [Fact]
    public void KeepsWhatTheOwnerBlockedByHandAndWhatTheOwnerAllowedByHand()
    {
        var host = Ready();
        host.Screen.Save(Screen("action:pc.sleep"), "the editor");
        host.Grants.SetAllowed("pc.sleep", false);
        host.Grants.SetAllowed("task.run", true);

        host.Screen.Save(Screen("action:pc.sleep", "action:pc.lock"), "the editor");
        // Also a move to another page is not a new piece.
        host.Screen.Save(new([new("Two", [new("action:pc.lock"), new("action:pc.sleep", "Night")])]), "the editor");

        Assert.Equal(["pc.lock", "task.run"], Allowed(host));
        Assert.Equal(["pc.sleep"], host.Screen.Blocked("action:pc.sleep"));

        host.Screen.Allow("action:pc.sleep");
        Assert.Empty(host.Screen.Blocked("action:pc.sleep"));
        host.Screen.Allow("action:pc.screenshot");
        Assert.DoesNotContain("pc.screenshot", Allowed(host));
    }

    [Fact]
    public void TheFirstScreenBlocksEveryPermissionThatNoPieceNeeds()
    {
        var host = Ready();
        foreach (var id in new[] { "task.run", "input.mouse", "pc.lock", "counter.increment" })
            host.Grants.SetAllowed(id, true);
        // Nothing to choose from is not a screen.
        Assert.Null(host.Screen.Save(ScreenLayout.Empty, "the editor"));
        Assert.Equal(4, Allowed(host).Length);

        host.Screen.Save(Screen("tool:input"), "the editor");

        Assert.Equal(["input.keyboard", "input.mouse"], Allowed(host));
    }

    [Fact]
    public void ARestartKeepsTheScreenAndThePermissions()
    {
        var first = Ready();
        first.Screen.Save(new([new("Code", [new(Editor, "My editor"), new("tool:changes")]),
            new("PC", [new("action:pc.sleep")])]), "the editor");
        first.Grants.SetAllowed("pc.sleep", false);
        first.Grants.SetAllowed("task.run", true);
        string[] allowed = Allowed(first);

        var again = Start();

        Assert.Equal(allowed, Allowed(again));
        Assert.Equal(["Code", "PC"], again.Screen.Current.Pages.Select(page => page.Name));
        Assert.Equal(new ScreenPiece(Editor, "My editor"), again.Screen.Current.Pages[0].Pieces[0]);
        Assert.False(again.Screen.CanUndo);
    }

    [Fact]
    public void LoadingAScreenChangesNoPermission()
    {
        Ready().Screen.Save(Screen("action:pc.lock"), "the editor");

        Assert.Empty(Allowed(Start(saveGrants: false)));
    }

    [Fact]
    public void UndoBringsBackTheScreenAndThePermissions()
    {
        var host = Ready();
        host.Grants.SetAllowed("task.run", true);
        Assert.False(host.Screen.Undo("the editor"));

        host.Screen.Save(Screen("action:pc.lock"), "the editor");
        Assert.True(host.Screen.Undo("the editor"));
        // Before the first screen there was none, with what was allowed by hand.
        Assert.Empty(Pieces(host.Screen));
        Assert.Equal(["task.run"], Allowed(host));
        Assert.False(File.Exists(ScreenFile));
        Assert.False(host.Screen.CanUndo);

        host.Screen.Save(Screen("action:pc.lock"), "the editor");
        host.Screen.Save(Screen("action:pc.sleep"), "the toolkit");
        Assert.True(host.Screen.Undo("the editor"));

        Assert.Equal(["action:pc.lock"], Pieces(host.Screen));
        Assert.Equal(["pc.lock"], Allowed(host));
        Assert.Equal(["action:pc.lock"], Pieces(Start().Screen));
    }

    [Fact]
    public void UndoAllowsNothingThatBlockEverythingEnded()
    {
        var host = Ready();
        host.Screen.Save(Screen("action:pc.lock"), "the editor");
        host.Screen.Save(Screen("live:clock"), "the editor");

        host.Grants.BlockAll();
        Assert.True(host.Screen.Undo("the editor"));

        Assert.Empty(Allowed(host));
        Assert.Equal(["action:pc.lock"], Pieces(host.Screen));
    }

    [Fact]
    public void UndoAlsoEndsWhatAllowGaveToTheNewPiece()
    {
        var host = Ready();
        host.Screen.Save(Screen("live:clock"), "the editor");
        host.Screen.Save(Screen("action:pc.lock"), "the editor");
        host.Grants.SetAllowed("pc.lock", false);
        host.Screen.Allow("action:pc.lock");

        host.Screen.Undo("the editor");

        Assert.Empty(Allowed(host));
    }

    [Fact]
    public void BlockEverythingKeepsThePiecesOnTheScreen()
    {
        var host = Ready();
        host.Screen.Save(Screen(Editor, "action:pc.sleep"), "the editor");

        host.Grants.BlockAll();

        Assert.Equal([Editor, "action:pc.sleep"], Pieces(host.Screen));
        Assert.All(Get(host)["data"]!["pages"]![0]!["pieces"]!.AsArray(),
            piece => Assert.True(piece!["blocked"]!.GetValue<bool>()));
    }

    [Fact]
    public void SaysInOneSentenceWhyAScreenIsNotSaved()
    {
        var host = Ready();
        host.Screen.Save(Screen("action:pc.lock"), "the editor");
        byte[] saved = File.ReadAllBytes(ScreenFile);
        ScreenPage Page(string name, params ScreenPiece[] pieces) => new(name, pieces);
        ScreenLayout[] wrong =
        [
            new([.. Enumerable.Range(0, 9).Select(n => Page($"{n}"))]),
            new([Page("Code"), Page("CODE")]),
            new([Page("")]),
            new([Page(new string('a', 33))]),
            new([Page("Two\nlines")]),
            new([Page("\ud800")]),
            Screen("tool:unknown"),
            Screen("action:counter.increment"),
            // An empty slot.
            Screen("action:script.slot1"),
            Screen("program:0123456789abcdef"),
            Screen("program:nonsense"),
            Screen("live:clock", "live:clock"),
            Screen([.. Enumerable.Range(0, 25).Select(n => $"program:{n:x16}")]),
            new([Page("Main", new ScreenPiece("live:clock", ""))]),
            new([Page("Main", new ScreenPiece("live:clock", new string('a', 25)))])
        ];

        foreach (var layout in wrong)
        {
            string? why = host.Screen.Save(layout, "the toolkit");
            Assert.NotNull(why);
            Assert.EndsWith(".", why);
        }

        Assert.Equal(saved, File.ReadAllBytes(ScreenFile));
        Assert.Equal(["pc.lock"], Allowed(host));
    }

    [Fact]
    public void ChangesNothingWhenTheFileCannotBeWritten()
    {
        var host = Ready();
        Directory.CreateDirectory(ScreenFile);

        Assert.NotNull(host.Screen.Save(Screen("action:pc.lock"), "the editor"));

        Assert.Empty(Pieces(host.Screen));
        Assert.Empty(Allowed(host));
    }

    [Theory]
    [InlineData("")]
    [InlineData("""{"version":1,"pages":[""")]
    [InlineData("""{"version":2,"pages":[]}""")]
    [InlineData("""{"version":1,"pages":[],"more":1}""")]
    [InlineData("""{"version":1,"pages":{}}""")]
    [InlineData("""{"version":1,"pages":[{"name":"A"}]}""")]
    [InlineData("""{"version":1,"pages":[{"name":5,"pieces":[]}]}""")]
    [InlineData("""{"version":1,"pages":[{"name":"A","pieces":[{"name":"x"}]}]}""")]
    [InlineData("""{"version":1,"pages":[{"name":"A","pieces":[]},{"name":"a","pieces":[]}]}""")]
    public void AFileThatIsNotValidLeavesTheScreenEmptyAndIsKept(string content)
    {
        File.WriteAllText(ScreenFile, content);

        var host = Start();

        Assert.Empty(host.Screen.Current.Pages);
        Assert.Equal(content, File.ReadAllText(ScreenFile + ".invalid"));
        Assert.Contains("screen.json is not valid", output.ToString());
    }

    [Fact]
    public void SkipsAnUnknownPieceWithAWarning()
    {
        File.WriteAllText(ScreenFile,
            """{"version":1,"pages":[{"name":"A","pieces":[{"id":"tool:later"},{"id":"live:clock"}]}]}""");

        var host = Start();

        Assert.Equal(["live:clock"], Pieces(host.Screen));
        Assert.Contains("does not have: tool:later", output.ToString());
    }

    [Fact]
    public void TheTabletGetsSameUntilAnythingInTheAnswerChanges()
    {
        var host = Ready();
        var empty = Get(host);
        Assert.Empty(empty["data"]!["pages"]!.AsArray());

        host.Screen.Save(Screen(Editor, "action:pc.sleep"), "the editor");
        var first = Get(host, empty["data"]!["screen"]!.GetValue<string>());
        string version = first["data"]!["screen"]!.GetValue<string>();
        Assert.Matches("^[0-9a-f]{16}$", version);
        Assert.Equal($$"""[{"id":"{{Editor}}","name":"Editor"},{"id":"action:pc.sleep"}]""",
            first["data"]!["pages"]![0]!["pieces"]!.ToJsonString());
        var same = Get(host, version);
        Assert.Equal("same", same["status"]!.GetValue<string>());
        Assert.Null(same["data"]);

        host.Grants.SetAllowed("pc.sleep", false);
        Assert.Equal("ok", Get(host, version)["status"]!.GetValue<string>());

        Assert.Null(Send(host, "screen_get", new { known = "XYZ" }));
        Assert.Null(Send(host, "screen_get", new { }));
    }

    [Fact]
    public void AFullScreenOfLongNamesFitsTheFrame()
    {
        // Each of these characters needs a pair, which JSON writes with twelve bytes.
        static string Long(int length) => string.Concat(Enumerable.Repeat("😀", length / 2));
        foreach (var filler in new Func<int, string>[] { Long, length => new string('ç', length) })
        {
            menu = [.. Enumerable.Range(0, 192).Select(n => new StartEntry($"Example.{n}", $"{n:D3}" + filler(60), null))];
            var host = Ready(saveGrants: false);
            var programs = menu.Select(entry => "program:" + ProgramCatalogue.Id(entry.Identifier)).ToArray();
            var layout = new ScreenLayout([.. Enumerable.Range(0, 8).Select(page => new ScreenPage(
                page + filler(30), [.. programs.Skip(page * 24).Take(24).Select(id => new ScreenPiece(id))]))]);

            string? why = host.Screen.Save(layout, "the editor");
            // The file has its own limit, which only names like the first ones can reach.
            if (why is not null)
            {
                Assert.Contains("too long to save", why);
                layout = new([.. layout.Pages.Take(3)]);
                Assert.Null(host.Screen.Save(layout, "the editor"));
            }
            host.Grants.BlockAll();

            var reply = Get(host);

            Assert.InRange(Encoding.UTF8.GetByteCount(reply.ToJsonString(ProbeProtocol.DisplayReplyOptions)), 1,
                DevRequests.ReplyLimit);
            Assert.Equal(layout.Pages.Count, reply["data"]!["pages"]!.AsArray().Count);
            Assert.All(reply["data"]!["pages"]!.AsArray().SelectMany(page => page!["pieces"]!.AsArray()),
                piece => Assert.NotEmpty(piece!["name"]!.GetValue<string>()));
            File.Delete(ScreenFile);
        }
    }

    [Fact]
    public void OpensOnlyAProgramOfTheScreen()
    {
        var host = Ready();
        host.Screen.Save(Screen(Editor), "the editor");

        Assert.Equal("unknown", Open(host, Paint));
        Assert.Equal("opened", Open(host, Editor));
        Assert.Equal(["Example.Editor"], opened);

        locked = true;
        Assert.Equal("locked", Open(host, Editor));
        locked = false;
        host.Grants.SetAllowed("app.screen", false);
        Assert.Equal("blocked", Open(host, Editor));
        Assert.Single(opened);
    }

    [Fact]
    public void AProgramThatLeftTheStartMenuIsUnknownAndKeepsItsName()
    {
        Ready().Screen.Save(Screen(Editor), "the editor");
        menu = [new("Example.Paint", "Paint", null)];

        var host = Ready();

        Assert.Equal("unknown", Open(host, Editor));
        Assert.Equal("Editor", Get(host)["data"]!["pages"]![0]!["pieces"]![0]!["name"]!.GetValue<string>());
        // It can stay while other pieces change.
        Assert.Null(host.Screen.Save(Screen(Editor, "live:clock"), "the editor"));
        Assert.Empty(opened);
    }

    [Fact]
    public void OffersPiecesWithoutWaitingForTheStartMenu()
    {
        File.WriteAllText(Path.Combine(folder, "tool.txt"), "notes");
        File.WriteAllText(Path.Combine(folder, TargetLaunch.FileName), JsonSerializer.Serialize(
            new { version = 1, targets = new[] { new { slot = 2, path = Path.Combine(folder, "tool.txt") } } }));
        menuMayRead.Reset();
        var host = Start();
        using var changed = new SemaphoreSlim(0);
        host.Screen.Changed += () => changed.Release();

        var early = host.Screen.Options();
        Assert.False(early.ProgramsReady);
        Assert.DoesNotContain(early.Options, option => option.Id.StartsWith("program:", StringComparison.Ordinal));
        Assert.DoesNotContain(early.Options, option => option.Id.Contains("counter.", StringComparison.Ordinal));
        Assert.Contains("not ready", host.Screen.Save(Screen(Editor), "the toolkit"));
        menuMayRead.Set();
        Assert.True(changed.Wait(TimeSpan.FromSeconds(10)));

        var options = host.Screen.Options();
        Assert.True(options.ProgramsReady);
        Assert.Equal("Editor", options.Options.Single(option => option.Id == Editor).Name);
        if (OperatingSystem.IsWindows())
        {
            Assert.Equal("tool.txt", options.Options.Single(option => option.Id == "action:open.slot2").Name);
            Assert.DoesNotContain(options.Options, option => option.Id == "action:open.slot1");
        }
        var known = host.Grants.List().Select(grant => grant.Id).ToHashSet();
        Assert.All(options.Options.SelectMany(option => option.Permissions), id => Assert.Contains(id, known));
    }

    [Fact]
    public void AMacroAlsoAllowsWhatItsStepsNeed()
    {
        if (!OperatingSystem.IsWindows()) return;
        File.WriteAllText(Path.Combine(folder, MacroLaunch.FileName),
            """{"version":1,"macros":[{"slot":1,"steps":[{"action":"media.next"},{"delayMs":100},{"action":"pc.lock"}]}]}""");
        var host = Ready();
        Assert.Equal(["macro.slot1", "media.next", "pc.lock"],
            host.Screen.Options().Options.Single(option => option.Id == "action:macro.slot1").Permissions);

        host.Screen.Save(Screen("action:macro.slot1", "action:media.next"), "the editor");
        Assert.Equal(["macro.slot1", "media.next", "pc.lock"], Allowed(host));

        host.Grants.SetAllowed("pc.lock", false);
        Assert.Equal(["pc.lock"], host.Screen.Blocked("action:macro.slot1"));
        host.Screen.Allow("action:macro.slot1");
        Assert.Empty(host.Screen.Blocked("action:macro.slot1"));

        // Another piece still needs one of the steps.
        host.Screen.Save(Screen("action:media.next"), "the editor");
        Assert.Equal(["media.next"], Allowed(host));
    }

    [Fact]
    public void TellsOfAChangeOnce()
    {
        var host = Ready();
        int screens = 0, grants = 0;
        host.Screen.Changed += () => screens++;
        host.Grants.Changed += () => grants++;

        host.Screen.Save(Screen("tool:input", "action:pc.lock"), "the editor");
        Assert.Equal((1, 1), (screens, grants));

        // The same screen again is no change.
        host.Screen.Save(Screen("tool:input", "action:pc.lock"), "the editor");
        Assert.Equal((1, 1), (screens, grants));

        // Only the order.
        host.Screen.Save(Screen("action:pc.lock", "tool:input"), "the editor");
        Assert.Equal((2, 1), (screens, grants));
    }

    [Fact]
    public async Task TheTabletAndTheEditorCanWorkAtTheSameTime()
    {
        var host = Ready();
        var stop = DateTime.UtcNow + TimeSpan.FromSeconds(2);
        var tablet = Task.Factory.StartNew(() =>
        {
            while (DateTime.UtcNow < stop)
            {
                Get(host);
                Open(host, Paint);
            }
        }, TaskCreationOptions.LongRunning);
        var editor = Task.Factory.StartNew(() =>
        {
            for (int round = 0; DateTime.UtcNow < stop; round++)
            {
                host.Screen.Save(Screen(round % 2 == 0 ? [Editor, "action:pc.lock"] : ["tool:agents"]), "the editor");
                host.Screen.Allow("tool:agents");
                if (round % 5 == 0) host.Screen.Undo("the editor");
                if (round % 7 == 0) host.Grants.BlockAll();
            }
        }, TaskCreationOptions.LongRunning);

        await Task.WhenAll(tablet, editor).WaitAsync(TimeSpan.FromSeconds(30));
    }
}
