using System.Text.Json;
using System.Text.Json.Nodes;

namespace AndreGoepel.Workflows.Producer.Tests;

/// <summary>Adds a published release, its tag and the retained manifest of the completed build to the fake repository.</summary>
internal sealed class FakeRelease : IGitHubApi
{
    private const string OriginArtifacts = "/actions/runs/5000/artifacts";

    internal FakeRelease(string tag = "v1.2.3", string digest = "")
    {
        Digest = digest.Length > 0 ? digest : TestData.Digest;
        GitHub.Build["status"] = "completed";
        GitHub.Build["conclusion"] = "success";
        GitHub.Attempts[TestData.Build.RunId] = GitHub.Build;
        Release = new()
        {
            ["id"] = 7001,
            ["tag_name"] = tag,
            ["draft"] = false,
            ["prerelease"] = tag.Contains('-', StringComparison.Ordinal),
            ["published_at"] = "2026-10-10T00:00:00Z",
            ["target_commitish"] = "main",
        };
        Retain(TestData.Build, new(5001, 1), Digest);
    }

    internal string Digest { get; }
    internal FakeGitHub GitHub { get; } = new();
    internal JsonObject Release { get; }
    internal JsonObject Target { get; set; } = Object("commit", TestData.Commit);
    internal Dictionary<string, JsonObject> Annotations { get; } = [];
    internal JsonObject Comparison { get; } =
        new()
        {
            ["status"] = "ahead",
            ["base_commit"] = new JsonObject { ["sha"] = TestData.Commit },
            ["merge_base_commit"] = new JsonObject { ["sha"] = TestData.Commit },
        };

    /// <summary>Holds the artifact of an older build that originally produced a reused image.</summary>
    internal FakeGitHub? Origin { get; set; }

    internal PublishedRelease Published =>
        PublishedRelease.Read(JsonSerializer.SerializeToElement(Release));

    public int Remaining => GitHub.Remaining;

    public Task<JsonElement> ReadAsync(string path, CancellationToken cancellationToken) =>
        Task.FromResult(StrictJson.Parse(Respond(path), StrictJson.ResponseLimit));

    public Task<byte[]> DownloadArtifactAsync(
        long artifactId,
        CancellationToken cancellationToken
    ) =>
        artifactId == 6002
            ? Task.FromResult(Origin!.Archive)
            : GitHub.DownloadArtifactAsync(artifactId, cancellationToken);

    internal static JsonObject Object(string type, string identity) =>
        new() { ["type"] = type, ["sha"] = identity };

    internal void Retain(RunTicket build, RunAttempt gate, string digest)
    {
        GitHub.RetainManifest(
            DeploymentManifest.Write(
                TestData.Configuration,
                build,
                new Dictionary<string, RunAttempt> { ["ci"] = gate },
                digest
            )
        );
        GitHub.Artifacts[0]["workflow_run"]!["id"] = TestData.Build.RunId;
    }

    internal byte[] Respond(string path)
    {
        if (Origin is { } origin && path.StartsWith(OriginArtifacts, StringComparison.Ordinal))
            return origin.Respond(path);
        return Select(path) is { } value
            ? JsonSerializer.SerializeToUtf8Bytes(value)
            : GitHub.Respond(path);
    }

    private JsonObject? Select(string path)
    {
        const string annotation = "/git/tags/";
        if (path == "/releases/7001")
            return Release;
        if (
            path
            == "/git/ref/tags/"
                + ((string)Release["tag_name"]!).Replace("+", "%2B", StringComparison.Ordinal)
        )
            return new()
            {
                ["ref"] = "refs/tags/" + (string)Release["tag_name"]!,
                ["object"] = Target.DeepClone(),
            };
        if (path.StartsWith(annotation, StringComparison.Ordinal))
            return new()
            {
                ["sha"] = path[annotation.Length..],
                ["object"] = Annotations[path[annotation.Length..]].DeepClone(),
            };
        return path == $"/compare/{TestData.Commit}...main?per_page=1&page=2" ? Comparison : null;
    }
}
