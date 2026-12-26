namespace AndreGoepel.Workflows.Producer;

internal interface IImageTool : IPublishedImages
{
    Task BuildAsync(string source, string tag, CancellationToken cancellationToken);

    Task PushAsync(string tag, CancellationToken cancellationToken);
}
