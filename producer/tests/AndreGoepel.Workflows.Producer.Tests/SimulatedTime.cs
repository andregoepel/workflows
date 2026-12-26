namespace AndreGoepel.Workflows.Producer.Tests;

/// <summary>Completes every delay at once and moves its clock forward by the requested time.</summary>
internal sealed class SimulatedTime : TimeProvider
{
    private TimeSpan _elapsed;

    internal TimeSpan Elapsed => _elapsed;

    internal event Action? Delayed;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => _elapsed.Ticks;

    public override DateTimeOffset GetUtcNow() =>
        new DateTimeOffset(2026, 12, 26, 0, 0, 0, TimeSpan.Zero) + _elapsed;

    internal void Advance(TimeSpan duration) => _elapsed += duration;

    public override ITimer CreateTimer(
        TimerCallback callback,
        object? state,
        TimeSpan dueTime,
        TimeSpan period
    )
    {
        if (dueTime != Timeout.InfiniteTimeSpan)
        {
            Advance(dueTime);
            Delayed?.Invoke();
            ThreadPool.QueueUserWorkItem(_ => callback(state));
        }
        return new CompletedTimer();
    }

    private sealed class CompletedTimer : ITimer
    {
        public bool Change(TimeSpan dueTime, TimeSpan period) => true;

        public void Dispose() { }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
