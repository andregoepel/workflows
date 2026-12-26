namespace AndreGoepel.Workflows.Producer;

internal static class BoundedStream
{
    internal static async Task<byte[]> ReadAsync(
        Stream source,
        int limit,
        string refusal,
        CancellationToken cancellationToken
    )
    {
        using var output = new MemoryStream();
        var buffer = new byte[16 * 1024];
        int count;
        while ((count = await source.ReadAsync(buffer, cancellationToken)) != 0)
        {
            ProducerRefusal.Unless(output.Length + count <= limit, refusal);
            output.Write(buffer, 0, count);
        }
        return output.ToArray();
    }
}
