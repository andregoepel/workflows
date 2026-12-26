namespace AndreGoepel.Workflows.Producer;

/// <summary>The verified build manifest together with the immutable artifact that contained it.</summary>
internal sealed record RetainedManifest(long ArtifactId, string ArchiveDigest, byte[] Document)
{
    internal bool IsSameAs(RetainedManifest other) =>
        ArtifactId == other.ArtifactId
        && ArchiveDigest == other.ArchiveDigest
        && Document.AsSpan().SequenceEqual(other.Document);
}
