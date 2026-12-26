using System.Globalization;
using System.Text.Json;

namespace AndreGoepel.Workflows.Producer;

/// <summary>Observes the diagnostic workflow with GET requests only; it never starts, repeats or deletes a run.</summary>
internal sealed class RetentionProbe(IGitHubReader github, TimeProvider time)
{
    private static readonly string[] ActiveStates =
    [
        "queued",
        "in_progress",
        "waiting",
        "pending",
        "requested",
    ];

    internal async Task<byte[]> CheckReadinessAsync(
        string commit,
        CancellationToken cancellationToken
    )
    {
        RequireCommit(commit);
        var repository = await github.ReadAsync("", cancellationToken);
        ProducerRefusal.Unless(
            repository.Text("full_name") == RetentionSnapshot.Repository
                && repository.Text("default_branch") == "main",
            "Wrong diagnostic repository or default branch"
        );
        var policy = await github.ReadAsync(GitHubPaths.ActionsPolicy, cancellationToken);
        ProducerRefusal.Unless(
            policy.Flag("enabled") && policy.OptionalText("allowed_actions") == "all",
            "Diagnostic actions are not covered by the reviewed policy; do not relax repository permissions"
        );
        var branch = await github.ReadAsync(GitHubPaths.MainBranch, cancellationToken);
        ProducerRefusal.Unless(
            branch.Member("commit").Text("sha") == commit,
            "Reviewed diagnostic revision is not current main"
        );
        var workflow = await github.ReadAsync(
            GitHubPaths.WorkflowFile(RetentionSnapshot.WorkflowPath),
            cancellationToken
        );
        ProducerRefusal.Unless(
            workflow.Text("path") == RetentionSnapshot.WorkflowPath
                && workflow.Text("state") == "active",
            "Diagnostic workflow is unavailable"
        );
        await RequireIdleAsync(cancellationToken);
        return CanonicalJson.Write(json =>
        {
            json.WriteString("allowed_actions", "all");
            json.WriteBoolean("dispatch_performed", false);
            json.WriteString("observed_at", Now());
            json.WriteString("repository", RetentionSnapshot.Repository);
            json.WriteNumber("repository_id", repository.Number("id"));
            json.WriteString("sha", commit);
            json.WriteNumber("workflow_id", workflow.Number("id"));
        });
    }

    internal async Task<RetentionSnapshot> ObserveAsync(
        RunAttempt expected,
        string commit,
        CancellationToken cancellationToken
    )
    {
        RequireCommit(commit);
        var before = DiagnosticRun.Read(await ReadRunAsync(expected, cancellationToken));
        var artifacts = await ReadArtifactsAsync(expected, cancellationToken);
        var current = await ReadRunAsync(expected, cancellationToken);
        var after = DiagnosticRun.Read(current);
        ProducerRefusal.Unless(before == after, "Run changed during observation");
        ProducerRefusal.Unless(
            after.Id == expected.RunId
                && after.Attempt == expected.Attempt
                && after.Commit == commit,
            "Run identity drift"
        );
        var repository = current.Member("repository");
        ProducerRefusal.Unless(
            repository.Text("full_name") == RetentionSnapshot.Repository,
            "Wrong repository"
        );
        return new(Now(), repository.Number("id"), after, artifacts);
    }

    private async Task RequireIdleAsync(CancellationToken cancellationToken)
    {
        foreach (var state in ActiveStates)
        {
            var runs = await github.ReadAsync(GitHubPaths.RunsInState(state), cancellationToken);
            ProducerRefusal.Unless(
                runs.Count("total_count") == 0,
                "Wait for other workflow runs before diagnosis"
            );
        }
    }

    private Task<JsonElement> ReadRunAsync(
        RunAttempt expected,
        CancellationToken cancellationToken
    ) => github.ReadAsync(GitHubPaths.Run(expected.RunId), cancellationToken);

    private async Task<IReadOnlyList<DiagnosticArtifact>> ReadArtifactsAsync(
        RunAttempt expected,
        CancellationToken cancellationToken
    )
    {
        var listing = await github.ReadAsync(
            GitHubPaths.Artifacts(expected.RunId),
            cancellationToken
        );
        var items = listing.Items("artifacts");
        ProducerRefusal.Unless(
            items.Count <= 100 && listing.Count("total_count") == items.Count,
            "Incomplete artifact listing"
        );
        var artifacts = new List<DiagnosticArtifact>();
        foreach (var item in items)
        {
            var artifact = DiagnosticArtifact.Read(item);
            ProducerRefusal.Unless(
                artifact.Name == RetentionSnapshot.ArtifactName,
                "Unexpected artifact in diagnostic run"
            );
            var direct = await github.ReadAsync(
                GitHubPaths.Artifact(artifact.Id),
                cancellationToken
            );
            ProducerRefusal.Unless(
                JsonElement.DeepEquals(direct, item),
                "Artifact metadata changed during observation"
            );
            artifacts.Add(artifact);
        }
        return artifacts;
    }

    private string Now() =>
        time.GetUtcNow().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static void RequireCommit(string commit) =>
        ProducerRefusal.Unless(IdentityPatterns.Commit.IsMatch(commit), "Invalid source SHA");
}
