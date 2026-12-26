namespace AndreGoepel.Workflows.Producer;

/// <summary>Admits only a GitHub-hosted main push whose inputs name the calling repository itself.</summary>
internal sealed record HostedBuild(BuildConfiguration Configuration, RunTicket Run)
{
    internal static HostedBuild Read(Func<string, string?> environment)
    {
        ProducerRefusal.Unless(
            environment("GITHUB_EVENT_NAME") == "push"
                && environment("GITHUB_REF") == "refs/heads/main"
                && environment("GITHUB_SERVER_URL") == "https://github.com"
                && environment("RUNNER_ENVIRONMENT") == "github-hosted",
            "Only GitHub-hosted main pushes are supported"
        );
        return new(
            CallerConfiguration.Read(environment),
            new(
                IdentityPatterns.ParseNumber(environment("GITHUB_RUN_ID")),
                IdentityPatterns.ParseNumber(environment("GITHUB_RUN_ATTEMPT")),
                IdentityPatterns.ParseNumber(environment("GITHUB_RUN_NUMBER"))
            )
        );
    }
}
