namespace AndreGoepel.Workflows.Producer;

/// <summary>Checks the current build and the newest attempt of every gate against live GitHub state.</summary>
internal sealed class RunHistory(BuildConfiguration configuration, RunTicket build)
{
    private readonly RunLookup _runs = new(configuration);

    internal async Task RequireCurrentBuildAsync(
        IGitHubReader github,
        CancellationToken cancellationToken
    )
    {
        await _runs.RequireRepositoryAsync(github, cancellationToken);
        await RunLookup.RequireActiveAsync(github, configuration.Build, cancellationToken);
        var current = await _runs.ReadAsync(
            github,
            build.RunId,
            configuration.Build,
            cancellationToken
        );
        ProducerRefusal.Unless(
            current.Ticket == build
                && current.Status == "in_progress"
                && current.Conclusion is null,
            "Current build attempt changed or stopped"
        );
        var newest = await _runs.ListNewestAsync(github, configuration.Build, cancellationToken);
        ProducerRefusal.Unless(newest?.Ticket == build, "Newer build superseded this run");
    }

    /// <summary>Pins the first observed newest attempt and never falls back to an older success.</summary>
    internal async Task<bool> ObserveGatesAsync(
        IGitHubReader github,
        Dictionary<string, RunTicket> pinned,
        CancellationToken cancellationToken
    )
    {
        var ready = true;
        foreach (var gate in configuration.Gates)
        {
            var selected = await _runs.SelectNewestAsync(github, gate.Workflow, cancellationToken);
            if (selected is null)
            {
                ProducerRefusal.Unless(
                    !pinned.ContainsKey(gate.Name),
                    "Previously observed gate disappeared"
                );
                ready = false;
                continue;
            }
            ProducerRefusal.Unless(
                !pinned.TryGetValue(gate.Name, out var previous) || previous == selected.Ticket,
                "Gate run or attempt changed"
            );
            pinned[gate.Name] = selected.Ticket;
            ready &= IsSuccessful(selected);
        }
        return ready;
    }

    internal async Task RecheckAsync(
        IGitHubReader github,
        IReadOnlyDictionary<string, RunTicket> pinned,
        CancellationToken cancellationToken
    )
    {
        await RequireCurrentBuildAsync(github, cancellationToken);
        ProducerRefusal.Unless(
            pinned.Count == configuration.Gates.Count
                && configuration.Gates.All(gate => pinned.ContainsKey(gate.Name))
                && await ObserveGatesAsync(github, new(pinned), cancellationToken),
            "Mandatory gate no longer successful"
        );
    }

    private static bool IsSuccessful(WorkflowRun gate)
    {
        if (gate.IsCompleted)
        {
            gate.RequireSuccess();
            return true;
        }
        ProducerRefusal.Unless(
            (gate.Status is "queued" or "in_progress" or "waiting" or "pending" or "requested")
                && gate.Conclusion is null,
            "Unsupported gate state"
        );
        return false;
    }
}
