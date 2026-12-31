using System.Text.Json;

namespace ShieldBreaker.Host.Tests;

public sealed class ProgramsTests
{
    /// <summary>A Start menu in memory, with a clock that only the test moves.</summary>
    private sealed class Pc : TimeProvider
    {
        internal List<StartEntry> Menu = [App("Editor"), App("Mail")];
        internal readonly List<string> Opened = [];
        internal readonly List<string> Log = [];
        internal readonly ManualResetEventSlim Reading = new(true);
        internal int Reads;
        internal bool Broken, Refuses, Locked;
        internal TimeSpan Now;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Now.Ticks;

        internal StartPrograms Programs(string? ownPath = null) => new(new(Read, Start), this, Write, ownPath);

        private IReadOnlyList<StartEntry> Read()
        {
            Reading.Wait(TimeSpan.FromSeconds(20));
            Interlocked.Increment(ref Reads);
            return Broken ? throw new InvalidOperationException("No shell.") : [.. Menu];
        }

        private bool Start(string identifier)
        {
            lock (Opened) Opened.Add(identifier);
            return !Refuses;
        }

        private void Write(string line)
        {
            lock (Log) Log.Add(line);
        }
    }

    private readonly Pc pc = new();

    private static StartEntry App(string name, string? target = null) =>
        new($@"{{6D809377-6AF0-444B-8957-A3773F02200E}}\{name}\{name}.exe", name, target ?? $@"C:\Apps\{name}\{name}.exe");

    private static string[] Names(params StartEntry[] entries) =>
        ProgramCatalogue.From(entries, @"C:\Tools\Host\host.exe").Select(program => program.Name).ToArray();

    private static void Until(Func<bool> done) =>
        Assert.True(SpinWait.SpinUntil(done, TimeSpan.FromSeconds(10)), "Timed out.");

    private static StartPrograms Loaded(StartPrograms programs)
    {
        Until(() => programs.Current(refresh: false).State == ProgramsState.Ready);
        return programs;
    }

    [Fact]
    public void KeepsClassicAndStorePrograms() => Assert.Equal(["Calculator", "Editor", "File Explorer", "Game"], Names(
        App("Editor"),
        new("Example.Calculator_8wekyb3d8bbwe!App", "Calculator", null),
        new("Microsoft.Windows.Explorer", "File Explorer", ""),
        // A game of Steam has a link of its own, which is not a web page.
        new("steam://rungameid/12", "Game", "steam://rungameid/12")));

    [Theory]
    [InlineData("Website", "https://example.com/", null)]
    [InlineData("Website", "Example.Id", "http://example.com/start")]
    [InlineData("Notes", @"C:\Apps\notes.txt", null)]
    [InlineData("Guide", "Example.Id", @"C:\Apps\guide.pdf")]
    [InlineData("Licence", "Example.Id", @"C:\Apps\licence.html")]
    [InlineData("Online", "Example.Id", @"C:\Apps\online.url")]
    [InlineData("Editor Help", "Example.Id", @"C:\Apps\editor.exe")]
    [InlineData("Ajuda do Editor", "Example.Id", @"C:\Apps\editor.exe")]
    [InlineData("Editor Documentation", "Example.Id", null)]
    [InlineData("Editor Module Docs (64-bit)", "Example.Id", @"C:\Apps\editor.exe")]
    [InlineData("Installation notes", "file://C:\\Apps/doc/notes.html", "file://C:\\Apps/doc/notes.html")]
    [InlineData("Manual do Editor", "Example.Id", null)]
    [InlineData("Editor - Release Notes", "Example.Id", null)]
    [InlineData("Uninstall Editor", "Example.Id", @"C:\Apps\editor.exe")]
    [InlineData("Desinstalar o Editor", "Example.Id", null)]
    [InlineData("Editor - Desinstalar", "Example.Id", null)]
    [InlineData("Desinstalador do Editor", "Example.Id", null)]
    [InlineData("Remove Editor", "Example.Id", @"C:\Apps\unins000.exe")]
    [InlineData("Remover Editor", "Example.Id", @"C:\Apps\uninstall.exe")]
    [InlineData("Remove Editor too", "Example.Id", @"C:\Windows\System32\msiexec.exe")]
    [InlineData("ShieldBreaker", "Example.Id", null)]
    [InlineData("ShieldBreaker Settings", "Example.Id", null)]
    [InlineData("Panel", "Example.Id", @"C:\Apps\ShieldBreaker.Desktop.exe")]
    [InlineData("Panel", "Example.Id", @"C:\Tools\Host\HOST.exe")]
    public void LeavesOutWhatIsNotAProgramToOpen(string name, string identifier, string? target) =>
        Assert.Empty(Names(new StartEntry(identifier, name, target)));

    [Fact]
    public void KeepsAProgramWhoseNameOnlyMentionsSuchAWord() =>
        Assert.Equal(["Get Helpful", "Help Desk", "Manualidades", "Revo Uninstaller"],
            Names(App("Help Desk"), App("Get Helpful"), App("Manualidades"), App("Revo Uninstaller")));

    [Fact]
    public void NumbersRepeatedNamesInTheSameWayEveryTime()
    {
        StartEntry[] menu =
        [
            new("Example.B", "Editor", null), new("Example.A", "editor", null), new("Example.C", "Editor", null),
            new("Example.C", "Editor", null), new("Example.D", "Editor (2)", null)
        ];

        var first = ProgramCatalogue.From(menu, null);
        var again = ProgramCatalogue.From(menu.Reverse(), null);

        Assert.Equal(first, again);
        Assert.Equal(4, first.Count);
        Assert.Equal(4, first.Select(program => program.Name.ToUpperInvariant()).Distinct().Count());
        Assert.Contains(first, program => program.Name == "editor" && program.Identifier == "Example.A");
    }

    [Fact]
    public void CleansAndCutsNames()
    {
        string name = Assert.Single(Names(new StartEntry("Example.Id", "  Big\tGreen\r\n\u0007‮Editor \ud800 ", null)));
        Assert.Equal("Big Green Editor", name);

        // A cut between the two halves of a character would leave a broken one.
        string cut = Assert.Single(Names(new StartEntry("Example.Id", new string('a', 63) + "😀 more", null)));
        Assert.Equal(new string('a', 63), cut);

        var twins = Names(new StartEntry("Example.A", new string('b', 90), null), new StartEntry("Example.B", new string('b', 90), null));
        Assert.All(twins, twin => Assert.Equal(ProgramCatalogue.LongestName, twin.Length));
        Assert.Contains(twins, twin => twin.EndsWith(" (2)", StringComparison.Ordinal));
        Assert.Empty(Names(new StartEntry("Example.Id", "\u0001 ", null)));
    }

    [Fact]
    public void GivesEachProgramAShortStableIdThatTellsNothing()
    {
        string id = ProgramCatalogue.Id(App("Editor").Identifier);

        Assert.Matches("^[0-9a-f]{16}$", id);
        Assert.Equal(id, ProgramCatalogue.From([App("Editor")], null)[0].Id);
        Assert.NotEqual(id, ProgramCatalogue.Id(App("Mail").Identifier));
    }

    [Fact]
    public void ReadsTheMenuInTheBackgroundOnceAndAgainAfterFiveMinutes()
    {
        pc.Reading.Reset();
        var programs = pc.Programs();
        Assert.Equal(ProgramsState.Loading, programs.Current(refresh: true).State);
        Assert.Equal(ProgramsState.Loading, programs.Current(refresh: true).State);
        pc.Reading.Set();
        string version = Loaded(programs).Current(refresh: true).List!.Version;
        Assert.Equal(1, pc.Reads);

        pc.Menu.Add(App("Paint"));
        pc.Now += StartPrograms.Fresh - TimeSpan.FromSeconds(1);
        Assert.Equal(version, programs.Current(refresh: true).List!.Version);
        Assert.Equal(1, pc.Reads);

        pc.Now += TimeSpan.FromSeconds(1);
        // A later page keeps the list of the first one.
        programs.Current(refresh: false);
        Assert.Equal(1, pc.Reads);
        // The old list serves while the new one is read.
        pc.Reading.Reset();
        Assert.Equal(version, programs.Current(refresh: true).List!.Version);
        pc.Reading.Set();
        Until(() => programs.Current(refresh: false).List!.Version != version);
        Assert.Equal(3, programs.Current(refresh: false).List!.Programs.Count);
        Assert.Equal(2, pc.Reads);
    }

    [Fact]
    public void TriesAgainAfterAPauseAndKeepsTheOldList()
    {
        pc.Broken = true;
        var programs = pc.Programs();
        programs.Current(refresh: true);
        Until(() => programs.Current(refresh: true).State == ProgramsState.Failed);
        Assert.Equal(1, pc.Reads);
        Assert.Contains(pc.Log, line => line.StartsWith("Could not read the Start menu", StringComparison.Ordinal));

        pc.Broken = false;
        pc.Now += StartPrograms.AfterFailure;
        Assert.NotEqual(ProgramsState.Failed, programs.Current(refresh: true).State);
        Loaded(programs);

        pc.Broken = true;
        pc.Now += StartPrograms.Fresh;
        programs.Current(refresh: true);
        Until(() => pc.Reads == 3);
        Assert.Equal(2, programs.Current(refresh: true).List!.Programs.Count);
    }

    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    private static DevReply List(StartPrograms programs, int from) =>
        new ProgramsListHandler(programs).Respond(Json(new { from = $"{from}" }), null!);

    private DevReply Open(StartPrograms programs, string id) =>
        new ProgramsOpenHandler(programs, () => pc.Locked).Respond(Json(new { id }), null!);

    [Fact]
    public void ListsPagesThatFitTheFrameAndNamesNoPath()
    {
        // Long names with accents make the frame the limit, not the count of the page.
        pc.Menu = Enumerable.Range(0, 300).Select(n => App($"Programa de edição número {n:D3} " + new string('ç', 40))).ToList();
        var programs = pc.Programs();
        var handler = new ProgramsListHandler(programs);
        var requests = new DevRequests(handler);
        requests.SetAllowed("app.open", true);
        Assert.Equal("loading", List(programs, 0).Status);
        Loaded(programs);

        var names = new List<string>();
        var versions = new HashSet<string>();
        for (int from = 0, total = 1; from < total;)
        {
            var reply = requests.Respond("programs_list",
                Json(new { version = 1, type = "programs_list", requestId = Guid.NewGuid(), from = $"{from}" }), 4,
                Guid.NewGuid(), null!);
            string body = System.Text.Encoding.UTF8.GetString(reply!.Body);
            Assert.InRange(reply.Body.Length, 1, DevRequests.ReplyLimit);
            Assert.DoesNotContain(".exe", body);
            Assert.DoesNotContain("6D809377", body);
            var data = JsonDocument.Parse(body).RootElement.GetProperty("data");
            Assert.Equal(from, data.GetProperty("from").GetInt32());
            total = data.GetProperty("total").GetInt32();
            versions.Add(data.GetProperty("version").GetString()!);
            var page = data.GetProperty("programs").EnumerateArray().ToList();
            Assert.NotEmpty(page);
            names.AddRange(page.Select(item => item.GetProperty("name").GetString()!));
            from += page.Count;
        }

        Assert.Equal(300, names.Count);
        Assert.Equal(300, names.Distinct().Count());
        Assert.Single(versions);
    }

    [Fact]
    public void AnswersAPositionPastTheEndWithAnEmptyPage()
    {
        var programs = pc.Programs();
        programs.Current(refresh: true);
        Loaded(programs);

        string json = JsonSerializer.Serialize(List(programs, 7).Data);
        Assert.Contains("\"total\":2", json);
        Assert.Contains("\"programs\":[]", json);
    }

    [Fact]
    public void NeedsItsGrantAndStrictArguments()
    {
        var programs = pc.Programs();
        var list = new ProgramsListHandler(programs);
        var open = new ProgramsOpenHandler(programs, () => false);

        Assert.Equal(StartPrograms.Permission, list.Permission);
        Assert.Equal(StartPrograms.Permission, open.Permission);
        var requests = new DevRequests(list, open);
        var reply = requests.Respond("programs_open", Json(new { id = "0123456789abcdef" }), 4, Guid.NewGuid(), null!);
        Assert.Contains("blocked", System.Text.Encoding.UTF8.GetString(reply!.Body));
        Assert.Equal(0, pc.Reads);

        foreach (string from in new[] { "0", "1", "2000" }) Assert.True(list.IsValid(Json(new { from }), 1));
        foreach (object from in new object[] { "", "-1", "01", "+1", " 1", "2001", "1.0", "10000", 0 })
            Assert.False(list.IsValid(Json(new { from }), 1), $"{from}");
        Assert.False(list.IsValid(Json(new { from = "0" }), 2));
        Assert.False(list.IsValid(Json(new { }), 0));

        Assert.True(open.IsValid(Json(new { id = "0123456789abcdef" }), 1));
        foreach (object id in new object[] { "", "0123456789abcde", "0123456789abcdef0", "0123456789ABCDEF", "0123456789abcdeg", 1,
            @"C:\Apps\a.exe", })
            Assert.False(open.IsValid(Json(new { id }), 1), $"{id}");
        Assert.False(open.IsValid(Json(new { id = "0123456789abcdef" }), 2));
    }

    [Fact]
    public void OpensOnlyAProgramOfTheListAndLogsItsName()
    {
        var programs = pc.Programs();
        string editor = ProgramCatalogue.Id(App("Editor").Identifier);
        // Nothing was read yet, so no id is known.
        Assert.Equal("unknown", Open(programs, editor).Status);
        Loaded(programs);

        Assert.Equal("unknown", Open(programs, "0123456789abcdef").Status);
        var opened = Open(programs, editor);

        Assert.Equal("opened", opened.Status);
        Assert.Null(opened.Data);
        Assert.Equal("Tablet opened Editor.", opened.Log);
        Assert.Equal([App("Editor").Identifier], pc.Opened);
    }

    [Fact]
    public void OpensNothingOnALockedPcAndTellsAFailure()
    {
        var programs = pc.Programs();
        programs.Current(refresh: true);
        Loaded(programs);
        string mail = ProgramCatalogue.Id(App("Mail").Identifier);

        pc.Locked = true;
        Assert.Equal("locked", Open(programs, mail).Status);
        Assert.Empty(pc.Opened);

        pc.Locked = false;
        pc.Refuses = true;
        var failed = Open(programs, mail);
        Assert.Equal("failed", failed.Status);
        Assert.Equal("Tablet could not open Mail.", failed.Log);
    }

    [Fact]
    public void DoesNotWaitForAProgramThatWindowsStillAsksAbout()
    {
        using var answer = new ManualResetEventSlim();
        var log = new List<string>();
        var programs = new StartPrograms(new(() => [App("Editor")], _ =>
        {
            answer.Wait(TimeSpan.FromSeconds(20));
            return false;
        }), TimeProvider.System, line => { lock (log) log.Add(line); });
        programs.Current(refresh: true);
        Loaded(programs);

        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.True(programs.Open(programs.Current(refresh: false).List!.Programs[0]));
        Assert.InRange(clock.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(2));

        answer.Set();
        Until(() => { lock (log) return log.Contains("Windows could not open Editor."); });
    }
}
