using System.Text;

namespace AndreGoepel.Workflows.Producer;

internal static class ProducerCommand
{
    internal static async Task<int> RunAsync(
        string[] arguments,
        Func<string, string?> environment,
        HttpClient client,
        ICommandRunner commands,
        TimeProvider time,
        TextWriter output,
        TextWriter errors,
        CancellationToken cancellationToken
    )
    {
        try
        {
            ProducerRefusal.Unless(arguments is ["main-image"], "Expected the main-image command");
            var image = await ProduceMainImageAsync(
                environment,
                client,
                commands,
                time,
                cancellationToken
            );
            await output.WriteLineAsync($"Verified deployment manifest created; image {image}");
            return 0;
        }
        catch (ProducerRefusal refusal)
        {
            await errors.WriteLineAsync("::error::" + refusal.Message);
            return 1;
        }
        // Other exceptions can carry signed addresses or response data, so their text is withheld.
        catch (Exception)
        {
            await errors.WriteLineAsync(
                "::error::Verified build refused. Check source, gate attempts, image provenance and service availability."
            );
            return 1;
        }
    }

    private static async Task<string> ProduceMainImageAsync(
        Func<string, string?> environment,
        HttpClient client,
        ICommandRunner commands,
        TimeProvider time,
        CancellationToken cancellationToken
    )
    {
        var (configuration, build) = HostedBuild.Read(environment);
        var token = HostedBuild.Required(environment, "GH_TOKEN");
        var actor = HostedBuild.Required(environment, "GITHUB_ACTOR");
        var source = Path.Combine(HostedBuild.Required(environment, "GITHUB_WORKSPACE"), "source");
        await RequireCheckoutAsync(commands, source, configuration.Commit, cancellationToken);

        var http = new BoundedHttp(client);
        var digest = await new MainImageProducer(
            configuration,
            build,
            new GitHubApi(http, configuration.Repository.Name, token),
            new ImageRegistry(http, configuration.Image, actor, token),
            new DockerImageTool(commands, configuration, build),
            time
        ).ProduceAsync(
            source,
            Path.Combine(
                HostedBuild.Required(environment, "RUNNER_TEMP"),
                ReuseEvidence.ArtifactName
            ),
            GateWait.Limit,
            cancellationToken
        );
        var image = $"{configuration.Image}@{digest}";
        await File.AppendAllTextAsync(
            HostedBuild.Required(environment, "GITHUB_OUTPUT"),
            $"digest={digest}\nimage={image}\n",
            cancellationToken
        );
        return image;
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
