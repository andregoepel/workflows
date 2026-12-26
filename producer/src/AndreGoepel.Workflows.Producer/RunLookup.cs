namespace AndreGoepel.Workflows.Producer;

/// <summary>Finds the newest same-commit run of a workflow from complete and unambiguous GitHub listings.</summary>
internal sealed class RunLookup(BuildConfiguration configuration)
{
    private const int LongestListing = 100;

    internal async Task RequireRepositoryAsync(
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
    }

    /// <summary>Returns the newest completed build and never falls back to an older success.</summary>
    internal async Task<RunTicket> RequireSuccessfulBuildAsync(
        IGitHubReader github,
        CancellationToken cancellationToken
    )
    {
        await RequireRepositoryAsync(github, cancellationToken);
        var newest = await SelectNewestAsync(github, configuration.Build, cancellationToken)
            ?? throw new ProducerRefusal("No same-commit build exists");
        return newest.RequireSuccess().Ticket;
    }

    internal async Task<WorkflowRun?> SelectNewestAsync(
        IGitHubReader github,
        WorkflowIdentity workflow,
        CancellationToken cancellationToken
    )
    {
        await RequireActiveAsync(github, workflow, cancellationToken);
        var listed = await ListNewestAsync(github, workflow, cancellationToken);
        if (listed is null)
            return null;
        var selected = await ReadAsync(github, listed.Ticket.RunId, workflow, cancellationToken);
        ProducerRefusal.Unless(selected.Ticket == listed.Ticket, "Run changed during lookup");
        return selected;
    }

    internal static async Task RequireActiveAsync(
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

    internal async Task<WorkflowRun> ReadAsync(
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

    internal async Task<WorkflowRun?> ListNewestAsync(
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
