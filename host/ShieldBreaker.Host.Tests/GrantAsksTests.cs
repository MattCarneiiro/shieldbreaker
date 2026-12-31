using System.Runtime.InteropServices;
using System.Text.Json;
using ShieldBreaker.Host.Tests.Integration;

namespace ShieldBreaker.Host.Tests;

public sealed class GrantAsksTests
{
    private sealed class Clock : TimeProvider
    {
        private long now;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => Interlocked.Read(ref now);
        internal void Pass(double seconds) => Interlocked.Add(ref now, (long)Math.Round(seconds * 1000));
    }

    private sealed class Request(string type, string permission) : IDevRequest
    {
        public string Type => type;
        public DevPermission? Permission => new(permission, $"Use {permission}.");
        public DevReply Respond(JsonElement root, DevSession session) => new("ok");
    }

    private readonly Clock clock = new();
    private readonly HostLog log = new();
    private readonly DevRequests dev;
    private readonly HostGrants grants;
    private readonly GrantAsks asks;
    private bool locked;
    private int changes;

    public GrantAsksTests()
    {
        dev = new DevRequests(new GrantAskRequest(() => asks!), new Request("first_run", "first.run"),
            new Request("second_run", "second.run"), new Request("third_run", "third.run"));
        grants = new HostGrants(new ActionRegistry(new ActionDefinition("media.mute", "Mute the sound.", () => new("Muted."))), dev);
        asks = new GrantAsks(grants, dev.Types, () => locked, clock, log);
        grants.Changed += () => changes++;
    }

    private bool Allowed(string id) => grants.List().Single(grant => grant.Id == id).Allowed;

    /// <summary>Asks, and the person at the PC says no.</summary>
    private void Refused(string what)
    {
        Assert.Equal("waiting", asks.Ask(what));
        asks.Answer(asks.Current!, allow: false);
    }

    [Fact]
    public void TheTabletOnlyAsksAndThePcAllows()
    {
        // A request type stands for the grant that it needs.
        Assert.Equal("waiting", asks.Ask("first_run"));
        var question = asks.Current!;
        Assert.Equal(("first.run", "Use first.run."), (question.Id, question.Description));
        for (int i = 0; i < 20; i++)
        {
            clock.Pass(1);
            Assert.Equal("waiting", asks.Ask("first.run"));
        }
        Assert.Same(question, asks.Current);
        Assert.Equal("busy", asks.Ask("second.run"));
        Assert.False(Allowed("first.run"));
        Assert.Equal(0, changes);

        asks.Answer(question, allow: true);

        Assert.True(Allowed("first.run"));
        // Saved like every other grant, because the program hears of the change.
        Assert.Equal(1, changes);
        Assert.Null(asks.Current);
        Assert.Equal("allowed", asks.Ask("first_run"));
        Assert.Equal(1, log.Count("Tablet asks for first.run."));
        Assert.Equal(1, log.Count("The PC allowed first.run."));
    }

    [Theory]
    [InlineData("nothing.here")]
    [InlineData("nothing")]
    // A request that needs no grant.
    [InlineData("grant_ask")]
    public void ThereIsNothingToAskForAnUnknownName(string what)
    {
        Assert.Equal("unknown", asks.Ask(what));
        Assert.Null(asks.Current);
    }

    [Fact]
    public void NothingCanBeAskedWhileTheScreenIsLocked()
    {
        locked = true;
        Assert.Equal("unavailable", asks.Ask("first.run"));
        Assert.Null(asks.Current);
        grants.SetAllowed("first.run", true);
        Assert.Equal("allowed", asks.Ask("first.run"));
    }

    [Fact]
    public void ANoHoldsTheSamePermissionForAMinute()
    {
        Refused("first.run");
        Assert.False(Allowed("first.run"));
        Assert.Equal("declined", asks.Ask("first.run"));
        clock.Pass(59.9);
        Assert.Equal("declined", asks.Ask("first_run"));
        Assert.Null(asks.Current);
        clock.Pass(.1);
        Assert.Equal("waiting", asks.Ask("first.run"));
        Assert.Equal(1, log.Count("The PC refused first.run."));
    }

    [Fact]
    public void ThreeNoInARowStopTheQuestionsUntilTheHostStartsAgain()
    {
        foreach (string id in new[] { "first.run", "second.run", "third.run" }) Refused(id);
        Assert.Equal("unavailable", asks.Ask("media.mute"));
        clock.Pass(3600);
        Assert.Equal("unavailable", asks.Ask("first.run"));
        // Asking for what is allowed anyway must not start the count again.
        grants.SetAllowed("second.run", true);
        Assert.Equal("allowed", asks.Ask("second.run"));
        Assert.Equal("unavailable", asks.Ask("first.run"));
        Assert.Null(asks.Current);
        Assert.Equal(1, log.Count("can't ask again until ShieldBreaker starts again"));
    }

    [Fact]
    public void AYesStartsTheCountAgain()
    {
        Refused("first.run");
        Refused("second.run");
        Assert.Equal("waiting", asks.Ask("third.run"));
        asks.Answer(asks.Current!, allow: true);
        Refused("media.mute");
        clock.Pass(60);
        Refused("first.run");
        Assert.Equal("waiting", asks.Ask("second.run"));
    }

    [Fact]
    public void AQuestionEndsWhenTheTabletStopsAsking()
    {
        asks.Ask("first.run");
        clock.Pass(4.999);
        Assert.NotNull(asks.Current);
        clock.Pass(.001);
        Assert.Null(asks.Current);
        // Nobody said no.
        Assert.Equal("waiting", asks.Ask("first.run"));
        Assert.Equal(1, log.Count("The question for first.run ended without an answer."));
    }

    [Fact]
    public void AQuestionEndsAfterAMinuteAndDoesNotOpenAgainByItself()
    {
        Assert.Equal("waiting", asks.Ask("first.run"));
        for (int second = 1; second < 60; second++)
        {
            clock.Pass(1);
            Assert.Equal("waiting", asks.Ask("first.run"));
        }
        clock.Pass(1);
        Assert.Null(asks.Current);
        // The tablet still asks each second.
        for (int second = 0; second < 90; second++)
        {
            Assert.Equal("declined", asks.Ask("first.run"));
            clock.Pass(1);
        }
        Assert.Null(asks.Current);
        clock.Pass(5);
        Assert.Equal("waiting", asks.Ask("first.run"));
    }

    [Fact]
    public void ALateAnswerChangesNothing()
    {
        asks.Ask("first.run");
        var old = asks.Current!;
        clock.Pass(6);
        asks.Answer(old, allow: true);
        Assert.False(Allowed("first.run"));

        asks.Ask("first.run");
        var next = asks.Current!;
        Assert.NotSame(old, next);
        asks.Answer(old, allow: true);
        asks.Answer(old, allow: false);
        Assert.False(Allowed("first.run"));
        Assert.Same(next, asks.Current);
        Assert.Equal(0, changes);
    }

    [Fact]
    public void BlockingEverythingIsANoToTheOpenQuestion()
    {
        asks.Ask("first.run");
        var question = asks.Current!;
        grants.BlockAll();
        Assert.Null(asks.Current);
        asks.Answer(question, allow: true);
        Assert.False(Allowed("first.run"));
        Assert.Equal("declined", asks.Ask("first.run"));
    }

    [Fact]
    public void ALostConnectionEndsTheQuestion()
    {
        asks.Ask("first.run");
        var question = asks.Current!;
        asks.End();
        Assert.Null(asks.Current);
        asks.Answer(question, allow: true);
        Assert.False(Allowed("first.run"));
        Assert.Equal("waiting", asks.Ask("first.run"));
    }

    [Fact]
    public void AllowingItInAnotherWayEndsTheQuestion()
    {
        asks.Ask("first.run");
        grants.SetAllowed("first.run", true);
        Assert.Null(asks.Current);
        Assert.Equal("allowed", asks.Ask("first.run"));
        Assert.Equal(1, log.Count("The PC allowed first.run."));
    }

    [Theory]
    [InlineData("first_run", "dev.allow first.run")]
    [InlineData("media.mute", "action.allow media.mute")]
    public void TheConsoleSaysWhichCommandAllows(string what, string command)
    {
        Assert.Equal("waiting", asks.Ask(what));
        Assert.Equal(1, log.Count("To allow it, type: " + command));
        asks.End();
        asks.HasWindow = true;
        asks.Ask(what);
        Assert.Equal(1, log.Count("To allow it, type:"));
    }

    private string? Send(string fields)
    {
        using var document = JsonDocument.Parse($"{{\"version\":1,\"type\":\"grant_ask\",\"requestId\":\"x\"{fields}}}");
        int count = document.RootElement.EnumerateObject().Count();
        var reply = dev.Respond("grant_ask", document.RootElement, count, Guid.Empty, new DevSession(null!, false));
        if (reply is null) return null;
        using var answer = JsonDocument.Parse(reply.Body);
        Assert.False(answer.RootElement.TryGetProperty("data", out _));
        return answer.RootElement.GetProperty("status").GetString();
    }

    [Theory]
    [InlineData("")]
    [InlineData(",\"for\":1")]
    [InlineData(",\"for\":null")]
    [InlineData(",\"for\":\"\"")]
    [InlineData(",\"for\":\"first.run extra\"")]
    [InlineData(",\"for\":\"first.run\\n\"")]
    [InlineData(",\"for\":\"First.run\"")]
    [InlineData(",\"for\":\"*\"")]
    [InlineData(",\"for\":\"abcdefghijklmnopqrstuvwxyzabcdefg\"")]
    // Nothing that a tablet sends is an answer.
    [InlineData(",\"for\":\"first.run\",\"allow\":true")]
    [InlineData(",\"allow\":true")]
    public void TheRequestTakesOneNameAndNothingElse(string fields)
    {
        Assert.Null(Send(fields));
        Assert.Null(asks.Current);
    }

    [Fact]
    public void TheReplyIsOnlyTheState()
    {
        Assert.Equal("waiting", Send(",\"for\":\"first_run\""));
        Assert.Equal("waiting", Send(",\"for\":\"first.run\""));
        Assert.False(Allowed("first.run"));
    }

    // A request holds the lock of the developer requests and an answer takes it, so this would hang on a wrong order.
    [Fact]
    public async Task RequestsAndAnswersAtTheSameTimeNeverWaitForEachOther()
    {
        string[] ids = ["first.run", "second.run", "third.run"];
        var tablet = Task.Run(() =>
        {
            for (int i = 0; i < 3000; i++) Assert.NotNull(Send($",\"for\":\"{ids[i % 3]}\""));
        });
        var window = Task.Run(() =>
        {
            for (int i = 0; !tablet.IsCompleted; i++)
            {
                if (asks.Current is { } question) asks.Answer(question, allow: true);
                if (i % 3 == 0) foreach (string id in ids) grants.SetAllowed(id, false);
            }
        });
        await Task.WhenAll(tablet, window).WaitAsync(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public void WhileAQuestionIsOpenTheTabletTouchesNothingOnThePc()
    {
        int sent = 0;
        using var input = new RemoteInput(new(inputs =>
        {
            sent += inputs.Length;
            return (uint)inputs.Length;
        }, _ => false, () => false, () => false, () => false), TimeProvider.System, () => asks.Current is not null);
        Assert.Equal("done", input.Point("move", 5, 5));
        asks.Ask("first.run");
        int before = sent;

        foreach (var (action, x, y) in new[] { ("move", 5, 5), ("scroll", 0, 120), ("click", 0, 0), ("rightclick", 0, 0), ("down", 0, 0) })
            Assert.Equal("protected", input.Point(action, x, y));
        Assert.Equal("protected", input.Type("y"));
        foreach (string key in new[] { "enter", "tab", "esc", "switch", "start" })
            Assert.Equal("protected", input.Press(key));
        // The probe of the screen sends nothing, and letting go stays possible.
        Assert.Equal("done", input.Point("move", 0, 0));
        Assert.Equal("done", input.Point("up", 0, 0));
        Assert.Equal(before, sent);

        asks.Answer(asks.Current!, allow: false);
        Assert.Equal("done", input.Point("click", 0, 0));
    }

    // The question window belongs to the program, so it is its own window for the checks of the mouse and keyboard.
    [Fact]
    public void AWindowOfThisProcessCountsAsItsOwn()
    {
        // A hidden window of this process, of a class that Windows always has.
        IntPtr window = CreateWindowEx(0, "STATIC", "", 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        Assert.NotEqual(IntPtr.Zero, window);
        try
        {
            Assert.True(InputDevice.IsOwn(window));
            // The desktop belongs to another process.
            Assert.False(InputDevice.IsOwn(GetDesktopWindow()));
            Assert.False(InputDevice.IsOwn(IntPtr.Zero));

            int sent = 0;
            using var input = new RemoteInput(new(inputs => (uint)(sent += inputs.Length), _ => false,
                () => InputDevice.IsOwn(window), () => InputDevice.IsOwn(window), () => false), TimeProvider.System);
            Assert.Equal("protected", input.Point("click", 0, 0));
            Assert.Equal("protected", input.Type("y"));
            Assert.Equal("protected", input.Press("enter"));
            Assert.Equal(0, sent);
        }
        finally
        {
            DestroyWindow(window);
        }
    }

    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern IntPtr CreateWindowEx(int extended, string type, string name, int style, int x, int y,
        int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool DestroyWindow(IntPtr window);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr GetDesktopWindow();
}
