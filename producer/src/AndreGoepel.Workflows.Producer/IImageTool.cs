namespace AndreGoepel.Workflows.Producer;

internal interface IImageTool
{
    Task BuildAsync(string source, string tag, CancellationToken cancellationToken);

    Task PushAsync(string tag, CancellationToken cancellationToken);

    /// <summary>Pulls the exact reference and returns the build recorded in its verified labels.</summary>
    Task<RunTicket> InspectPublishedAsync(string reference, CancellationToken cancellationToken);
}
