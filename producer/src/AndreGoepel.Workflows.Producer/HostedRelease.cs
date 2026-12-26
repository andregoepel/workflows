namespace AndreGoepel.Workflows.Producer;

/// <summary>Admits only a GitHub-hosted release publication of the calling repository.</summary>
internal sealed record HostedRelease(BuildConfiguration Configuration, PublishedRelease Release)
{
    internal static async Task<HostedRelease> ReadAsync(
        Func<string, string?> environment,
        CancellationToken cancellationToken
    )
    {
        ProducerRefusal.Unless(
            environment("GITHUB_EVENT_NAME") == "release"
                && environment("GITHUB_SERVER_URL") == "https://github.com"
                && environment("RUNNER_ENVIRONMENT") == "github-hosted",
            "Only GitHub-hosted published releases are supported"
        );
        await using var file = File.OpenRead(
            CallerConfiguration.Required(environment, "GITHUB_EVENT_PATH")
        );
        var published = StrictJson.Parse(
            await BoundedStream.ReadAsync(
                file,
                StrictJson.ResponseLimit,
                "JSON exceeds limit",
                cancellationToken
            ),
            StrictJson.ResponseLimit
        );
        ProducerRefusal.Unless(
            published.Text("action") == "published",
            "Expected release.published"
        );
        var release = PublishedRelease.Read(published.Member("release"));
        ProducerRefusal.Unless(
            environment("GITHUB_REF") == "refs/tags/" + release.Version.Tag,
            "Release ref mismatch"
        );
        var configuration = CallerConfiguration.Read(environment);
        WorkflowRun.RequireRepository(published.Member("repository"), configuration.Repository);
        return new(configuration, release);
    }
}
