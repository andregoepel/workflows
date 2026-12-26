namespace AndreGoepel.Workflows.Producer;

/// <summary>Checks the current build and the newest attempt of every gate against live GitHub state.</summary>
internal sealed class RunHistory(BuildConfiguration configuration, RunTicket build)
{
    private const int LongestListing = 100;

    internal async Task RequireCurrentBuildAsync(
        IGitHubReader github,
        CancellationToken cancellationToken
    )
    {
        var repository = await github.ReadAsync("", cancellationToken);
        WorkflowRun.RequireRepository(repository, configuration.Repository);
        ProducerRefusal.Unless(
            repository.Text("default_branch") == "main",
            "Expected main default branch"
        );
        await RequireActiveAsync(github, configuration.Build, cancellationToken);
        var current = await ReadRunAsync(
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
        var newest = await NewestAsync(github, configuration.Build, cancellationToken);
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
            var selected = await SelectGateAsync(github, gate.Workflow, cancellationToken);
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

    private async Task<WorkflowRun?> SelectGateAsync(
        IGitHubReader github,
        WorkflowIdentity workflow,
        CancellationToken cancellationToken
    )
    {
        await RequireActiveAsync(github, workflow, cancellationToken);
        var listed = await NewestAsync(github, workflow, cancellationToken);
        if (listed is null)
            return null;
        var selected = await ReadRunAsync(github, listed.Ticket.RunId, workflow, cancellationToken);
        ProducerRefusal.Unless(selected.Ticket == listed.Ticket, "Gate run changed during lookup");
        return selected;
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

    private static async Task RequireActiveAsync(
        IGitHubReader github,
        WorkflowIdentity workflow,
        CancellationToken cancellationToken
    )
    {
        var value = await github.ReadAsync(GitHubPaths.Workflow(workflow), cancellationToken);
        ProducerRefusal.Unless(
            value.Number("id") == workflow.Id
                && value.Text("path") == workflow.Path
                && value.Text("state") == "active",
            "Workflow identity is not active"
        );
    }

    private async Task<WorkflowRun> ReadRunAsync(
        IGitHubReader github,
        long runId,
        WorkflowIdentity workflow,
        CancellationToken cancellationToken
    ) =>
        WorkflowRun.Read(
            await github.ReadAsync(GitHubPaths.Run(runId), cancellationToken),
            configuration,
            workflow
        );

    private async Task<WorkflowRun?> NewestAsync(
        IGitHubReader github,
        WorkflowIdentity workflow,
        CancellationToken cancellationToken
    )
    {
        var listing = await github.ReadAsync(
            GitHubPaths.Runs(workflow, configuration.Commit),
            cancellationToken
        );
        var items = listing.Items("workflow_runs");
        var total = listing.Count("total_count");
        ProducerRefusal.Unless(
            total <= LongestListing && items.Count == total,
            "Incomplete run history"
        );
        var runs = items.Select(item => WorkflowRun.Read(item, configuration, workflow)).ToArray();
        ProducerRefusal.Unless(
            runs.DistinctBy(run => run.Ticket.RunId).Count() == runs.Length
                && runs.DistinctBy(run => run.Ticket.Number).Count() == runs.Length,
            "Ambiguous run history"
        );
        return runs.MaxBy(run => run.Ticket.Number);
    }
}
