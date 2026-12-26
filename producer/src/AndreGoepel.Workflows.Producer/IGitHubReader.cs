using System.Text.Json;

namespace AndreGoepel.Workflows.Producer;

internal interface IGitHubReader
{
    Task<JsonElement> ReadAsync(string path, CancellationToken cancellationToken);
}
