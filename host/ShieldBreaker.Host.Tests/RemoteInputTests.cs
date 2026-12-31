using System.Text;
using System.Text.Json;
using Input = ShieldBreaker.Host.KeyboardShortcuts.Input;

namespace ShieldBreaker.Host.Tests;

public sealed class RemoteInputTests
{
    /// <summary>A PC that writes down each input as a short word.</summary>
    private sealed class Pc : TimeProvider, ITimer
    {
        internal readonly List<string> Sent = [];
        internal readonly HashSet<ushort> Held = [];
        internal bool PointerOnUs, InFront, Locked;
        internal Queue<uint> Accepts { get; } = new();
        internal Action? Expire;
        internal TimeSpan Due;

        internal RemoteInput Input() => new(new(Send, Held.Contains, () => PointerOnUs, () => InFront, () => Locked), this);

        private uint Send(Input[] inputs)
        {
            uint count = Accepts.Count > 0 ? Accepts.Dequeue() : (uint)inputs.Length;
            Sent.AddRange(inputs.Take((int)count).Select(Word));
            return count;
        }

        private static string Word(Input input)
        {
            var (mouse, key) = (input.Data.Mouse, input.Data.Keyboard);
            if (input.Type == 0) return mouse.Flags switch
            {
                1 => $"move {mouse.X} {mouse.Y}", 2 => "left+", 4 => "left-", 8 => "right+", 0x10 => "right-",
                0x800 => $"wheel {(int)mouse.Data}", _ => "?"
            };
            string way = (key.Flags & 2) == 0 ? "+" : "-";
            return (key.Flags & 4) != 0 ? $"'{(char)key.ScanCode}'{way}" : $"{key.VirtualKey:X2}{((key.Flags & 1) != 0 ? "e" : "")}{way}";
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Due = dueTime;
            Expire = () => callback(state);
            return this;
        }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            Due = dueTime;
            Changes++;
            return true;
        }

        internal int Changes;
        public void Dispose() => Expire = null;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private readonly Pc pc = new();

    [Fact]
    public void MovesScrollsAndClicks()
    {
        using var input = pc.Input();
        foreach (var (action, x, y) in new[] { ("move", 14, -6), ("move", 0, 0), ("scroll", 0, -120), ("scroll", 0, 0), ("click", 0, 0), ("rightclick", 0, 0) })
            Assert.Equal("done", input.Point(action, x, y));

        Assert.Equal(["move 14 -6", "wheel -120", "left+", "left-", "right+", "right-"], pc.Sent);
    }

    [Fact]
    public void HoldsTheButtonUntilItIsLetGoAndNeverTwice()
    {
        using var input = pc.Input();
        Assert.Equal("done", input.Point("down", 0, 0));
        Assert.Equal("done", input.Point("down", 0, 0));
        Assert.Equal("done", input.Point("move", 3, 4));
        // It would end the drag.
        Assert.Equal("failed", input.Point("click", 0, 0));
        Assert.Equal("done", input.Point("up", 0, 0));
        Assert.Equal("done", input.Point("up", 0, 0));

        Assert.Equal(["left+", "move 3 4", "left-"], pc.Sent);
        Assert.False(input.Holding);
    }

    [Fact]
    public void LetsTheButtonGoWhenTheTabletIsSilentOrTheHostEnds()
    {
        var input = pc.Input();
        input.Point("down", 0, 0);
        Assert.Equal(RemoteInput.LongestHold, pc.Due);
        // The tablet repeats this while the finger stays.
        input.Point("move", 0, 0);
        Assert.Equal(1, pc.Changes);
        pc.Expire!();
        Assert.Equal(["left+", "left-"], pc.Sent);
        Assert.False(input.Holding);

        input.Point("down", 0, 0);
        input.Dispose();
        input.Dispose();
        Assert.Equal(["left+", "left-", "left+", "left-"], pc.Sent);
    }

    [Fact]
    public void NeverActsOnTheWindowsOfTheProgramItself()
    {
        using var input = pc.Input();
        pc.PointerOnUs = true;
        foreach (string action in new[] { "click", "rightclick", "down" }) Assert.Equal("protected", input.Point(action, 0, 0));
        Assert.Equal("protected", input.Point("scroll", 0, 120));
        Assert.Empty(pc.Sent);
        // The pointer may still leave the window.
        Assert.Equal("done", input.Point("move", 5, 5));

        pc.Sent.Clear();
        pc.InFront = true;
        Assert.Equal("protected", input.Type("a"));
        foreach (string key in RemoteInput.Keys.Keys.Except(["switch", "start"])) Assert.Equal("protected", input.Press(key));
        Assert.Empty(pc.Sent);
        // Windows takes these two, so the tablet can leave the window.
        Assert.Equal("done", input.Press("switch"));
        Assert.Equal("done", input.Press("start"));
    }

    [Fact]
    public void ALockedPcRefusesEverythingButLettingGo()
    {
        using var input = pc.Input();
        input.Point("down", 0, 0);
        pc.Locked = true;
        // The tablet asks with an empty step when its screen opens.
        foreach (string action in new[] { "move", "scroll", "click", "rightclick", "down" }) Assert.Equal("failed", input.Point(action, 0, 0));
        Assert.Equal("failed", input.Type("a"));
        Assert.Equal("failed", input.Press("enter"));
        Assert.Equal("done", input.Point("up", 0, 0));
        Assert.Equal(["left+", "left-"], pc.Sent);
    }

    [Fact]
    public void ADragThatEndsOverTheProgramStillLetsTheButtonGo()
    {
        using var input = pc.Input();
        input.Point("down", 0, 0);
        pc.PointerOnUs = true;
        Assert.Equal("done", input.Point("up", 0, 0));
        Assert.Equal(["left+", "left-"], pc.Sent);
    }

    [Fact]
    public void TypesEveryCharacterAsText()
    {
        using var input = pc.Input();
        Assert.Equal("done", input.Type("ã\n\t☕"));
        Assert.Equal(["'ã'+", "'ã'-", "0D+", "0D-", "09+", "09-", "'☕'+", "'☕'-"], pc.Sent);
    }

    [Fact]
    public void PressesKeysAndChordsInOrder()
    {
        using var input = pc.Input();
        foreach (string key in new[] { "enter", "left", "copy", "switch", "start" }) Assert.Equal("done", input.Press(key));
        Assert.Equal(["0D+", "0D-", "25e+", "25e-", "11+", "43+", "43-", "11-", "12+", "09+", "09-", "12-", "5Be+", "5Be-"], pc.Sent);
    }

    [Theory]
    [InlineData(0x10)]
    [InlineData(0x11)]
    [InlineData(0x12)]
    [InlineData(0x5B)]
    [InlineData(0x5C)]
    public void RefusesWhileThePersonAtThePcHoldsAModifier(ushort key)
    {
        using var input = pc.Input();
        pc.Held.Add(key);
        Assert.Equal("failed", input.Type("a"));
        Assert.Equal("failed", input.Press("copy"));
        Assert.Empty(pc.Sent);
    }

    [Fact]
    public void NeverLeavesAKeyDownAfterAPart()
    {
        using var input = pc.Input();
        pc.Accepts.Enqueue(2);
        Assert.Equal("failed", input.Press("copy"));
        Assert.Equal(["11+", "43+", "43-", "11-"], pc.Sent);

        pc.Sent.Clear();
        pc.Accepts.Enqueue(1);
        Assert.Equal("failed", input.Point("click", 0, 0));
        Assert.Equal(["left+", "left-"], pc.Sent);

        pc.Sent.Clear();
        pc.Accepts.Enqueue(3);
        Assert.Equal("failed", input.Type("ab"));
        Assert.Equal(["'a'+", "'a'-", "'b'+", "'b'-"], pc.Sent);

        pc.Sent.Clear();
        pc.Accepts.Enqueue(0);
        Assert.Equal("failed", input.Point("down", 0, 0));
        Assert.False(input.Holding);
        Assert.Empty(pc.Sent);
    }

    private static ProbeProtocol.Reply? Ask(DevRequests dev, string type, string arguments)
    {
        byte[] body = Encoding.UTF8.GetBytes($$"""{"version":1,"type":"{{type}}","requestId":"3d6a1f58-2b9c-4e07-a4d1-7c5e90b3f862"{{arguments}}}""");
        return new ProbeProtocol(null, dev: dev).Respond(body, authenticated: true, session: new HostSnapshot(false, 1),
            projects: new ProjectSelection(WorkspaceRegistry.Empty, _ => true));
    }

    private static string Status(ProbeProtocol.Reply? reply) =>
        JsonDocument.Parse(reply!.Body).RootElement.GetProperty("status").GetString()!;

    [Fact]
    public void EachHalfHasItsOwnPermissionAndTheLogNeverShowsTheText()
    {
        using var input = pc.Input();
        var dev = new DevRequests(new InputPointerHandler(input), new InputTextHandler(input), new InputKeyHandler(input));
        const string move = ",\"action\":\"move\",\"x\":\"1\",\"y\":\"2\"", text = ",\"text\":\"secret\"", key = ",\"key\":\"enter\"";
        Assert.Equal("blocked", Status(Ask(dev, "input_pointer", move)));
        Assert.Equal("blocked", Status(Ask(dev, "input_text", text)));
        dev.SetAllowed("input.mouse", true);
        Assert.Equal("", Ask(dev, "input_pointer", move)!.LogMessage);
        Assert.Equal("blocked", Status(Ask(dev, "input_key", key)));
        dev.SetAllowed("input.keyboard", true);
        Assert.Equal("Tablet typed 6 characters.", Ask(dev, "input_text", text)!.LogMessage);
        Assert.Equal("done", Status(Ask(dev, "input_key", key)));
        dev.SetAllowed("input.mouse", false);
        Assert.Equal("blocked", Status(Ask(dev, "input_pointer", move)));
    }

    [Theory]
    [InlineData("input_pointer", "")]
    [InlineData("input_pointer", ",\"action\":\"move\",\"x\":\"1\"")]
    [InlineData("input_pointer", ",\"action\":\"move\",\"x\":1,\"y\":2")]
    [InlineData("input_pointer", ",\"action\":\"move\",\"x\":\"4097\",\"y\":\"0\"")]
    [InlineData("input_pointer", ",\"action\":\"move\",\"x\":\"01\",\"y\":\"0\"")]
    [InlineData("input_pointer", ",\"action\":\"move\",\"x\":\"+1\",\"y\":\"0\"")]
    [InlineData("input_pointer", ",\"action\":\"move\",\"x\":\"-0\",\"y\":\"0\"")]
    [InlineData("input_pointer", ",\"action\":\"scroll\",\"x\":\"1\",\"y\":\"0\"")]
    [InlineData("input_pointer", ",\"action\":\"click\",\"x\":\"0\",\"y\":\"1\"")]
    [InlineData("input_pointer", ",\"action\":\"jump\",\"x\":\"0\",\"y\":\"0\"")]
    [InlineData("input_pointer", ",\"action\":\"click\",\"x\":\"0\",\"y\":\"0\",\"key\":\"a\"")]
    [InlineData("input_text", "")]
    [InlineData("input_text", ",\"text\":\"\"")]
    [InlineData("input_text", ",\"text\":\"a\\u001b\"")]
    [InlineData("input_text", ",\"text\":\"a\\r\"")]
    [InlineData("input_text", ",\"text\":\"\\ud83d\"")]
    [InlineData("input_text", ",\"text\":\"a\",\"key\":\"enter\"")]
    [InlineData("input_key", ",\"key\":\"F4\"")]
    [InlineData("input_key", ",\"key\":\"Enter\"")]
    [InlineData("input_key", ",\"key\":13")]
    public void ClosesTheConnectionOnAnythingOutsideTheContract(string type, string arguments)
    {
        using var input = pc.Input();
        var dev = new DevRequests(new InputPointerHandler(input), new InputTextHandler(input), new InputKeyHandler(input));
        dev.SetAllowed("input.mouse", true);
        dev.SetAllowed("input.keyboard", true);
        Assert.Null(Ask(dev, type, arguments));
        Assert.Empty(pc.Sent);
    }

    [Fact]
    public void TheLongestTextFitsAndOneMoreDoesNot()
    {
        using var input = pc.Input();
        var dev = new DevRequests(new InputTextHandler(input));
        dev.SetAllowed("input.keyboard", true);
        Assert.Equal("done", Status(Ask(dev, "input_text", $",\"text\":\"{new string('☕', InputTextHandler.Longest)}\"")));
        Assert.Null(Ask(dev, "input_text", $",\"text\":\"{new string('a', InputTextHandler.Longest + 1)}\""));
    }
}
