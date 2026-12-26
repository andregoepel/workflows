using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;

namespace AndreGoepel.Workflows.Producer.Tests;

public sealed class ReuseEvidenceTests
{
    [Fact]
    public async Task Require_PythonManifestOfThisDigest_IsAccepted()
    {
        // Arrange
        var github = new FakeGitHub();
        github.RetainManifest(TestData.Fixture("python-manifest.json"));

        // Act
        var error = await Record.ExceptionAsync(() => RequireAsync(github));

        // Assert
        Assert.Null(error);
    }

    [Fact]
    public async Task Require_AnotherRegistryDigest_Refuses()
    {
        // Arrange
        var github = new FakeGitHub();
        github.RetainManifest();

        // Act / Assert
        await RefusesAsync("Existing manifest does not prove this image", () =>
            RequireAsync(github, digest: TestData.OtherDigest)
        );
    }

    [Fact]
    public async Task Require_ManifestOfLaterSuccessfulAttempt_IsAccepted()
    {
        // Arrange
        var github = new FakeGitHub();
        var rerun = TestData.Origin with { Attempt = 2 };
        github.RetainManifest(
            DeploymentManifest.Write(
                TestData.Configuration,
                rerun,
                new Dictionary<string, RunAttempt> { ["ci"] = new(5001, 1) },
                TestData.Digest
            )
        );
        var original = github.Attempts[5000];
        var reader = new AttemptReader(
            github,
            new() { [1] = original, [2] = FakeGitHub.Run(TestData.Configuration.Build, rerun) }
        );

        // Act
        var error = await Record.ExceptionAsync(() => RequireAsync(reader));

        // Assert
        Assert.Null(error);
    }

    [Theory]
    [InlineData(5002, 2)]
    [InlineData(5000, 1)]
    public async Task Require_ManifestOfOtherRunOrEarlierAttempt_Refuses(long run, long attempt)
    {
        // Arrange
        var github = new FakeGitHub();
        var origin = TestData.Origin with { Attempt = 2 };
        var recorded = new RunTicket(run, attempt, TestData.Origin.Number);
        github.Attempts[run] = FakeGitHub.Run(TestData.Configuration.Build, recorded);
        github.RetainManifest(
            DeploymentManifest.Write(
                TestData.Configuration,
                recorded,
                new Dictionary<string, RunAttempt> { ["ci"] = new(5001, 1) },
                TestData.Digest
            )
        );
        var reader = new AttemptReader(
            github,
            new()
            {
                [1] = FakeGitHub.Run(TestData.Configuration.Build, TestData.Origin),
                [2] = FakeGitHub.Run(TestData.Configuration.Build, origin),
            }
        );

        // Act / Assert
        await RefusesAsync("Manifest build differs from original image build", () =>
            RequireAsync(reader, origin: origin)
        );
    }

    public static TheoryData<string, string> UnusableArtifacts =>
        new()
        {
            { "missing", "Reuse requires one retained producer manifest" },
            { "renamed", "Reuse requires one retained producer manifest" },
            { "duplicate", "Reuse requires one retained producer manifest" },
            { "checksum", "Artifact checksum mismatch" },
            { "expired", "Artifact expired or oversized" },
            { "oversized", "Artifact expired or oversized" },
            { "past", "Artifact outside validity period" },
            { "future", "Artifact outside validity period" },
            { "fork", "Artifact provenance mismatch" },
            { "other run", "Artifact provenance mismatch" },
            { "other commit", "Artifact provenance mismatch" },
            { "failed build", "Run did not succeed" },
            { "failed gate", "Run did not succeed" },
        };

    [Theory]
    [MemberData(nameof(UnusableArtifacts))]
    public async Task Require_UnusableArtifact_Refuses(string change, string refusal)
    {
        // Arrange
        var github = new FakeGitHub();
        github.RetainManifest();
        var artifact = github.Artifacts[0];
        switch (change)
        {
            case "missing":
                github.Artifacts.Clear();
                break;
            case "renamed":
                artifact["name"] = "deployment-manifest";
                break;
            case "duplicate":
                github.Artifacts.Add(artifact);
                break;
            case "checksum":
                artifact["digest"] = TestData.Digest;
                break;
            case "expired":
                artifact["expired"] = true;
                break;
            case "oversized":
                artifact["size_in_bytes"] = GitHubApi.ArchiveLimit + 1;
                break;
            case "past":
                artifact["expires_at"] = "2026-12-26T00:00:00Z";
                break;
            case "future":
                artifact["created_at"] = "2026-12-26T00:00:01Z";
                break;
            case "fork":
                artifact["workflow_run"]!["head_repository_id"] = 1002;
                break;
            case "other run":
                artifact["workflow_run"]!["id"] = 5002;
                break;
            case "other commit":
                artifact["workflow_run"]!["head_sha"] = new string('c', 40);
                break;
            case "failed build":
                github.Attempts[5000]["conclusion"] = "failure";
                break;
            default:
                github.Attempts[5001]["conclusion"] = "failure";
                break;
        }

        // Act / Assert
        await RefusesAsync(refusal, () => RequireAsync(github));
    }

    public static TheoryData<string> UnsafeArchives =>
        [
            "traversal",
            "extra",
            "empty",
            "no entry",
            "oversized",
            "not a zip",
            "directory",
            "link",
            "encrypted",
        ];

    [Theory]
    [MemberData(nameof(UnsafeArchives))]
    public async Task Require_UnsafeArchive_Refuses(string variant)
    {
        // Arrange
        var github = new FakeGitHub();
        const string name = DeploymentManifest.FileName;
        var manifest = github.OriginalManifest();
        switch (variant)
        {
            case "traversal":
                github.RetainArchive(("../" + name, manifest));
                break;
            case "extra":
                github.RetainArchive((name, manifest), ("extra", [1]));
                break;
            case "empty":
                github.RetainArchive((name, []));
                break;
            case "no entry":
                github.RetainArchive();
                break;
            case "oversized":
                github.RetainArchive((name, new byte[StrictJson.DocumentLimit + 1]));
                break;
            case "not a zip":
                github.RetainBytes("not a zip"u8.ToArray());
                break;
            case "directory":
                github.RetainBytes(Archive(manifest, attributes: 0x10));
                break;
            case "link":
                github.RetainBytes(Archive(manifest, attributes: 0xa1ff << 16));
                break;
            default:
                github.RetainBytes(Archive(manifest, attributes: 0, encrypted: true));
                break;
        }

        // Act
        var refusal = await Assert.ThrowsAsync<ProducerRefusal>(() => RequireAsync(github));

        // Assert
        Assert.Contains(
            refusal.Message,
            new[] { "Unsafe manifest archive", "Unexpected artifact entries" }
        );
    }

    public static TheoryData<string> ChangedManifests =>
        ["compact", "extra field", "schema text", "gate workflow", "gate added", "gate removed"];

    [Theory]
    [MemberData(nameof(ChangedManifests))]
    public async Task Require_ChangedManifest_Refuses(string change)
    {
        // Arrange
        var github = new FakeGitHub();
        var manifest = (JsonObject)JsonNode.Parse(github.OriginalManifest())!;
        switch (change)
        {
            case "extra field":
                manifest["approved"] = true;
                break;
            case "schema text":
                manifest["schema"] = "2";
                break;
            case "gate workflow":
                manifest["gates"]!["ci"]!["workflow"]!["id"] = 3009;
                break;
            case "gate added":
                manifest["gates"]!["e2e"] = manifest["gates"]!["ci"]!.DeepClone();
                break;
            case "gate removed":
                manifest["gates"] = new JsonObject();
                break;
        }
        var text = change == "compact" ? manifest.ToJsonString() : Indented(manifest);
        github.RetainManifest(Encoding.UTF8.GetBytes(text));

        // Act / Assert
        await Assert.ThrowsAsync<ProducerRefusal>(() => RequireAsync(github));
    }

    [Fact]
    public async Task Require_ReserializedOriginalManifest_StaysAcceptedAsControl()
    {
        // Arrange
        var github = new FakeGitHub();
        var manifest = (JsonObject)JsonNode.Parse(github.OriginalManifest())!;
        github.RetainManifest(Encoding.UTF8.GetBytes(Indented(manifest)));

        // Act
        var error = await Record.ExceptionAsync(() => RequireAsync(github));

        // Assert
        Assert.Null(error);
    }

    private static string Indented(JsonObject manifest) =>
        manifest.ToJsonString(new() { WriteIndented = true, NewLine = "\n" }) + "\n";

    private static byte[] Archive(byte[] content, int attributes, bool encrypted = false)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = zip.CreateEntry(DeploymentManifest.FileName);
            entry.ExternalAttributes = attributes;
            using var stream = entry.Open();
            stream.Write(content);
        }
        var raw = buffer.ToArray();
        if (encrypted)
        {
            raw[6] |= 1;
            raw[raw.AsSpan().LastIndexOf("PK\u0001\u0002"u8) + 8] |= 1;
        }
        return raw;
    }

    private static Task RequireAsync(
        IGitHubApi github,
        string? digest = null,
        RunTicket? origin = null
    ) =>
        new ReuseEvidence(github, TestData.Configuration, new SimulatedTime()).RequireAsync(
            digest ?? TestData.Digest,
            origin ?? TestData.Origin,
            TestContext.Current.CancellationToken
        );

    private static async Task RefusesAsync(string message, Func<Task> action) =>
        Assert.Equal(message, (await Assert.ThrowsAsync<ProducerRefusal>(action)).Message);

    private sealed class AttemptReader(FakeGitHub github, Dictionary<long, JsonObject> attempts)
        : IGitHubApi
    {
        public int Remaining => github.Remaining;

        public Task<byte[]> DownloadArtifactAsync(long id, CancellationToken cancellationToken) =>
            github.DownloadArtifactAsync(id, cancellationToken);

        public Task<System.Text.Json.JsonElement> ReadAsync(
            string path,
            CancellationToken cancellationToken
        )
        {
            const string prefix = "/actions/runs/5000/attempts/";
            if (path.StartsWith(prefix, StringComparison.Ordinal))
                github.Attempts[5000] = attempts[path[^1] - '0'];
            return github.ReadAsync(path, cancellationToken);
        }
    }
}
