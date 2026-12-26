namespace AndreGoepel.Workflows.Producer;

internal static class ReleaseImageCommand
{
    internal const string OutputName = "release-association-v1";
    internal const string Refusal =
        "Release association refused. Check release, build evidence and registry availability.";

    internal static async Task<string> RunAsync(
        CommandHost host,
        CancellationToken cancellationToken
    )
    {
        var (configuration, release) = await HostedRelease.ReadAsync(
            host.Environment,
            cancellationToken
        );
        var token = host.Required("GH_TOKEN");
        var http = new BoundedHttp(host.Client);
        var association = await new ReleaseAssociator(
            configuration,
            release,
            new GitHubApi(http, configuration.Repository.Name, token),
            new ImageRegistry(http, configuration.Image, host.Required("GITHUB_ACTOR"), token),
            new DockerImageInspector(host.Commands, configuration),
            host.Time
        ).AssociateAsync(Path.Combine(host.Required("RUNNER_TEMP"), OutputName), cancellationToken);
        await File.AppendAllTextAsync(
            host.Required("GITHUB_OUTPUT"),
            $"image={association.Image}\ndigest={association.Digest}\nrelease-tag={release.Version.RegistryTag}\n",
            cancellationToken
        );
        var result = $"Release `{release.Version.Tag}` → `{association.Image}`";
        await File.AppendAllTextAsync(
            host.Required("GITHUB_STEP_SUMMARY"),
            result + "\n",
            cancellationToken
        );
        return $"Release association created; image {association.Image}";
    }
}
