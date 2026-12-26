namespace AndreGoepel.Workflows.Producer;

internal sealed record RunTicket(long RunId, long Attempt, long Number)
{
    internal RunAttempt Selected => new(RunId, Attempt);
}
