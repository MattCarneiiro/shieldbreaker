using System.Text.Json.Nodes;

namespace ShieldBreaker.Host.Tests;

public sealed class ClaudeSessionStoreTests : IDisposable
{
    private sealed class Clock : TimeProvider
    {
        internal DateTimeOffset Now = new(2026, 12, 27, 23, 30, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
        public override TimeZoneInfo LocalTimeZone { get; } =
            TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromHours(-3), "test", "test");
    }

    private readonly string directory = Path.Combine(Path.GetTempPath(), $"shield-claude-{Guid.NewGuid():N}");
    private readonly Clock clock = new();
    private readonly FakeClaude claude = new();
    private readonly ClaudeSessionStore store;
    private string Stored => Path.Combine(directory, "data", ClaudeSessionStore.FileName);

    public ClaudeSessionStoreTests() => store = new(Stored, clock);

    public void Dispose()
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }

    private static string NewId() => Guid.NewGuid().ToString();

    private void Save(string id, string folder = FakeClaude.Folder)
    {
        clock.Now = clock.Now.AddMinutes(1);
        store.Save(id, folder);
    }

    private ClaudeCodeAdapter Adapter() => new(claude.Start, store);

    private IAgentConnection Open(string? savedId = null) =>
        Adapter().Open(FakeClaude.Definition(), FakeClaude.Folder, savedId, claude);

    private async Task<string[]> Listed() => [.. (await Adapter()
        .ListSaved(FakeClaude.Definition(), FakeClaude.Folder, CancellationToken.None)).Select(item => item.Id)];

    [Fact]
    public async Task AConversationIsListedAfterItsFirstCompletedTurn()
    {
        var connection = Open();
        string id = claude.Commands[0].Arguments[^1];
        claude.Says(FakeClaude.Opened);
        Assert.Empty(await Listed());
        connection.Prompt("Secret words");
        connection.Interrupt();
        claude.Says("""{"type":"result","subtype":"error_during_execution","is_error":true}""");
        Assert.False(File.Exists(Stored));

        connection.Prompt("Secret words");
        claude.Says("""{"type":"assistant","message":{"content":[{"type":"text","text":"Private answer"}]}}""",
            FakeClaude.Completed);
        var first = Assert.Single(store.List(FakeClaude.Folder));
        Assert.Equal((id, "Conversation of 2026-12-27 20:30", clock.Now), (first.Id, first.Title, first.Updated));

        clock.Now = clock.Now.AddHours(4);
        connection.Prompt("More");
        claude.Says(FakeClaude.Completed);
        Assert.Equal("Conversation of 2026-12-28 00:30", Assert.Single(store.List(FakeClaude.Folder)).Title);

        string text = File.ReadAllText(Stored);
        Assert.DoesNotContain("Secret", text);
        Assert.DoesNotContain("Private", text);
        Assert.Equal(["version", "sessions"], JsonNode.Parse(text)!.AsObject().Select(field => field.Key));
        Assert.Equal(["id", "folder", "updated"],
            JsonNode.Parse(text)!["sessions"]![0]!.AsObject().Select(field => field.Key));
        Assert.Equal([Stored], Directory.GetFiles(Path.GetDirectoryName(Stored)!));
    }

    [Fact]
    public void EachFolderKeepsItsNewestTenAndAllTogetherEighty()
    {
        var ids = Enumerable.Range(0, 12).Select(_ => NewId()).ToArray();
        foreach (string id in ids) Save(id);
        Assert.Equal(ids.Reverse().Take(10), store.List(@"c:\work\shield\").Select(item => item.Id));
        Save(ids[5]);
        Assert.Equal(ids[5], store.List(FakeClaude.Folder)[0].Id);
        Assert.Empty(store.List(@"C:\Work\Other"));

        for (int folder = 0; folder < 8; folder++)
            for (int number = 0; number < 10; number++)
                Save(NewId(), $@"C:\Work\P{folder}");
        Assert.Empty(store.List(FakeClaude.Folder));
        Assert.Equal(10, store.List(@"C:\Work\P0").Count);
        Assert.Equal(ClaudeSessionStore.MaxTotal, JsonNode.Parse(File.ReadAllText(Stored))!["sessions"]!.AsArray().Count);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("""{"version":2,"sessions":[]}""")]
    [InlineData("""{"version":1}""")]
    [InlineData("""{"version":1,"sessions":[null]}""")]
    [InlineData("""{"version":1,"sessions":[{"id":"--x","folder":"C:\\Work\\Shield","updated":"2026-12-27T00:00:00Z"}]}""")]
    [InlineData("""{"version":1,"sessions":[{"id":"00000000-0000-0000-0000-000000000001","updated":"x"}]}""")]
    public void AnInvalidFileIsIgnoredAndReplaced(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Stored)!);
        File.WriteAllText(Stored, content);
        Assert.Empty(store.List(FakeClaude.Folder));
        store.Remove(NewId());
        Assert.Equal(content, File.ReadAllText(Stored));
        string id = NewId();
        Save(id);
        Assert.Equal(id, Assert.Single(store.List(FakeClaude.Folder)).Id);
    }

    [Fact]
    public void ALockedFileIsNotReplaced()
    {
        string id = NewId();
        Save(id);
        using (File.Open(Stored, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Empty(store.List(FakeClaude.Folder));
            Save(NewId());
        }
        Assert.Equal(id, Assert.Single(store.List(FakeClaude.Folder)).Id);
    }

    [Fact]
    public void ADiskFailureDoesNotStopTheAgent()
    {
        // A file in the place of the folder makes every write fail.
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.GetDirectoryName(Stored)!, "");
        var connection = Open();
        claude.Says(FakeClaude.Opened);
        connection.Prompt("Hello");
        claude.Says(FakeClaude.Completed);
        Assert.Equal("turn Completed", claude.Calls[^1]);
        Assert.Empty(store.List(FakeClaude.Folder));
    }

    [Theory]
    [InlineData("""{"type":"result","subtype":"error_during_execution","is_error":true,"errors":["No conversation found."]}""",
        null, "exited Claude Code could not continue this conversation. No conversation found.")]
    [InlineData("""{"type":"control_response","response":{"subtype":"error","request_id":"init","error":"No."}}""",
        null, "exited Claude Code could not continue this conversation. No.")]
    [InlineData(null, 1, "exited Claude Code could not continue this conversation. Exit code 1.")]
    public async Task ARefusedConversationLeavesTheList(string? message, int? exitCode, string expected)
    {
        string id = NewId();
        string kept = NewId();
        Save(kept);
        Save(id);
        using var connection = Open(id);
        if (message is not null) claude.Says(message);
        else claude.Ends(exitCode);
        Assert.Equal([expected], claude.Calls);
        Assert.Equal([kept], await Listed());
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    public async Task AnUnclearEndKeepsTheConversation(int? exitCode)
    {
        string id = NewId();
        Save(id);
        Open(id);
        claude.Ends(exitCode);
        Assert.Equal([id], await Listed());
    }

    [Fact]
    public async Task AContinuedConversationStaysAfterAFailureOrAClose()
    {
        string id = NewId();
        Save(id);
        Open(id).Dispose();
        claude.Ends(1);
        var connection = Open(id);
        claude.Says(FakeClaude.Opened);
        connection.Prompt("Hello");
        claude.Says("""{"type":"result","subtype":"success","is_error":true,"result":"Please run /login."}""");
        claude.Ends(1);
        Assert.Equal([id], await Listed());
    }
}
