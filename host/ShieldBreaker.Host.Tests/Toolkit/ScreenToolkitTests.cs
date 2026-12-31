using System.Text;
using System.Text.Json.Nodes;
using ShieldBreaker.Host.Toolkit;

namespace ShieldBreaker.Host.Tests.Toolkit;

public sealed class ScreenToolkitTests
{
    private readonly FakeScreenDesk desk = new();
    private readonly List<string> summaries = [];
    private readonly List<string> log = [];
    private readonly ScreenToolkit toolkit;

    public ScreenToolkitTests()
    {
        toolkit = new(() => desk, log.Add);
        toolkit.ChangedByToolkit += summaries.Add;
    }

    [Fact]
    public void WriteSaysWhatChangedAndWhichPermissions()
    {
        var result = Write("""{"id":"program:a1"},{"id":"action:pc.sleep","name":"Nap"}""");

        Assert.True((bool)result["changed"]!);
        Assert.Equal(["app.screen", "pc.sleep"], Texts(result["permissionsAllowed"]));
        Assert.Empty(Texts(result["permissionsBlocked"]));
        Assert.Equal(["program:a1", "action:pc.sleep"], Ids(result["added"]));
        Assert.Equal("Visual Studio Code", (string)result["added"]![0]!["label"]!);
        Assert.Equal([ScreenToolkit.ChangedBy], desk.Changes);
        Assert.Equal("2 pieces on 1 page. Allowed: app.screen, pc.sleep.", Assert.Single(summaries));

        result = Write("""{"id":"program:a1","name":"Editor"}""");

        Assert.Equal(["pc.sleep"], Texts(result["permissionsBlocked"]));
        Assert.Empty(Texts(result["permissionsAllowed"]));
        Assert.Equal(["action:pc.sleep"], Ids(result["removed"]));
        Assert.Equal(["program:a1"], Ids(result["renamed"]));
    }

    [Fact]
    public void WriteOfTheSameScreenChangesNothingAndLeavesABlockedPieceBlocked()
    {
        Write("""{"id":"action:pc.sleep"}""");
        desk.Allowed.Clear();

        var result = Write("""{"id":"action:pc.sleep"}""");

        Assert.False((bool)result["changed"]!);
        Assert.Equal(["action:pc.sleep"], Ids(result["piecesStillBlocked"]));
        Assert.Single(desk.Changes);
        Assert.Single(summaries);
    }

    [Fact]
    public void ReadGivesPagesNamesAndBlockedPieces()
    {
        Write("""{"id":"program:b2","name":"Notes"},{"id":"action:pc.sleep"}""");
        desk.Allowed.Remove("pc.sleep");

        var result = Result("screen_read", "{}");

        var pieces = result["pages"]![0]!["pieces"]!.AsArray();
        Assert.Equal("Main", (string)result["pages"]![0]!["name"]!);
        Assert.Equal("Bloco de notas", (string)pieces[0]!["label"]!);
        Assert.Equal("Notes", (string)pieces[0]!["name"]!);
        Assert.Empty(Texts(pieces[0]!["blocked"]));
        Assert.Equal(["pc.sleep"], Texts(pieces[1]!["blocked"]));
        Assert.True((bool)result["canUndo"]!);
        Assert.True((bool)result["programsReady"]!);
    }

    [Fact]
    public void OptionsMatchEveryWordAndComeFiftyAtATime()
    {
        desk.Offered.AddRange(Enumerable.Range(0, 120)
            .Select(number => new ScreenOption($"program:x{number}", $"Tool {number:000}", "Programs", ["app.screen"])));
        desk.Ready = false;

        var found = Result("screen_options", """{"query":"STUDIO visual"}""");
        Assert.Equal(["program:a1"], Ids(found["options"]));
        Assert.Equal(["app.screen"], Texts(found["options"]![0]!["permissions"]));
        Assert.False((bool)found["programsReady"]!);

        var page = Result("screen_options", """{"query":"tool program:x","offset":100}""");
        Assert.Equal(120, (int)page["total"]!);
        Assert.Equal(20, page["options"]!.AsArray().Count);
        Assert.Equal(50, Result("screen_options", "{}")["options"]!.AsArray().Count);
        Assert.Equal(0, (int)Result("screen_options", """{"query":"photoshop"}""")["total"]!);
        Assert.Empty(desk.Changes);
    }

    [Fact]
    public void ARefusedScreenGivesTheSentenceOfTheHostAndChangesNothing()
    {
        var answer = Ask("screen_write", """{"pages":[{"name":"Main","pieces":[{"id":"program:none"}]}]}""");

        Assert.False((bool)answer["ok"]!);
        Assert.Equal("The screen has a piece that this PC does not know.", (string)answer["error"]!);
        Assert.Empty(desk.Changes);
        Assert.Empty(summaries);
    }

    [Theory]
    [InlineData("screen_write", "{}")]
    [InlineData("screen_write", """{"pages":{}}""")]
    [InlineData("screen_write", """{"pages":[1]}""")]
    [InlineData("screen_write", """{"pages":[{"name":"Main"}]}""")]
    [InlineData("screen_write", """{"pages":[{"name":"Main","pieces":[{"id":4}]}]}""")]
    [InlineData("screen_write", """{"pages":[{"name":"Main","pieces":[{"id":"program:a1","title":"x"}]}]}""")]
    [InlineData("screen_write", """{"pages":[],"allow":["agent.prompt"]}""")]
    [InlineData("screen_options", """{"query":4}""")]
    [InlineData("screen_options", """{"offset":-1}""")]
    [InlineData("screen_read", """{"page":"Main"}""")]
    [InlineData("screen_allow", "{}")]
    public void WrongArgumentsAndUnknownToolsChangeNothing(string tool, string arguments)
    {
        var answer = Ask(tool, arguments);

        Assert.False((bool)answer["ok"]!);
        Assert.NotEmpty((string)answer["error"]!);
        Assert.Empty(desk.Changes);
        Assert.Empty(log);
    }

    [Fact]
    public void UndoBringsBackTheScreenAndItsPermissions()
    {
        Assert.False((bool)Ask("screen_undo", "{}")["ok"]!);
        Write("""{"id":"action:pc.sleep"}""");

        var result = Result("screen_undo", "{}");

        Assert.Equal(["pc.sleep"], Texts(result["permissionsBlocked"]));
        Assert.Empty(desk.Current.Pages);
        Assert.Equal(2, summaries.Count);
    }

    [Fact]
    public void TheNotificationUndoesOnlyWhileTheScreenIsStillTheOneOfTheToolkit()
    {
        Assert.Equal(ToolkitUndo.ChangedSince, toolkit.UndoLast("test"));
        Write("""{"id":"program:a1"}""");
        desk.Save(new([new("Mine", [new("program:b2")])]), "the owner");

        Assert.Equal(ToolkitUndo.ChangedSince, toolkit.UndoLast("test"));
        Assert.Equal("Mine", desk.Current.Pages[0].Name);

        Write("""{"id":"program:a1"}""");
        Assert.Equal(ToolkitUndo.Done, toolkit.UndoLast("test"));
        Assert.Equal("Mine", desk.Current.Pages[0].Name);
        Assert.Equal(ToolkitUndo.ChangedSince, toolkit.UndoLast("test"));
    }

    [Fact]
    public void EveryRequestAsksForTheScreenAgainAndALostStepIsNotAnUndo()
    {
        var current = desk;
        var swapped = new ScreenToolkit(() => current, log.Add);
        swapped.Answer(Request("screen_write", """{"pages":[{"name":"Main","pieces":[{"id":"program:a1"}]}]}"""));

        // As after a pairing: another object with the same screen and no step back.
        current = new FakeScreenDesk();
        current.Save(desk.Current, "the file");
        current.ForgetStep();

        Assert.Equal(ToolkitUndo.StepGone, swapped.UndoLast("test"));
        var answer = Parse(swapped.Answer(Request("screen_undo", "{}")));
        Assert.False((bool)answer["ok"]!);
        Assert.Single(current.Current.Pages);
    }

    [Fact]
    public void WithoutAHostOrAfterAFailureTheAnswerSaysSo()
    {
        var closed = new ScreenToolkit(() => null, log.Add);
        Assert.Equal(ScreenToolkit.NotRunning, (string)Parse(closed.Answer(Request("screen_read", "{}")))["error"]!);

        desk.Failure = new IOException(@"C:\Users\someone\screen.json");

        var answer = Ask("screen_read", "{}");

        Assert.DoesNotContain("someone", (string)answer["error"]!);
        Assert.Equal("The toolkit could not do screen_read: IOException.", Assert.Single(log));
    }

    [Theory]
    [InlineData("")]
    [InlineData("hello")]
    [InlineData("[]")]
    [InlineData("""{"tool":"screen_read"}""")]
    [InlineData("""{"tool":1,"arguments":{}}""")]
    [InlineData("""{"tool":"\ud800","arguments":{}}""")]
    public void BytesThatAreNoRequestGetNoAnswer(string bytes) =>
        Assert.Null(toolkit.Answer(Encoding.UTF8.GetBytes(bytes)));

    private JsonNode Write(string pieces) =>
        Result("screen_write", $$"""{"pages":[{"name":"Main","pieces":[{{pieces}}]}]}""");

    private JsonNode Result(string tool, string arguments)
    {
        var answer = Ask(tool, arguments);
        Assert.True((bool)answer["ok"]!, answer.ToJsonString());
        return answer["result"]!;
    }

    private JsonNode Ask(string tool, string arguments) => Parse(toolkit.Answer(Request(tool, arguments)));

    private static byte[] Request(string tool, string arguments) =>
        Encoding.UTF8.GetBytes($$"""{"tool":"{{tool}}","arguments":{{arguments}}}""");

    private static JsonNode Parse(byte[]? answer) => JsonNode.Parse(answer)!;

    private static string[] Texts(JsonNode? list) => [.. list!.AsArray().Select(item => (string)item!)];

    private static string[] Ids(JsonNode? list) => [.. list!.AsArray().Select(item => (string)item!["id"]!)];
}
