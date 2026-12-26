namespace AndreGoepel.Workflows.Producer;

internal interface IImageRegistry
{
    /// <summary>Returns null only for an absence that the registry confirmed explicitly.</summary>
    Task<string?> FindDigestAsync(string reference, CancellationToken cancellationToken);
}
