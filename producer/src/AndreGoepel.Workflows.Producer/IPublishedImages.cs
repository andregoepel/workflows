namespace AndreGoepel.Workflows.Producer;

internal interface IPublishedImages
{
    /// <summary>Pulls the exact reference and returns the build recorded in its verified labels.</summary>
    Task<RunTicket> InspectPublishedAsync(string reference, CancellationToken cancellationToken);
}
