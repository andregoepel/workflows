namespace AndreGoepel.Workflows.Producer;

/// <summary>One observation of the diagnostic run and its artifacts; it is never deployment evidence.</summary>
internal sealed record RetentionSnapshot(
    string ObservedAt,
    long RepositoryId,
    DiagnosticRun Run,
    IReadOnlyList<DiagnosticArtifact> Artifacts
)
{
    internal const string Repository = "andregoepel/workflows";
    internal const string WorkflowPath = ".github/workflows/artifact-retention-probe.yml";
    internal const string ArtifactName = "artifact-retention-probe";
    internal const int LargestArtifact = 64 * 1024;

    internal static RetentionSnapshot Read(byte[] document)
    {
        var value = StrictJson.Parse(document);
        ProducerRefusal.Unless(
            value.Number("schema") == 1 && value.Text("repository") == Repository,
            "Wrong snapshot contract"
        );
        return new(
            value.Text("observed_at"),
            value.Number("repository_id"),
            DiagnosticRun.Read(value.Member("run")),
            [.. value.Items("artifacts").Select(DiagnosticArtifact.Read)]
        );
    }

    internal byte[] Write() =>
        CanonicalJson.Write(json =>
        {
            json.WriteStartArray("artifacts");
            foreach (var artifact in Artifacts)
                artifact.Write(json);
            json.WriteEndArray();
            json.WriteString("observed_at", ObservedAt);
            json.WriteString("repository", Repository);
            json.WriteNumber("repository_id", RepositoryId);
            Run.Write(json);
            json.WriteNumber("schema", 1);
        });

    internal DiagnosticArtifact RequireRetained(bool completed)
    {
        ProducerRefusal.Unless(IdentityPatterns.Commit.IsMatch(Run.Commit), "Invalid source SHA");
        ProducerRefusal.Unless(
            Run.Event == "workflow_dispatch" && Run.Path == WorkflowPath,
            "Wrong diagnostic workflow"
        );
        ProducerRefusal.Unless(
            !completed || (Run.Status == "completed" && Run.Conclusion == "success"),
            "Run is not successful"
        );
        ProducerRefusal.Unless(Artifacts.Count == 1, "Expected one retained diagnostic artifact");
        var artifact = Artifacts[0];
        ProducerRefusal.Unless(
            artifact.Name == ArtifactName
                && !artifact.IsExpired
                && IdentityPatterns.ParseTimestamp(ObservedAt)
                    < IdentityPatterns.ParseTimestamp(artifact.ExpiresAt),
            "Missing or expired diagnostic artifact"
        );
        ProducerRefusal.Unless(
            artifact.Size is > 0 and <= LargestArtifact
                && artifact.Digest is { } digest
                && IdentityPatterns.Digest.IsMatch(digest),
            "Unexpected artifact size or digest"
        );
        ProducerRefusal.Unless(
            artifact.Owner.RunId == Run.Id
                && artifact.Owner.Commit == Run.Commit
                && artifact.Owner.RepositoryId == RepositoryId
                && artifact.Owner.HeadRepositoryId == RepositoryId,
            "Artifact ownership mismatch"
        );
        return artifact;
    }

    /// <summary>Proves that exactly one rerun kept the original artifact of the first attempt.</summary>
    internal DiagnosticArtifact RequireRetainedBy(RetentionSnapshot repeated)
    {
        var original = RequireRetained(completed: true);
        var retained = repeated.RequireRetained(completed: true);
        ProducerRefusal.Unless(
            Run.Attempt == 1 && repeated.Run.Attempt == 2,
            "Require original attempt and exactly one rerun"
        );
        ProducerRefusal.Unless(
            repeated.Run with { Attempt = Run.Attempt } == Run
                && repeated.RepositoryId == RepositoryId,
            "Different diagnostic runs"
        );
        ProducerRefusal.Unless(
            retained == original,
            "Original artifact identity or metadata changed"
        );
        ProducerRefusal.Unless(
            IdentityPatterns.ParseTimestamp(ObservedAt)
                < IdentityPatterns.ParseTimestamp(repeated.ObservedAt),
            "Observation order reversed"
        );
        return original;
    }
}
