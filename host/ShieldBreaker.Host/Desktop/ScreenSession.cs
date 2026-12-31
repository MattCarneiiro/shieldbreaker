namespace ShieldBreaker.Host.Desktop;

/// <summary>What the editor shows. Available is false while the Host does not run.</summary>
internal sealed record ScreenState(bool Available, ScreenLayout Layout, bool CanUndo,
    IReadOnlyList<ScreenOption> Options, bool ProgramsReady,
    IReadOnlyDictionary<string, IReadOnlyList<string>> Blocked, string Problem)
{
    internal static ScreenState None { get; } =
        new(false, ScreenLayout.Empty, false, [], false, new Dictionary<string, IReadOnlyList<string>>(), "");
}

/// <summary>
/// The editor's side of the screen. It belongs to the window's thread: it calls the Host on another thread, one call
/// after the other, and posts the result back. A change shows at once, and what the Host then has replaces it.
/// </summary>
internal sealed class ScreenSession : IDisposable
{
    private readonly Action<Action> post;
    private IScreenDesk? desk;
    private Action? listener;
    private Task tail = Task.CompletedTask;
    // Counts the changes, so that an older answer never replaces a newer drawing.
    private int writes;
    private int refreshing;
    private bool disposed;

    /// <summary>The post runs an action later on the window's thread.</summary>
    internal ScreenSession(Action<Action> post) => this.post = post;

    internal ScreenState State { get; private set; } = ScreenState.None;

    internal event Action? Updated;

    /// <summary>Completes when the calls so far are done. Their results may still wait to be posted.</summary>
    internal Task Idle => tail;

    /// <summary>Takes the screen of the running Host, or null. Cheap when nothing changed.</summary>
    internal void Attach(IScreenDesk? next)
    {
        if (disposed || ReferenceEquals(next, desk)) return;
        Forget();
        desk = next;
        writes++;
        if (next is null)
        {
            State = ScreenState.None;
            Updated?.Invoke();
            return;
        }
        // Raised on any thread, so it only asks for a new look.
        listener = () =>
        {
            if (Interlocked.Exchange(ref refreshing, 1) == 0) post(Refresh);
        };
        next.Changed += listener;
        Refresh();
    }

    internal void Refresh()
    {
        Interlocked.Exchange(ref refreshing, 0);
        Call(_ => null);
    }

    /// <summary>Shows the change at once and saves it. A change that changes nothing is not saved.</summary>
    internal void Change(Func<ScreenLayout, ScreenLayout> edit)
    {
        if (desk is null || !State.Available) return;
        var next = edit(State.Layout);
        if (ReferenceEquals(next, State.Layout)) return;
        writes++;
        State = State with { Layout = next, Problem = "" };
        Updated?.Invoke();
        Call(to => to.Save(next, "the window"));
    }

    internal void Undo()
    {
        if (desk is null || !State.CanUndo) return;
        writes++;
        State = State with { Problem = "" };
        Call(to => to.Undo("the window") ? null : "There is nothing to undo.");
    }

    internal void Allow(string id)
    {
        if (desk is null) return;
        writes++;
        State = State with { Problem = "" };
        Call(to =>
        {
            to.Allow(id);
            return null;
        });
    }

    private void Call(Func<IScreenDesk, string?> action)
    {
        if (desk is not { } to || disposed) return;
        int seen = writes;
        tail = tail.ContinueWith(_ =>
        {
            string? problem;
            try
            {
                problem = action(to);
            }
            catch (Exception error)
            {
                // The message could hold a path, so only the type shows.
                problem = $"The screen could not be saved: {error.GetType().Name}.";
            }
            ScreenState? read = null;
            try
            {
                read = Read(to);
            }
            catch (Exception error)
            {
                problem ??= $"The screen could not be read: {error.GetType().Name}.";
            }
            post(() => Arrive(to, seen, read, problem));
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }

    private static ScreenState Read(IScreenDesk desk)
    {
        var layout = desk.Current;
        var options = desk.Options();
        var blocked = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var piece in layout.Pages.SelectMany(page => page.Pieces))
            if (!blocked.ContainsKey(piece.Id) && desk.Blocked(piece.Id) is { Count: > 0 } held) blocked[piece.Id] = held;
        return new(true, layout, desk.CanUndo, options.Options, options.ProgramsReady, blocked, "");
    }

    private void Arrive(IScreenDesk from, int seen, ScreenState? read, string? problem)
    {
        if (disposed || !ReferenceEquals(from, desk)) return;
        string say = problem ?? State.Problem;
        if (read is null) State = State with { Problem = say };
        // While a newer change is on its way, the drawing keeps it.
        else if (seen != writes) State = read with { Layout = State.Layout, Problem = say };
        else State = read with { Problem = say };
        Updated?.Invoke();
    }

    private void Forget()
    {
        if (desk is not null && listener is not null) desk.Changed -= listener;
        listener = null;
    }

    public void Dispose()
    {
        disposed = true;
        Forget();
    }
}
