using System.Text;

namespace AndreGoepel.Workflows.Producer;

internal static class MainImageCommand
{
    internal const string Refusal =
        "Verified build refused. Check source, gate attempts, image provenance and service availability.";

    internal static async Task<string> RunAsync(
        CommandHost host,
        CancellationToken cancellationToken
    )
    {
        var (configuration, build) = HostedBuild.Read(host.Environment);
        var token = host.Required("GH_TOKEN");
        var actor = host.Required("GITHUB_ACTOR");
        var source = Path.Combine(host.Required("GITHUB_WORKSPACE"), "source");
        await RequireCheckoutAsync(host.Commands, source, configuration.Commit, cancellationToken);

        var http = new BoundedHttp(host.Client);
        var digest = await new MainImageProducer(
            configuration,
            build,
            new GitHubApi(http, configuration.Repository.Name, token),
            new ImageRegistry(http, configuration.Image, actor, token),
            new DockerImageTool(host.Commands, configuration, build),
            host.Time
        ).ProduceAsync(
            source,
            Path.Combine(host.Required("RUNNER_TEMP"), ReuseEvidence.ArtifactName),
            GateWait.Limit,
            cancellationToken
        );
        var image = $"{configuration.Image}@{digest}";
        await File.AppendAllTextAsync(
            host.Required("GITHUB_OUTPUT"),
            $"digest={digest}\nimage={image}\n",
            cancellationToken
        );
        return $"Verified deployment manifest created; image {image}";
    }

    private static async Task RequireCheckoutAsync(
        ICommandRunner commands,
        string source,
        string commit,
        CancellationToken cancellationToken
    )
    {
        var head = await commands.CaptureAsync(
            "git",
            ["rev-parse", "HEAD"],
            source,
            cancellationToken
        );
        ProducerRefusal.Unless(
            Encoding.ASCII.GetString(head).TrimEnd() == commit,
            "Checkout SHA mismatch"
        );
    }
}
