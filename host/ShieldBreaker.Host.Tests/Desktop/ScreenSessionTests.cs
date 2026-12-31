using ShieldBreaker.Host.Desktop;

namespace ShieldBreaker.Host.Tests.Desktop;

/// <summary>How the editor talks to the Host, with a screen that lives only in the test.</summary>
public sealed class ScreenSessionTests
{
    private sealed class Desk : IScreenDesk
    {
        private ScreenLayout? before;

        public ScreenLayout Current { get; private set; } = ScreenLayout.Empty;
        public bool CanUndo => before is not null;
        public event Action? Changed;
        internal string? Refuse;
        internal bool Throw;
        internal readonly ManualResetEventSlim Open = new(true);
        internal readonly List<string> Saved = [], Allowed = [];
        internal bool Listened => Changed is not null;

        public ScreenOptions Options() => new([new("tool:volume", "Volume", "Sound", ["media.level"])], true);

        public IReadOnlyList<string> Blocked(string pieceId) =>
            pieceId == "tool:volume" && !Allowed.Contains(pieceId) ? ["media.level"] : [];

        public string? Save(ScreenLayout next, string changedBy)
        {
            Assert.True(Open.Wait(TimeSpan.FromSeconds(10)));
            if (Throw) throw new IOException("A path that nobody should see.");
            if (Refuse is not null) return Refuse;
            (before, Current) = (Current, next);
            Saved.Add(changedBy);
            Changed?.Invoke();
            return null;
        }

        public bool Undo(string changedBy)
        {
            if (before is null) return false;
            (Current, before) = (before, null);
            return true;
        }

        public void Allow(string pieceId) => Allowed.Add(pieceId);

        internal void ChangeElsewhere(ScreenLayout next)
        {
            Current = next;
            Changed?.Invoke();
        }
    }

    private readonly Queue<Action> window = [];
    private readonly ScreenSession session;
    private readonly Desk desk = new();

    public ScreenSessionTests()
    {
        session = new ScreenSession(action =>
        {
            lock (window) window.Enqueue(action);
        });
    }

    /// <summary>Waits for the Host and then runs what was posted to the window.</summary>
    private async Task Settle()
    {
        while (true)
        {
            await session.Idle.WaitAsync(TimeSpan.FromSeconds(10));
            Action? next;
            lock (window)
                if (!window.TryDequeue(out next)) return;
            next();
        }
    }

    private static ScreenLayout Add(ScreenLayout layout) => ScreenEdits.Place(layout, 0, "tool:volume", 0);

    [Fact]
    public async Task AChangeShowsAtOnceAndIsSavedAwayFromTheWindow()
    {
        session.Change(Add);
        Assert.False(session.State.Available);
        session.Attach(desk);
        await Settle();
        Assert.True(session.State.Available);

        desk.Open.Reset();
        session.Change(Add);
        Assert.Single(session.State.Layout.Pages);
        Assert.Empty(desk.Saved);
        desk.Open.Set();
        await Settle();

        Assert.Equal(["the window"], desk.Saved);
        Assert.Same(desk.Current, session.State.Layout);
        Assert.True(session.State.CanUndo);
        Assert.Equal(["media.level"], session.State.Blocked["tool:volume"]);
        session.Allow("tool:volume");
        await Settle();
        Assert.Empty(session.State.Blocked);
    }

    [Fact]
    public async Task ARefusedChangeGivesBackTheScreenOfTheHostAndSaysWhy()
    {
        session.Attach(desk);
        await Settle();
        desk.Refuse = "A page is full.";
        session.Change(Add);
        await Settle();
        Assert.Empty(session.State.Layout.Pages);
        Assert.Equal("A page is full.", session.State.Problem);

        desk.Refuse = null;
        desk.Throw = true;
        session.Change(Add);
        await Settle();
        Assert.Empty(session.State.Layout.Pages);
        Assert.Equal("The screen could not be saved: IOException.", session.State.Problem);

        desk.Throw = false;
        session.Change(Add);
        await Settle();
        Assert.Equal("", session.State.Problem);
        Assert.Single(session.State.Layout.Pages);
    }

    [Fact]
    public async Task AChangeElsewhereShowsAndUndoBringsBack()
    {
        session.Attach(desk);
        await Settle();
        desk.ChangeElsewhere(Add(ScreenLayout.Empty));
        await Settle();
        Assert.Single(session.State.Layout.Pages);
        session.Change(layout => ScreenEdits.Remove(layout, 0, "tool:volume"));
        await Settle();
        session.Undo();
        await Settle();
        Assert.Single(session.State.Layout.Pages[0].Pieces);
    }

    [Fact]
    public async Task WithoutAHostThereIsNothingToChange()
    {
        session.Attach(desk);
        session.Attach(null);
        await Settle();
        Assert.False(session.State.Available);
        Assert.False(desk.Listened);
        session.Change(Add);
        Assert.Empty(desk.Saved);
    }
}
