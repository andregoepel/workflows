using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace AndreGoepel.Workflows.Producer;

/// <summary>Accepts an existing image only with the retained manifest of a successful build of these exact bytes.</summary>
internal sealed class ReuseEvidence(
    IGitHubApi github,
    BuildConfiguration configuration,
    TimeProvider time
)
{
    internal const string ArtifactName = "deployment-manifest-v2";

    internal async Task<RetainedManifest> RequireAsync(
        string digest,
        RunTicket origin,
        CancellationToken cancellationToken
    )
    {
        var original = await RequireSuccessfulAsync(
            origin.Selected,
            configuration.Build,
            cancellationToken
        );
        ProducerRefusal.Unless(original == origin, "Original image build identity changed");

        var artifact = await FindArtifactAsync(origin, cancellationToken);
        var archive = await github.DownloadArtifactAsync(artifact.Number("id"), cancellationToken);
        ProducerRefusal.Unless(
            archive.Length is > 0 and <= GitHubApi.ArchiveLimit
                && "sha256:" + Convert.ToHexStringLower(SHA256.HashData(archive))
                    == artifact.Text("digest"),
            "Artifact checksum mismatch"
        );
        var document = await ReadManifestAsync(archive, cancellationToken);
        await RequireManifestAsync(document, digest, origin, cancellationToken);
        return new(artifact.Number("id"), artifact.Text("digest"), document);
    }

    private async Task<JsonElement> FindArtifactAsync(
        RunTicket origin,
        CancellationToken cancellationToken
    )
    {
        var listing = await github.ReadAsync(
            GitHubPaths.Artifacts(origin.RunId),
            cancellationToken
        );
        var items = listing.Items("artifacts");
        var total = listing.Count("total_count");
        ProducerRefusal.Unless(total <= 100 && items.Count == total, "Incomplete artifact listing");
        var matches = items.Where(item => item.Text("name") == ArtifactName).ToArray();
        ProducerRefusal.Unless(
            matches.Length == 1,
            "Reuse requires one retained producer manifest"
        );
        RequireRetained(matches[0]);
        RequireOwner(matches[0].Member("workflow_run"), origin);
        return matches[0];
    }

    private void RequireRetained(JsonElement artifact)
    {
        ProducerRefusal.Unless(
            artifact.Number("size_in_bytes") <= GitHubApi.ArchiveLimit
                && artifact.Member("expired").ValueKind == JsonValueKind.False,
            "Artifact expired or oversized"
        );
        var now = time.GetUtcNow();
        ProducerRefusal.Unless(
            ReadTimestamp(artifact.Text("created_at")) <= now
                && now < ReadTimestamp(artifact.Text("expires_at")),
            "Artifact outside validity period"
        );
    }

    private void RequireOwner(JsonElement owner, RunTicket origin) =>
        ProducerRefusal.Unless(
            owner.Number("id") == origin.RunId
                && owner.Number("repository_id") == configuration.Repository.Id
                && owner.Number("head_repository_id") == configuration.Repository.Id
                && owner.Text("head_sha") == configuration.Commit
                && owner.Text("head_branch") == "main",
            "Artifact provenance mismatch"
        );

    private async Task RequireManifestAsync(
        byte[] content,
        string digest,
        RunTicket origin,
        CancellationToken cancellationToken
    )
    {
        var manifest = StrictJson.Parse(content);
        var recorded = manifest.Member("build");
        var build = new RunTicket(
            recorded.Number("run_id"),
            recorded.Number("attempt"),
            recorded.Number("number")
        );
        ProducerRefusal.Unless(
            build.RunId == origin.RunId && build.Attempt >= origin.Attempt,
            "Manifest build differs from original image build"
        );
        var gates = ReadGates(manifest.Member("gates"));
        ProducerRefusal.Unless(
            content
                .AsSpan()
                .SequenceEqual(DeploymentManifest.Write(configuration, build, gates, digest)),
            "Existing manifest does not prove this image"
        );
        foreach (var gate in configuration.Gates)
            await RequireSuccessfulAsync(gates[gate.Name], gate.Workflow, cancellationToken);
        var completed = await RequireSuccessfulAsync(
            build.Selected,
            configuration.Build,
            cancellationToken
        );
        ProducerRefusal.Unless(completed == build, "Manifest build attempt mismatch");
    }

    private Dictionary<string, RunAttempt> ReadGates(JsonElement recorded)
    {
        var gates = recorded
            .Properties()
            .ToDictionary(
                gate => gate.Name,
                gate => new RunAttempt(gate.Value.Number("run_id"), gate.Value.Number("attempt"))
            );
        ProducerRefusal.Unless(
            gates.Count == configuration.Gates.Count
                && configuration.Gates.All(gate => gates.ContainsKey(gate.Name)),
            "Manifest gate set changed"
        );
        return gates;
    }

    private async Task<RunTicket> RequireSuccessfulAsync(
        RunAttempt expected,
        WorkflowIdentity workflow,
        CancellationToken cancellationToken
    )
    {
        var run = WorkflowRun
            .Read(
                await github.ReadAsync(GitHubPaths.Attempt(expected), cancellationToken),
                configuration,
                workflow
            )
            .RequireSuccess();
        ProducerRefusal.Unless(run.Ticket.Selected == expected, "Historical attempt mismatch");
        return run.Ticket;
    }

    private static async Task<byte[]> ReadManifestAsync(
        byte[] archive,
        CancellationToken cancellationToken
    )
    {
        const string unsafeArchive = "Unsafe manifest archive";
        try
        {
            using var zip = new ZipArchive(new MemoryStream(archive, writable: false));
            ProducerRefusal.Unless(zip.Entries.Count == 1, "Unexpected artifact entries");
            var entry = zip.Entries[0];
            ProducerRefusal.Unless(
                entry.FullName == DeploymentManifest.FileName
                    && !entry.IsEncrypted
                    && IsRegularFile(entry.ExternalAttributes)
                    && entry.Length is > 0 and <= StrictJson.DocumentLimit,
                unsafeArchive
            );
            await using var stream = await entry.OpenAsync(cancellationToken);
            var content = await BoundedStream.ReadAsync(
                stream,
                StrictJson.DocumentLimit,
                unsafeArchive,
                cancellationToken
            );
            ProducerRefusal.Unless(content.Length == entry.Length, unsafeArchive);
            return content;
        }
        catch (InvalidDataException)
        {
            throw new ProducerRefusal(unsafeArchive);
        }
    }

    private static bool IsRegularFile(int attributes)
    {
        const int directory = 0x10;
        const int regularFile = 0x8000;
        return (attributes & directory) == 0 && ((attributes >>> 16) & 0xf000) is 0 or regularFile;
    }

    private static DateTimeOffset ReadTimestamp(string value)
    {
        ProducerRefusal.Unless(
            IdentityPatterns.Timestamp.IsMatch(value)
                && DateTimeOffset.TryParse(
                    value,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal,
                    out _
                ),
            "Invalid identity"
        );
        return DateTimeOffset.Parse(value, CultureInfo.InvariantCulture);
    }
}
