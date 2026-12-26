namespace AndreGoepel.Workflows.Producer;

internal sealed record HttpReply(
    int Status,
    IReadOnlyDictionary<string, string> Headers,
    byte[] Body
)
{
    internal string? Header(string name) => Headers.GetValueOrDefault(name);
}
