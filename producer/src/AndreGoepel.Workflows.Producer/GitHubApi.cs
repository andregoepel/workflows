using System.Globalization;
using System.Text.Json;

namespace AndreGoepel.Workflows.Producer;

/// <summary>Reads one repository inside a request allowance that observed rate limits can only reduce.</summary>
internal sealed class GitHubApi(BoundedHttp http, string repository, string token) : IGitHubApi
{
    internal const int Allowance = 1000;
    internal const int ArchiveLimit = 256 * 1024;

    private static readonly IReadOnlyDictionary<string, string> NoHeaders =
        new Dictionary<string, string>();

    private readonly IReadOnlyDictionary<string, string> _headers = new Dictionary<string, string>
    {
        ["Authorization"] = "Bearer " + token,
        ["Accept"] = "application/vnd.github+json",
        ["X-GitHub-Api-Version"] = "2022-11-28",
    };

    public int Remaining { get; private set; } = Allowance;

    public async Task<JsonElement> ReadAsync(string path, CancellationToken cancellationToken)
    {
        var reply = await SendAsync(path, cancellationToken);
        ProducerRefusal.Unless(
            reply.Status == 200,
            string.Create(
                CultureInfo.InvariantCulture,
                $"GitHub request failed (status {reply.Status})"
            )
        );
        return StrictJson.Parse(reply.Body, StrictJson.ResponseLimit);
    }

    public async Task<byte[]> DownloadArtifactAsync(
        long artifactId,
        CancellationToken cancellationToken
    )
    {
        var redirect = await SendAsync($"/actions/artifacts/{artifactId}/zip", cancellationToken);
        ProducerRefusal.Unless(redirect.Status == 302, "Artifact download redirect required");
        var archive = await http.GetAsync(
            ApprovedStorage(redirect.Header("Location")),
            NoHeaders,
            cancellationToken
        );
        ProducerRefusal.Unless(
            archive.Status == 200 && archive.Body.Length <= ArchiveLimit,
            "Artifact download failed or oversized"
        );
        return archive.Body;
    }

    private async Task<HttpReply> SendAsync(string path, CancellationToken cancellationToken)
    {
        ProducerRefusal.Unless(Remaining > 0, "GitHub API budget exhausted");
        var reply = await http.GetAsync(
            new($"https://api.github.com/repos/{repository}{path}"),
            _headers,
            cancellationToken
        );
        Remaining--;
        if (reply.Header("x-ratelimit-remaining") is { } reported)
        {
            ProducerRefusal.Unless(IdentityPatterns.RateLimit.IsMatch(reported), "Invalid number");
            Remaining = Math.Min(
                Remaining,
                int.Parse(reported, NumberStyles.None, CultureInfo.InvariantCulture)
            );
        }
        return reply;
    }

    private static Uri ApprovedStorage(string? location)
    {
        ProducerRefusal.Unless(
            Uri.TryCreate(location, UriKind.Absolute, out var address)
                && address.Scheme == Uri.UriSchemeHttps
                && address.Port == 443
                && address.UserInfo.Length == 0
                && address.Fragment.Length == 0
                && (
                    address.Host.EndsWith(".blob.core.windows.net", StringComparison.Ordinal)
                    || address.Host.EndsWith(
                        ".actions.githubusercontent.com",
                        StringComparison.Ordinal
                    )
                ),
            "Unapproved artifact download origin"
        );
        return address;
    }
}
