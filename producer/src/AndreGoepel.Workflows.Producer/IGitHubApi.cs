namespace AndreGoepel.Workflows.Producer;

internal interface IGitHubApi : IGitHubReader
{
    int Remaining { get; }

    Task<byte[]> DownloadArtifactAsync(long artifactId, CancellationToken cancellationToken);
}
