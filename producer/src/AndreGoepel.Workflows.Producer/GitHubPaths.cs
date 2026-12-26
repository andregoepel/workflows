namespace AndreGoepel.Workflows.Producer;

internal static class GitHubPaths
{
    internal static string Workflow(WorkflowIdentity workflow) =>
        $"/actions/workflows/{workflow.Id}";

    internal static string Runs(WorkflowIdentity workflow, string commit) =>
        $"/actions/workflows/{workflow.Id}/runs?branch=main&event=push&head_sha={commit}&per_page=100";

    internal static string Run(long runId) => $"/actions/runs/{runId}";

    internal static string Attempt(RunAttempt run) =>
        $"/actions/runs/{run.RunId}/attempts/{run.Attempt}";

    internal static string Artifacts(long runId) => $"/actions/runs/{runId}/artifacts?per_page=100";
}
