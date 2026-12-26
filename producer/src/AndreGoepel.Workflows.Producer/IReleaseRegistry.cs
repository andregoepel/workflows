namespace AndreGoepel.Workflows.Producer;

internal interface IReleaseRegistry : IImageRegistry
{
    /// <summary>Points an absent tag to the unchanged manifest bytes; a tag with another digest is a conflict.</summary>
    Task AssociateAsync(string tag, string digest, CancellationToken cancellationToken);
}
