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

    internal static string Release(long releaseId) => $"/releases/{releaseId}";

    internal static string Tag(string tag) => "/git/ref/tags/" + Uri.EscapeDataString(tag);

    internal static string Annotation(string identity) => "/git/tags/" + identity;

    // Only the first page lists changed files, which can exceed the response limit.
    internal static string CompareWithMain(string commit) =>
        $"/compare/{commit}...main?per_page=1&page=2";

    internal static string Artifacts(long runId) => $"/actions/runs/{runId}/artifacts?per_page=100";
}
