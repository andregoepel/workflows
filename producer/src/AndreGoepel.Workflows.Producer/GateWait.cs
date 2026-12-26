namespace AndreGoepel.Workflows.Producer;

/// <summary>Waits for all mandatory gates and spreads the affordable polls over the remaining time.</summary>
internal sealed class GateWait(
    IGitHubApi github,
    BuildConfiguration configuration,
    RunHistory history,
    TimeProvider time
)
{
    internal static readonly TimeSpan Limit = TimeSpan.FromMinutes(20);
    private static readonly TimeSpan ShortestPause = TimeSpan.FromMinutes(1);

    internal async Task<IReadOnlyDictionary<string, RunTicket>> RunAsync(
        TimeSpan limit,
        CancellationToken cancellationToken
    )
    {
        var started = time.GetTimestamp();
        var pinned = new Dictionary<string, RunTicket>();
        var polling = new GatePolling(github, configuration);
        var final = false;
        while (true)
        {
            await history.RequireCurrentBuildAsync(polling, cancellationToken);
            if (await history.ObserveGatesAsync(polling, pinned, cancellationToken))
                return pinned;
            var left = limit - time.GetElapsedTime(started);
            ProducerRefusal.Unless(
                !final && left > TimeSpan.Zero,
                "Timed out waiting for mandatory gates"
            );
            var polls = polling.AffordablePolls;
            GatePolling.RequireBudget(polls > 0);
            var pause = TimeSpan.FromTicks(Math.Max(ShortestPause.Ticks, left.Ticks / polls));
            final = pause >= left;
            await Task.Delay(final ? left : pause, time, cancellationToken);
        }
    }
}
