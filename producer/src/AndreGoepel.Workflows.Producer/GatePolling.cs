using System.Text.Json;

namespace AndreGoepel.Workflows.Producer;

/// <summary>Counts requests of one wait and caches only identities that the later rechecks read again.</summary>
internal sealed class GatePolling(IGitHubApi github, BuildConfiguration configuration)
    : IGitHubReader
{
    // Two complete rechecks with eight gates need 56 requests; the rest covers artifact checks.
    internal const int Reserve = 96;

    private readonly HashSet<string> _stable =
    [
        "",
        GitHubPaths.Workflow(configuration.Build),
        .. configuration.Gates.Select(gate => GitHubPaths.Workflow(gate.Workflow)),
    ];
    private readonly Dictionary<string, JsonElement> _identities = [];
    private int _requests;

    internal int AffordablePolls =>
        Math.Max(0, Available - Reserve) / (2 + 2 * configuration.Gates.Count);

    private int Available => Math.Min(GitHubApi.Allowance - _requests, github.Remaining);

    public async Task<JsonElement> ReadAsync(string path, CancellationToken cancellationToken)
    {
        if (_identities.TryGetValue(path, out var known))
            return known;
        RequireBudget(Available > Reserve);
        var value = await github.ReadAsync(path, cancellationToken);
        _requests++;
        if (_stable.Contains(path))
            _identities[path] = value;
        return value;
    }

    internal static void RequireBudget(bool available) =>
        ProducerRefusal.Unless(available, "Insufficient GitHub API budget for gate polling");
}
