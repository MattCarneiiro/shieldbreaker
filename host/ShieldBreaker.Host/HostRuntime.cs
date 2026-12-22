namespace ShieldBreaker.Host;

internal sealed class HostRuntime(TimeProvider clock)
{
    private readonly long startedAt = clock.GetTimestamp();

    public TimeSpan Uptime => clock.GetElapsedTime(startedAt);
}
