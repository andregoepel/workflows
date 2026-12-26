namespace AndreGoepel.Workflows.Producer;

internal interface ICommandRunner
{
    Task RunAsync(
        string command,
        IReadOnlyList<string> arguments,
        string? directory,
        CancellationToken cancellationToken
    );

    Task<byte[]> CaptureAsync(
        string command,
        IReadOnlyList<string> arguments,
        string? directory,
        CancellationToken cancellationToken
    );
}
