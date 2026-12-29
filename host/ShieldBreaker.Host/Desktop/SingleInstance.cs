using System.Runtime.Versioning;

namespace ShieldBreaker.Host.Desktop;

/// <summary>One program per Windows session. A second start asks the first one to show its window.</summary>
[SupportedOSPlatform("windows")]
internal sealed class SingleInstance : IDisposable
{
    private readonly EventWaitHandle show;
    private RegisteredWaitHandle? wait;

    private SingleInstance(EventWaitHandle show) => this.show = show;

    /// <summary>
    /// Returns null when the program already runs. It then asks that one for its window, unless this start wants none.
    /// </summary>
    internal static SingleInstance? Acquire(string name, bool askToShow, Action? beforeAsking = null)
    {
        EventWaitHandle handle;
        bool first;
        try
        {
            handle = new EventWaitHandle(false, EventResetMode.AutoReset, name, out first);
        }
        catch (UnauthorizedAccessException)
        {
            // The running program has rights that this one lacks.
            return null;
        }
        if (first) return new(handle);
        using (handle)
        {
            if (!askToShow) return null;
            beforeAsking?.Invoke();
            handle.Set();
        }
        return null;
    }

    /// <summary>Calls show on a pool thread for each later start, also for one that came before this call.</summary>
    internal void OnShow(Action action) => wait ??= ThreadPool.RegisterWaitForSingleObject(show,
        (_, _) => action(), null, Timeout.Infinite, executeOnlyOnce: false);

    public void Dispose()
    {
        wait?.Unregister(null);
        show.Dispose();
    }
}
