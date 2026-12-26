namespace AndreGoepel.Workflows.Producer;

internal static class GitHubPaths
{
    internal const string ActionsPolicy = "/actions/permissions";
    internal const string MainBranch = "/branches/main";

    internal static string Workflow(WorkflowIdentity workflow) =>
        $"/actions/workflows/{workflow.Id}";

    internal static string WorkflowFile(string path) => "/actions/workflows/" + path.Split('/')[^1];

    internal static string RunsInState(string state) => $"/actions/runs?status={state}&per_page=1";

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

    internal static string Artifact(long artifactId) => $"/actions/artifacts/{artifactId}";
}
