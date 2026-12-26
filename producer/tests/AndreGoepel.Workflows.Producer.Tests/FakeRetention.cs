using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AndreGoepel.Workflows.Producer.Tests;

/// <summary>Serves the diagnostic repository over the real HTTP adapter; tests change single fields to create drift.</summary>
internal sealed class FakeRetention : HttpMessageHandler
{
    private const string Api = "https://api.github.com/repos/andregoepel/workflows";

    internal JsonObject Repository { get; } =
        new()
        {
            ["full_name"] = RetentionSnapshot.Repository,
            ["default_branch"] = "main",
            ["id"] = 42,
        };
    internal JsonObject Policy { get; } = new() { ["enabled"] = true, ["allowed_actions"] = "all" };
    internal JsonObject Main { get; } =
        new() { ["commit"] = new JsonObject { ["sha"] = TestData.Commit } };
    internal JsonObject Workflow { get; } =
        new()
        {
            ["path"] = RetentionSnapshot.WorkflowPath,
            ["state"] = "active",
            ["id"] = 56,
        };
    internal JsonObject Run { get; } =
        new()
        {
            ["id"] = 123,
            ["run_attempt"] = 1,
            ["head_sha"] = TestData.Commit,
            ["event"] = "workflow_dispatch",
            ["path"] = RetentionSnapshot.WorkflowPath,
            ["status"] = "completed",
            ["conclusion"] = "success",
            ["repository"] = new JsonObject
            {
                ["id"] = 42,
                ["full_name"] = RetentionSnapshot.Repository,
            },
        };
    internal List<JsonObject> Artifacts { get; } = [CreateArtifact()];
    internal string? BusyState { get; set; }
    internal int? ListedTotal { get; set; }
    internal Action<string>? Served { get; set; }
    internal List<string> Requests { get; } = [];

    internal static JsonObject CreateArtifact() =>
        new()
        {
            ["id"] = 456,
            ["name"] = RetentionSnapshot.ArtifactName,
            ["size_in_bytes"] = 250,
            ["digest"] = TestData.Digest,
            ["expired"] = false,
            ["created_at"] = "2026-10-15T07:00:00Z",
            ["expires_at"] = "2027-01-13T07:00:00Z",
            ["workflow_run"] = new JsonObject
            {
                ["id"] = 123,
                ["head_sha"] = TestData.Commit,
                ["head_branch"] = "main",
                ["repository_id"] = 42,
                ["head_repository_id"] = 42,
            },
        };

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken
    )
    {
        var path = request.RequestUri!.AbsoluteUri[Api.Length..];
        Assert.Equal("Bearer secret-token", request.Headers.Authorization?.ToString());
        Requests.Add($"{request.Method} {path}");
        var body = JsonSerializer.SerializeToUtf8Bytes(Select(path));
        Served?.Invoke(path);
        return Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) }
        );
    }

    private JsonNode Select(string path) =>
        path switch
        {
            "" => Repository,
            "/actions/permissions" => Policy,
            "/branches/main" => Main,
            "/actions/workflows/artifact-retention-probe.yml" => Workflow,
            "/actions/runs/123" => Run,
            "/actions/runs/123/artifacts?per_page=100" => new JsonObject
            {
                ["total_count"] = ListedTotal ?? Artifacts.Count,
                ["artifacts"] = new JsonArray([.. Artifacts.Select(item => item.DeepClone())]),
            },
            "/actions/artifacts/456" => Artifacts[0],
            _ when path.StartsWith("/actions/runs?status=", StringComparison.Ordinal) =>
                new JsonObject
                {
                    ["total_count"] =
                        path == $"/actions/runs?status={BusyState}&per_page=1" ? 1 : 0,
                },
            _ => throw new InvalidOperationException(path),
        };
}
