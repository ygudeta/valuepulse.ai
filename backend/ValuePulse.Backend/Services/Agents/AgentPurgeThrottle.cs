namespace ValuePulse.Backend.API.Services.Agents;

/// <summary>
/// Remembers when the 30-day retention purge last finished, so the schedule worker (which ticks every 10 seconds) runs it
/// once an hour. Registered as a singleton; a service built without it purges on every tick.
/// </summary>
public sealed class AgentPurgeThrottle
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);
    private readonly TimeProvider _clock;
    private long _lastTicks; // 0 = never purged since start

    public AgentPurgeThrottle(TimeProvider? clock = null) => _clock = clock ?? TimeProvider.System;

    /// <summary>True on the first call after start, and once the interval has passed since the last finished purge.</summary>
    public bool Due()
    {
        var last = Interlocked.Read(ref _lastTicks);
        return last == 0 || _clock.GetUtcNow().UtcTicks - last >= Interval.Ticks;
    }

    /// <summary>Call after a purge finished. Not called when it threw, so the next tick retries.</summary>
    public void Done() => Interlocked.Exchange(ref _lastTicks, _clock.GetUtcNow().UtcTicks);
}
